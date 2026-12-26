using Platform.Core.Identity;

namespace Platform.GameHost.Realtime;

/// <summary>
/// Two books of each login, under the login a socket AUTHENTICATED as (review round 3: keyed by the admission handle,
/// anyone holding a handle — no secret — could evict the player's sockets, and a minigame socket reused for the next
/// account counted under the wrong login):
/// <list type="bullet">
/// <item>its logged-in zone sessions (<see cref="Register"/>): whom an end of the login kicks, and what the sweep checks;</item>
/// <item>its sockets' PLACES (<see cref="Hold"/>): a socket takes one at its first LogIn and keeps it — through LogOuts and
///   LogIns refused — until it ends or authenticates as another login. Past <see cref="MaxSocketsPerLogin"/> the OLDEST
///   socket is closed: one account could otherwise hold any number of sockets (review round 2), and refusing the newest
///   would lock out a player whose old sockets are still dying after a network switch (the keep-alive needs up to 40 s to
///   notice). Counted by the zones logged in instead, a socket that logged in and out over and over held a place only
///   between the two: one account kept any number of sockets open and filled the host's cap (review P4.6 round 2).</item>
/// </list>
/// Sockets that never log in are bounded by the login deadline and the per-address opening limit instead. In process: the
/// game host is one process (deploy/compose.yml).
/// </summary>
/// <remarks>
/// Also the TOMBSTONES of logins known ended (docs/THIET-KE-P4.md §4.5.3): a LogIn may read its login live just before
/// the end commits, and register after the end was heard. <see cref="End"/> and <see cref="Register"/> take the same lock,
/// so one sees the other — the end kicks the session it found, or the registration finds the tombstone and kicks itself.
/// Both may happen; a kick finding its zone already logged out does nothing.
/// </remarks>
internal sealed class SocketRegistry(TimeProvider time, RealtimeOptions options)
{
    /// <summary>
    /// A tab holds two sockets (lobby and minigame); the rest is room for sockets not yet known dead. Past 8 tabs of one
    /// login, each new socket's login closes the oldest, whose tab then reconnects — when it is shown (client patch #4) —
    /// and closes the next: tabs take turns.
    /// </summary>
    public const int MaxSocketsPerLogin = 16;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, LinkedList<SocketSession>> _byLogin = [];
    private readonly Dictionary<long, LinkedList<SocketSession>> _placesByLogin = [];
    private readonly Dictionary<long, (LoginEnd Reason, long At)> _tombstones = [];

    /// <summary>For sessions built without a host (the close tests): the system clock, the default sweep.</summary>
    public SocketRegistry()
        : this(TimeProvider.System, RealtimeOptions.FromConfiguration(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()))
    {
    }

    /// <summary>At least two sweeps: an end heard just before a sweep is still known through the next one.</summary>
    public TimeSpan TombstoneLifetime { get; } = 2 * options.SweepInterval;

    /// <summary>
    /// Enters a zone session under its login. A login with a tombstone kicks it right away (its LogIn read the database
    /// before the end committed).
    /// </summary>
    public IDisposable Register(long loginId, SocketSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        LoginEnd? ended = null;
        LinkedListNode<SocketSession> node;
        lock (_lock)
        {
            node = Add(_byLogin, loginId, session);
            if (_tombstones.TryGetValue(loginId, out var tombstone))
            {
                ended = tombstone.Reason;
            }
        }

        if (ended is { } reason)
        {
            session.Kick(loginId, reason);
        }

        return new Registration(this, _byLogin, loginId, node);
    }

    /// <summary>
    /// A socket's place under the login it authenticated as, kept until it ends or authenticates as another (the caller
    /// gives it up then); past <see cref="MaxSocketsPerLogin"/>, the oldest socket holding one is closed.
    /// </summary>
    public IDisposable Hold(long loginId, SocketSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        SocketSession? evicted = null;
        LinkedListNode<SocketSession> node;
        lock (_lock)
        {
            node = Add(_placesByLogin, loginId, session);
            var places = node.List!;
            if (places.Count > MaxSocketsPerLogin)
            {
                evicted = places.First!.Value;
                places.RemoveFirst();
            }
        }

        evicted?.Evict();
        return new Registration(this, _placesByLogin, loginId, node);
    }

