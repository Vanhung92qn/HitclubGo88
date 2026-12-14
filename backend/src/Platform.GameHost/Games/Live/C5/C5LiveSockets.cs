using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>A C5 live page's socket, game or chat, as the registry holds it.</summary>
internal interface IC5Socket
{
    long PlayerId { get; }

    long LoginId { get; }

    /// <summary>The socket's login ended: told as its kind tells it, and closed. Any thread.</summary>
    void LoginEnded();

    /// <summary>Closes the socket once. Any thread.</summary>
    void Close(Closing closing);
}

/// <summary>
/// Every C5 live socket of this host — game and chat — from its admission to its end, and <b>the drain</b> (a participant of
/// <see cref="SocketDrain"/>, after the live round drivers): from then on a socket admitted is closed at once, and every open one is
/// closed with 1012 at a moment drawn within <see cref="SocketDrain.Window"/> — the pages reconnect spread out, to the other colour.
/// The bus ends the sockets of a login that ended (<see cref="C5LiveBus"/>).
/// </summary>
internal sealed partial class C5LiveSockets(TimeProvider time, ILogger<C5LiveSockets> logger) : IDrainParticipant, ISweptSocketBook
{
    private readonly Lock _lock = new();
    private readonly HashSet<IC5Socket> _sockets = [];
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
    public IDisposable Join(IC5Socket socket)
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
            socket.Close(Closing.ServiceRestart);
        }

        return new Membership(this, socket);
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        IC5Socket[] sockets;
        lock (_lock)
        {
            _draining = true;
            sockets = [.. _sockets];
        }

        Log.Draining(logger, sockets.Length, SocketDrain.Window.TotalSeconds);
        await Task.WhenAll(sockets.Select(async socket =>
        {
            // No money decision depends on it: System.Random is right here.
            await Task.Delay(SocketDrain.Window * Random.Shared.NextDouble(), time, cancellationToken);
            socket.Close(Closing.ServiceRestart);
        }));
    }

    /// <summary>
    /// The logins of the sockets here, for the login sweep: never 0 — a Volta chat socket joins before it logs in, and 0 reads as an
    /// unknown login, ended: it would be closed before its first line.
    /// </summary>
    public long[] LoginIds()
    {
        lock (_lock)
        {
            return [.. _sockets.Select(s => s.LoginId).Where(id => id > 0).Distinct()];
        }
    }

    /// <summary>The login sweep's ending: told as an event tells it, whatever the reason.</summary>
    void ISweptSocketBook.EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason) => EndLogins(loginIds);

    /// <summary>The sockets of those logins told their login ended, and closed.</summary>
    public void EndLogins(IReadOnlySet<long> loginIds)
    {
        foreach (var socket in Of(s => loginIds.Contains(s.LoginId)))
        {
            socket.LoginEnded();
        }
    }

    /// <summary>The player's sockets told their login ended, and closed.</summary>
    public void EndPlayer(long playerId)
    {
        foreach (var socket in Of(s => s.PlayerId == playerId))
        {
            socket.LoginEnded();
        }
    }

    private IC5Socket[] Of(Func<IC5Socket, bool> match)
    {
        lock (_lock)
        {
            return [.. _sockets.Where(match)];
        }
    }

    private void Leave(IC5Socket socket)
    {
        lock (_lock)
        {
            _sockets.Remove(socket);
        }
    }

    private sealed class Membership(C5LiveSockets sockets, IC5Socket socket) : IDisposable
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining the C5 live sockets (game and chat): {Count} socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);
    }
}

/// <summary>
/// What reaches the C5 live sockets from the bus: <b>login.ended</b> and <b>player.locked</b> — the sockets of those logins told their
/// login ended (a game socket: its wire's <see cref="IC5Dialect.LoginEndedFrame"/>), and closed. The bus is fast, never sure (docs/THIET-KE-P4.md §4.4): a socket that missed it keeps its table
/// view, but every bet is decided on the login's state in its ledger transaction (LiveBetRefusal.SessionEnded).
/// </summary>
internal sealed class C5LiveBus(C5LiveSockets sockets, IClusterBus bus) : IHostedService, IClusterSubscriber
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
            case LoginsEnded ended:
                sockets.EndLogins(ended.LoginIds.ToHashSet());
                break;

            case PlayerLocked locked:
                sockets.EndPlayer(locked.PlayerId);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: no bet depends on what the bus said (above).</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
