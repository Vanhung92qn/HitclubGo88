using Platform.Core.Identity;
using Platform.Core.Cluster;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// Every C6 socket of this host, from its admission to its end, and <b>the drain</b> (a participant of
/// <see cref="SocketDrain"/>): from then on a socket admitted is closed at once, and every open one is closed at a moment
/// drawn within <see cref="SocketDrain.Window"/>, so the clients reconnect spread out. It carries no game state — a C6 game
/// keeps nothing in memory, every step of it being read and written in its own database transaction — so the drain has
/// nothing to hand over: a spin in flight finishes or is said again under the same key.
/// </summary>
internal sealed partial class C6Sockets(TimeProvider time, ILogger<C6Sockets> logger) : IDrainParticipant, ISweptSocketBook
{
    private readonly Lock _lock = new();
    private readonly HashSet<C6Socket> _sockets = [];
    private readonly Dictionary<long, Hold> _holds = [];
    private bool _draining;
    private long _held;

    /// <summary>
    /// How long a step of a C6 slot takes to play out at the client, the longest of them: a cascade step's vanish (1 s),
    /// transform (1 s) and drop (0.25 s) (SR:8-10). A spin's own reels land well inside it -- the client spins them for
    /// <c>durationSpin</c> 0.05 s off a 0.1 s start stagger and a 0.05 s stop stagger (SS:2-11).
    /// </summary>
    public static readonly TimeSpan PlayOut = TimeSpan.FromMilliseconds(2_500);

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _sockets.Count;
            }
        }
    }

    /// <summary>A socket of this host until disposed; one that joins while the host drains is closed at once.</summary>
    public IDisposable Join(C6Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        bool draining;
        lock (_lock)
        {
            _sockets.Add(socket);
            draining = _draining;
        }

        if (draining)
        {
            socket.Close();
        }

        return new Membership(this, socket);
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        C6Socket[] sockets;
        lock (_lock)
        {
            _draining = true;
            sockets = [.. _sockets];
        }

        Log.Draining(logger, sockets.Length, SocketDrain.Window.TotalSeconds);
        await Task.WhenAll(sockets.Select(async socket =>
        {
            // No money decision depends on it: System.Random is right here.
            await Task.Delay(SocketDrain.Window * Random.Shared.NextDouble(), time, cancellationToken).ConfigureAwait(false);
            socket.Close();
        })).ConfigureAwait(false);
    }

    /// <summary>
    /// Each of the player's sockets told its wallet, on the channel it subscribed to -- held down to what a step of theirs
    /// still playing out lets them see (<see cref="Stepped"/>). Held DOWN only: a push never shows more than the ledger holds.
    /// </summary>
    public void Tell(PlayerBalances balances)
    {
        var gold = balances.Gold;
        lock (_lock)
        {
            if (_holds.TryGetValue(balances.PlayerId, out var hold) && gold > hold.Most)
            {
                // Held down to what was watched -- and the hold takes this wallet as the one to push when it lapses, so a
                // deposit that landed mid-cascade is not left out of the label until the player moves again.
                _holds[balances.PlayerId] = hold with { Whole = gold };
                gold = hold.Most;
            }
        }

        Push(balances.PlayerId, gold);
    }

    /// <summary>
    /// A step of the player's has committed. <paramref name="watched"/> is the wallet as they have already WATCHED it --
    /// the whole wallet less the win of this very step -- and <paramref name="whole"/> is what the ledger now holds.
    /// <para>
    /// 🔴 Why: the C6 client's wallet label follows the pushed figure and nothing else, and it snaps to it the moment it
    /// arrives -- <c>setBalance</c> emits <c>BALANCE_CHANGED</c> (GM:503-509), the hud takes it straight (HUD:30) and the
    /// counter writes the label without a tween (CC:28-37). The step's COMMIT comes BEFORE the client has even begun to turn
    /// the reels, so a push of the whole wallet tells the player the result of a spin they are about to watch. The same
    /// reason Sunwin's mini slots push nothing at all (<see cref="Platform.Infrastructure.Outbox.LedgerBalancePublisher"/>);
    /// this client, unlike those, never asks for its balance, so the push cannot simply be dropped -- the stake goes out at
    /// once and the win follows the reels.
    /// </para>
    /// <para>
    /// The hold lapses after <see cref="PlayOut"/>, when the whole wallet is pushed, or sooner: the next step's own hold
    /// takes its place, and that one's <paramref name="watched"/> already carries every win before it.
    /// </para>
    /// </summary>
    public void Stepped(long playerId, long watched, long whole)
    {
        if (whole <= watched)
        {
            // The step won nothing the player has not watched: there is nothing to hold back, and a hold standing from an
            // earlier step of the same session has been watched by now -- the client asked for this step.
            lock (_lock)
            {
                _holds.Remove(playerId);
            }

            Push(playerId, whole);
            return;
        }

        long held;
        lock (_lock)
        {
            held = ++_held;
            _holds[playerId] = new Hold(watched, whole, held);
        }

        Push(playerId, watched);
        _ = LapseAsync(playerId, held);
    }

    /// <summary>The hold let go once the step has played out, and the whole wallet pushed -- unless a later step holds it now.</summary>
    private async Task LapseAsync(long playerId, long held)
    {
        try
        {
            await Task.Delay(PlayOut, time).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        long whole;
        lock (_lock)
        {
            if (!_holds.TryGetValue(playerId, out var hold) || hold.Held != held)
            {
                return;
            }

            _holds.Remove(playerId);
            whole = hold.Whole;
        }

        Push(playerId, whole);
    }

    private void Push(long playerId, long gold)
    {
        foreach (var socket in Of(one => one.PlayerId == playerId))
        {
            socket.BalanceChanged(playerId, gold);
        }
    }

    /// <summary>The logins of the sockets here, for the login sweep.</summary>
    public long[] LoginIds()
    {
        lock (_lock)
        {
            return [.. _sockets.Select(one => one.LoginId).Where(id => id > 0).Distinct()];
        }
    }

    void ISweptSocketBook.EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason) => EndLogins(loginIds);

    /// <summary>
    /// The sockets of those logins closed. The client's own answer to a closed socket is its reconnect, and the next
    /// <c>connect</c> fails the token check: it then stops and goes back to the lobby (AC:122-130, giveUpRetry).
    /// </summary>
    public void EndLogins(IReadOnlySet<long> loginIds)
    {
        ArgumentNullException.ThrowIfNull(loginIds);
        foreach (var socket in Of(one => loginIds.Contains(one.LoginId)))
        {
            socket.Close();
        }
    }

    /// <summary>The player's sockets closed.</summary>
    public void EndPlayer(long playerId)
    {
        foreach (var socket in Of(one => one.PlayerId == playerId))
        {
            socket.Close();
        }
    }

    private C6Socket[] Of(Func<C6Socket, bool> match)
    {
        lock (_lock)
        {
            return [.. _sockets.Where(match)];
        }
    }

    private void Leave(C6Socket socket)
    {
        lock (_lock)
        {
            _sockets.Remove(socket);
        }
    }

    /// <summary>A step playing out at the client: the most the player may be shown until it has, and what follows then.</summary>
    private readonly record struct Hold(long Most, long Whole, long Held);

    private sealed class Membership(C6Sockets sockets, C6Socket socket) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                sockets.Leave(socket);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining C6: {Count} socket(s) closed within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);
    }
}

/// <summary>
/// What reaches the C6 sockets from the bus: the player's wallet, pushed on their own channel, and the end of a login or a
/// locked player, which closes their sockets. The bus is fast, never sure (docs/THIET-KE-P4.md §4.4): a socket that missed
/// the wallet is told it again by the next spin's own answer (<c>current_balance</c>), and every spin is decided in its
/// ledger transaction, not on what a socket was told.
/// </summary>
internal sealed class C6Bus(C6Sockets sockets, IClusterBus bus) : IHostedService, IClusterSubscriber
{
    private IDisposable? _subscription;

    /// <summary>Subscribed HERE, before the host serves.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = bus.Subscribe(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case PlayerBalancesChanged changed:
                sockets.Tell(changed.Balances);
                break;

            case LoginsEnded ended:
                sockets.EndLogins(ended.LoginIds.ToHashSet());
                break;

            case PlayerLocked locked:
                sockets.EndPlayer(locked.PlayerId);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: a C6 client reads its wallet off every answer it gets.</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
