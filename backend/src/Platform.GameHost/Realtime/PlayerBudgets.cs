using System.Collections.Concurrent;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The budgets a PLAYER spends across every socket it holds on this host (<see cref="RequestBudget.PerPlayer"/>). A login
/// may hold 16 sockets (<see cref="SocketRegistry"/>): a budget kept per socket is then 16 budgets — 16 chat lines every
/// 3 s from one account, each a frame for every zone watching (review P5.6, N-1 and N-7).
/// </summary>
/// <remarks>
/// Memory is bounded: a bucket that is full again says nothing a new one would not say, and is dropped at the next sweep.
/// The buckets held are those of the players who spent from a budget within its refill time and one sweep — players
/// logged in on this host's sockets, which the host caps (<see cref="RealtimeOptions.MaxSockets"/>).
/// </remarks>
internal sealed class PlayerBudgets(TimeProvider time)
{
    /// <summary>How often the buckets that are full again are dropped: at the first request this long after the last sweep.</summary>
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<(RequestBudget Budget, long PlayerId), Bucket> _buckets = new();
    private long _sweptAt = time.GetTimestamp();

    /// <summary>The buckets held now.</summary>
    public int Count => _buckets.Count;

    /// <summary>True when <paramref name="playerId"/> may spend one more request of <paramref name="budget"/> now. Any thread.</summary>
    public bool TryTake(RequestBudget budget, long playerId)
    {
        ArgumentNullException.ThrowIfNull(budget);
        Sweep();
        var bucket = _buckets.GetOrAdd((budget, playerId), static (key, stamp) => new Bucket(key.Budget.Burst, stamp), time.GetTimestamp());
        lock (bucket.Gate)
        {
            var now = time.GetTimestamp();
            bucket.Tokens = Math.Min(budget.Burst, bucket.Tokens + (time.GetElapsedTime(bucket.Stamp, now) / budget.Interval));
            bucket.Stamp = now;
            if (bucket.Tokens < 1)
            {
                return false;
            }

            bucket.Tokens--;
            return true;
        }
    }

    /// <summary>
    /// Drops the buckets nobody spent from for their whole refill time: full again. Requests racing the sweep may spend
    /// from a bucket just dropped while the next ones start a new, full one — up to a burst more than the budget when
    /// several sockets of the player ask at that instant, once per sweep at the most.
    /// </summary>
    private void Sweep()
    {
        var now = time.GetTimestamp();
        var swept = Volatile.Read(ref _sweptAt);
        if (time.GetElapsedTime(swept, now) < SweepInterval || Interlocked.CompareExchange(ref _sweptAt, now, swept) != swept)
        {
            return;
        }

        foreach (var held in _buckets)
        {
            var budget = held.Key.Budget;
            bool full;
            lock (held.Value.Gate)
            {
                full = time.GetElapsedTime(held.Value.Stamp, now) >= budget.Interval * budget.Burst;
            }

            if (full)
            {
                _buckets.TryRemove(held);
            }
        }
    }

    /// <summary>A token bucket of one player and budget; <see cref="Tokens"/> and <see cref="Stamp"/> under <see cref="Gate"/>.</summary>
    private sealed class Bucket(int tokens, long stamp)
    {
        public Lock Gate { get; } = new();

        public double Tokens { get; set; } = tokens;

        public long Stamp { get; set; } = stamp;
    }
}
