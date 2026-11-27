using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// Every cc30 socket of this host, from its admission to its end, and <b>the drain</b> (a participant of
/// <see cref="SocketDrain"/>, after every cc30 game's driver): from then on a socket admitted is closed at once, and every
/// open one is closed with 1012 at a moment drawn within <see cref="SocketDrain.Window"/> — the clients reconnect spread out,
/// to the other colour. It depends on no game: a game's narrator tells the sockets (<see cref="Tell"/>), and the games are
/// told from the bus by <see cref="Cc30Bus"/>.
/// </summary>
internal sealed partial class Cc30Sockets(TimeProvider time, ILogger<Cc30Sockets> logger) : IDrainParticipant, ISweptSocketBook, IGameBanBook
{
    private readonly Lock _lock = new();
    private readonly HashSet<Cc30Session> _sessions = [];
    private bool _draining;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _sessions.Count;
            }
        }
    }

    /// <summary>A socket of this host until disposed; one that joins while the host drains is closed at once.</summary>
    public IDisposable Join(Cc30Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        bool draining;
        lock (_lock)
        {
            _sessions.Add(session);
            draining = _draining;
        }

        if (draining)
        {
            session.Close(Closing.ServiceRestart);
        }

        return new Membership(this, session);
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        Cc30Session[] sessions;
        lock (_lock)
        {
            _draining = true;
            sessions = [.. _sessions];
        }

        Log.Draining(logger, sessions.Length, SocketDrain.Window.TotalSeconds);
        await Task.WhenAll(sessions.Select(async session =>
        {
            // No money decision depends on it: System.Random is right here.
            await Task.Delay(SocketDrain.Window * Random.Shared.NextDouble(), time, cancellationToken);
            session.Close(Closing.ServiceRestart);
        }));
    }

    /// <summary>Each of the player's sockets told its balances, if newer for it.</summary>
    public void Tell(PlayerBalances balances)
    {
        foreach (var session in Of(s => s.PlayerId == balances.PlayerId))
        {
            session.BalanceChanged(balances);
        }
    }

    /// <summary>The logins of the sockets here, for the login sweep (a socket is admitted with its access token's login).</summary>
    public long[] LoginIds()
    {
        lock (_lock)
        {
            return [.. _sessions.Select(s => s.LoginId).Where(id => id > 0).Distinct()];
        }
    }

    /// <summary>The login sweep's ending: told as an event tells it, whatever the reason.</summary>
    void ISweptSocketBook.EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason) => EndLogins(loginIds);

    /// <summary>The sockets of those logins told to leave the game (<c>ep 0033</c>) and closed.</summary>
    public void EndLogins(IReadOnlySet<long> loginIds)
    {
        foreach (var session in Of(s => loginIds.Contains(s.LoginId)))
        {
            session.LoginEnded();
        }
    }

    /// <summary>
    /// The sockets whose player the admin banned from their game: each told and closed (part B2 §4.4) — but at a game that refuses its
    /// stakes itself (<see cref="ICc30Game.Stakes"/>): there the socket stays, for the session or round already entered to go on (Q5).
    /// </summary>
    void IGameBanBook.EndBanned(PlayerRestrictions restrictions)
    {
        foreach (var session in Of(s => s.Game is { Stakes: null } game && restrictions.IsBanned(s.PlayerId, game.GameId)))
        {
            if (session.Game is { } game && restrictions.Check(session.PlayerId, game.GameId) is { IsAllowed: false } access)
            {
                session.BannedFromGame(access.Words(restrictions.Calendar));
            }
        }
    }

    /// <summary>The player's sockets told to leave the game (<c>ep 0033</c>) and closed.</summary>
    public void EndPlayer(long playerId)
    {
        foreach (var session in Of(s => s.PlayerId == playerId))
        {
            session.LoginEnded();
        }
    }

    /// <summary>
    /// The sockets with this channel's namespace open: whom a message of the channel reaches. A client back on a new socket opens its
    /// channels again by itself (socket.io reconnects every namespace of its manager), whatever it sends or does not send to its games.
    /// </summary>
    public IReadOnlyList<Cc30Session> Listening(string namespaceName)
    {
        Cc30Session[] all;
        lock (_lock)
        {
            all = [.. _sessions];
        }

        return [.. all.Where(session => session.HasOpened(namespaceName))];
    }

    private Cc30Session[] Of(Func<Cc30Session, bool> match)
    {
        lock (_lock)
        {
            return [.. _sessions.Where(match)];
        }
    }

    private void Leave(Cc30Session session)
    {
        lock (_lock)
        {
            _sessions.Remove(session);
        }
    }

    private sealed class Membership(Cc30Sockets sockets, Cc30Session session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                sockets.Leave(session);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining cc30: {Count} socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);
    }
}
