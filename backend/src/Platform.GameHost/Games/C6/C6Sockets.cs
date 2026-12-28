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
    private bool _draining;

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

    /// <summary>Each of the player's sockets told its wallet, on the channel it subscribed to.</summary>
    public void Tell(PlayerBalances balances)
    {
        foreach (var socket in Of(one => one.PlayerId == balances.PlayerId))
        {
            socket.BalanceChanged(balances);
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
