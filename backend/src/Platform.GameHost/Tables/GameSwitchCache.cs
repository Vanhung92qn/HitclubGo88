using System.Collections.Concurrent;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tables;

/// <summary>
/// The games' switches as this HOST last read them (<c>game.game_switch</c>, docs/THIET-KE-P6.md §5.16): what
/// <see cref="TableServices.GameIsOpen"/> answers from. A second or two old. Money is decided on the switch where it is read
/// again in the money's own transaction (a hold, a round opened); where nothing reads it again — a bet of Live gen-B on a round
/// already open — this is the only gate, and it fails closed.
/// </summary>
/// <remarks>
/// A game that was never read, or has no row, is CLOSED here — as a hold would find it. A read that fails, or has not answered,
/// leaves the last answer standing for <see cref="StaleAfter"/>; past that, the game is CLOSED here until a read answers
/// (CLAUDE.md rule 16: a brake that cannot be read is shut). Time alone closes nothing: a clock that jumps while every read
/// answers is no outage. The loop ends only with the host.
/// </remarks>
internal sealed class GameSwitchCache(IGameSwitches switches, IEnumerable<int> games, TimeProvider time, ILogger logger)
{
    /// <summary>How often the switches are read: an owner's idle clock is the only thing that waits for it.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long reads may go unanswered — failing, or hanging — before a game read open is taken as closed here: the bound of
    /// the players' restrictions (<c>PlayerRestrictions.StaleAfter</c>).
    /// </summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(10);

    private readonly int[] _games = [.. games];

    // Replaced whole, by the loop alone: any thread reads one without a lock.
    private readonly ConcurrentDictionary<int, Read> _reads = new();

    // The loop's own: reads of each game's switch that failed in a row, and the games said to be closed for want of a read.
    private readonly Dictionary<int, int> _failures = [];
    private readonly HashSet<int> _staleTold = [];

    /// <summary>
    /// Whether the game may start what its switch gates, on this host (any thread; never waits). Closed when its switch was never
    /// read, has no row, was read closed — or was read open but no read has answered for more than <see cref="StaleAfter"/>.
    /// </summary>
    public bool IsOpen(int gameId) =>
        _reads.TryGetValue(gameId, out var read) && read.Open && !(read.DoubtSince is { } since && time.GetUtcNow() - since > StaleAfter);

    /// <summary>
    /// Whether the last read of the game's switch that answered said CLOSED (any thread; never waits): for the narrators that
    /// tell a maintenance, never a gate. Never read: false — a host that just started never closes a live room on it. Reads that
    /// fail leave the last answer standing however long they fail: a database that is away is no maintenance, and the money of
    /// those games reads the switch again in its own transaction.
    /// </summary>
    public bool ReadClosed(int gameId) => _reads.TryGetValue(gameId, out var read) && !read.Open;

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await ReadAsync(stop);
                await Task.Delay(Period, time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>ONE read of every game's switch. The loop's body; tests take it by hand.</summary>
    internal async Task ReadAsync(CancellationToken stop)
    {
        // From here until a game's read answers, what the host knew of it is in doubt: a read that hangs — the first of the pass
        // or one before it — ages it as one that fails does.
        var start = time.GetUtcNow();
        foreach (var game in _games)
        {
            if (_reads.TryGetValue(game, out var known) && known.DoubtSince is null)
            {
                _reads[game] = known with { DoubtSince = start };
            }
        }

        foreach (var game in _games)
        {
            try
            {
                var open = await switches.ReadAsync((short)game, stop) is { Open: true };
                _reads[game] = new Read(open, DoubtSince: null);
                _failures.Remove(game);
                if (_staleTold.Remove(game))
                {
                    TableLog.SwitchReadAgain(logger, game, open);
                }
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                // The database did not answer, or answered with an error: what the host knew stands, in doubt. Said at the first,
                // second, fourth, eighth... failure in a row — a database that is away says it every two seconds — and, once, when
                // a game read open is closed for it.
                var failures = _failures[game] = _failures.GetValueOrDefault(game) + 1;
                if (int.IsPow2(failures))
                {
                    TableLog.SwitchNotRead(logger, game, failures, TableLog.Describe(fault));
                }

                if (_reads.TryGetValue(game, out var last) && last.Open && last.DoubtSince is { } since
                    && time.GetUtcNow() - since > StaleAfter && _staleTold.Add(game))
                {
                    TableLog.SwitchStale(logger, game, (long)(time.GetUtcNow() - since).TotalSeconds, failures);
                }
            }
        }
    }

    /// <summary>The last answer of a game's switch, and since when no read has confirmed it (null: none pending).</summary>
    private sealed record Read(bool Open, DateTimeOffset? DoubtSince);
}
