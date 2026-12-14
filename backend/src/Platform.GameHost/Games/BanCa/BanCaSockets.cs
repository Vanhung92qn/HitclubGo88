using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>A Bắn Cá socket as its registry knows it: whose it is, and how to end it.</summary>
internal interface IBanCaSocket
{
    long PlayerId { get; }

    long LoginId { get; }

    /// <summary>The version of Bắn Cá the socket plays: a lobby's own, a desk's its desk's.</summary>
    short GameId { get; }

    /// <summary>3000 <c>{code}</c>, then closed: the client leaves the game and does not come back (docs/HOP-DONG-BAN-CA.md §2.4).</summary>
    void Kick(int code, Closing closing);

    /// <summary>Closed without a word: the client reconnects by itself (2 s) — on a drain, to the other colour, with the same ticket.</summary>
    void Close(Closing closing);

    /// <summary>The jackpots' news (<see cref="BanCaJackpots"/>), from the pump's thread: what of it this socket shows.</summary>
    void Jackpots(BanCaJackpotNews news);
}

/// <summary>
/// Every Bắn Cá socket of this host, lobby and desk, from its admission to its end, and <b>the drain</b> (a participant of
/// <see cref="SocketDrain"/>): from then on a socket admitted is closed at once, and every open one is closed with 1012 at a
/// moment drawn within <see cref="SocketDrain.Window"/>, never with a 3000 — the clients reconnect spread out to the other
/// colour, a desk's with its ticket (docs/THIET-KE-BAN-CA.md §3). A login that ends kicks its sockets with 3000: code 1 when
/// another sign-in replaced it, 2 otherwise (<see cref="BanCaBus"/>).
/// </summary>
internal sealed partial class BanCaSockets(TimeProvider time, ILogger<BanCaSockets> logger) : IDrainParticipant, ISweptSocketBook, IGameBanBook
{
    private readonly Lock _lock = new();
    private readonly HashSet<IBanCaSocket> _sockets = [];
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
    public IDisposable Join(IBanCaSocket socket)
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
        IBanCaSocket[] sockets;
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

    /// <summary>The logins of the sockets here, for the login sweep (every socket here knows its login from its admission).</summary>
    public long[] LoginIds()
    {
        lock (_lock)
        {
            return [.. _sockets.Select(s => s.LoginId).Where(id => id > 0).Distinct()];
        }
    }

    /// <summary>The sockets of those logins kicked: "logged in elsewhere" when another sign-in replaced them.</summary>
    public void EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason)
    {
        ArgumentNullException.ThrowIfNull(loginIds);
        var code = reason == LoginEnd.Replaced ? BanCaWire.KickCodes.Elsewhere : BanCaWire.KickCodes.Unauthenticated;
        foreach (var socket in Of(s => loginIds.Contains(s.LoginId)))
        {
            socket.Kick(code, Closing.LoginEnded);
        }
    }

    /// <summary>The sockets of a player the admin banned from Bắn Cá, kicked as in maintenance (part B2 §4.4): at sea, the seat is left.</summary>
    void IGameBanBook.EndBanned(PlayerRestrictions restrictions)
    {
        foreach (var socket in Of(s => restrictions.IsBanned(s.PlayerId, s.GameId)))
        {
            socket.Kick(BanCaWire.KickCodes.Maintenance, Closing.LoginEnded);
        }
    }

    /// <summary>The jackpots' news to every socket here.</summary>
    public void Jackpots(BanCaJackpotNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        foreach (var socket in Of(s => s.GameId == news.GameId))
        {
            socket.Jackpots(news);
        }
    }

    /// <summary>The player's sockets kicked: the player is locked.</summary>
    public void EndPlayer(long playerId)
    {
        foreach (var socket in Of(s => s.PlayerId == playerId))
        {
            socket.Kick(BanCaWire.KickCodes.Unauthenticated, Closing.LoginEnded);
        }
    }

    private IBanCaSocket[] Of(Func<IBanCaSocket, bool> match)
    {
        lock (_lock)
        {
            return [.. _sockets.Where(match)];
        }
    }

    private void Leave(IBanCaSocket socket)
    {
        lock (_lock)
        {
            _sockets.Remove(socket);
        }
    }

    private sealed class Membership(BanCaSockets sockets, IBanCaSocket socket) : IDisposable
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining Bắn Cá: {Count} socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);
    }
}

/// <summary>
/// What reaches the Bắn Cá sockets from the bus: <b>login.ended</b> and <b>player.locked</b> kick them (3000). The bus is fast,
/// never sure (docs/THIET-KE-P4.md §4.4): a socket that missed it keeps its view, but every opening of a session is decided
/// on the login's state in the ledger transaction (<c>BanCaOpenRefusal.SessionEnded</c>).
/// </summary>
internal sealed class BanCaBus(BanCaSockets sockets, IClusterBus bus) : IHostedService, IClusterSubscriber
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
                sockets.EndLogins(ended.LoginIds.ToHashSet(), ended.Reason);
                break;

            case PlayerLocked locked:
                sockets.EndPlayer(locked.PlayerId);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: a socket of a login ended while the bus was away is refused at its next opening.</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