    /// <summary>The places held under a login: the tests' view of the cap's book.</summary>
    internal int PlacesOf(long loginId)
    {
        lock (_lock)
        {
            return _placesByLogin.TryGetValue(loginId, out var places) ? places.Count : 0;
        }
    }

    /// <summary>
    /// The login ended: a tombstone for registrations still to come, and every session logged in with it kicked. Returns
    /// how many sessions were kicked here.
    /// </summary>
    public int End(long loginId, LoginEnd reason)
    {
        SocketSession[] sessions;
        lock (_lock)
        {
            _tombstones[loginId] = (reason, time.GetTimestamp());
            sessions = _byLogin.TryGetValue(loginId, out var list) ? [.. list] : [];
        }

        foreach (var session in sessions)
        {
            session.Kick(loginId, reason);
        }

        return sessions.Length;
    }

    /// <summary>
    /// The minigame zones logged in with <paramref name="loginId"/> here are handed to the game they follow unasked
    /// (<see cref="IMiniGameFollower"/>), each in its turn on its socket's work loop; one that logs in later is handed to it as it does. Any
    /// thread.
    /// </summary>
    public void FollowMiniGame(long loginId)
    {
        SocketSession[] sessions;
        lock (_lock)
        {
            sessions = _byLogin.TryGetValue(loginId, out var list) ? [.. list.Distinct()] : [];
        }

        foreach (var session in sessions)
        {
            session.FollowMiniGame(loginId);
        }
    }

    /// <summary>Whether a login has a tombstone here (its end was learnt, its lifetime not over): the tests' view of an end.</summary>
    internal bool HasTombstone(long loginId)
    {
        lock (_lock)
        {
            return _tombstones.ContainsKey(loginId);
        }
    }

    /// <summary>The logins with a zone logged in on this process, for the sweep.</summary>
    public long[] LoginIds()
    {
        lock (_lock)
        {
            return [.. _byLogin.Keys];
        }
    }

    /// <summary>
    /// Forgets tombstones older than <see cref="TombstoneLifetime"/>: a process running for months would otherwise keep
    /// every login that ever ended on it. Returns how many it forgot.
    /// </summary>
    public int PruneTombstones()
    {
        var forgotten = 0;
        lock (_lock)
        {
            foreach (var (loginId, tombstone) in _tombstones.ToArray())
            {
                if (time.GetElapsedTime(tombstone.At) > TombstoneLifetime)
                {
                    _tombstones.Remove(loginId);
                    forgotten++;
                }
            }
        }

        return forgotten;
    }

    /// <summary>Under the lock.</summary>
    private static LinkedListNode<SocketSession> Add(Dictionary<long, LinkedList<SocketSession>> book, long loginId, SocketSession session)
    {
        if (!book.TryGetValue(loginId, out var sessions))
        {
            book[loginId] = sessions = new LinkedList<SocketSession>();
        }

        return sessions.AddLast(session);
    }

    private void Unregister(Dictionary<long, LinkedList<SocketSession>> book, long loginId, LinkedListNode<SocketSession> node)
    {
        lock (_lock)
        {
            // An evicted socket left the list when it was evicted.
            if (node.List is { } sessions)
            {
                sessions.Remove(node);
                if (sessions.Count == 0)
                {
                    book.Remove(loginId);
                }
            }
        }
    }

    private sealed class Registration(SocketRegistry registry, Dictionary<long, LinkedList<SocketSession>> book, long loginId, LinkedListNode<SocketSession> node)
        : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                registry.Unregister(book, loginId, node);
            }
        }
    }
}
