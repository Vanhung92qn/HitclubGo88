using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The lobby zones logged in on this process, by player: where the lobby's pushes go (docs/THIET-KE-P4.md §4.6) — a
/// player's balances and badges to each of its lobbies (every tab), the ticker and the news to all of them. In process, as
/// the <see cref="SocketRegistry"/>: every game host keeps its own, and the bus reaches them all.
/// </summary>
/// <remarks>
/// A lobby joins as soon as its LogIn knows the player, BEFORE it reads the balances it answers with: a change committed
/// after that read is pushed to it — queued behind the LogIn on its work loop — and one committed before is in the read. No
/// change falls between the two.
/// </remarks>
internal sealed class LobbyDirectory
{
    private readonly Lock _lock = new();
    private readonly Dictionary<long, List<LobbyMember>> _byPlayer = [];

    /// <summary>A lobby of <paramref name="playerId"/> hears its balances and the ticker from now on, until disposed.</summary>
    public LobbyMember Join(long playerId, ILobbyListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        var member = new LobbyMember(this, playerId, listener);
        lock (_lock)
        {
            if (!_byPlayer.TryGetValue(playerId, out var members))
            {
                _byPlayer[playerId] = members = [];
            }

            members.Add(member);
        }

        return member;
    }

    /// <summary>A player's balances, offered to each of its lobbies. Returns how many lobbies it has here.</summary>
    public int Offer(PlayerBalances balances)
    {
        LobbyMember[] members;
        lock (_lock)
        {
            if (!_byPlayer.TryGetValue(balances.PlayerId, out var list))
            {
                return 0;
            }

            members = [.. list];
        }

        // Outside the lock: an offer may queue work on a socket.
        TellEach(members, member => member.Offer(balances));
        return members.Length;
    }

    /// <summary>The ticker changed: every lobby is told. Returns how many there are.</summary>
    public int TickerChanged()
    {
        var members = All();
        TellEach(members, member => member.Listener.TickerChanged());
        return members.Length;
    }

    /// <summary>A player's badges (<c>player.inbox</c>), offered to each of its lobbies here — every tab. Returns how many.</summary>
    public int OfferInbox(long playerId, InboxBadge badge)
    {
        var members = Of(playerId);
        TellEach(members, member => member.OfferInbox(badge));
        return members.Length;
    }

    /// <summary>News was published (<c>lobby.news</c>): every lobby here has news new to it. Returns how many.</summary>
    public int NewsPublished()
    {
        var members = All();
        TellEach(members, member => member.OfferNewNews());
        return members.Length;
    }

    /// <summary>The lobbies of <paramref name="playerIds"/> here, each with the badge events that reached it: what a read of their badges answers.</summary>
    public List<BadgeAsk> BadgeAsks(IEnumerable<long> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        var asks = new List<BadgeAsk>();
        foreach (var playerId in playerIds)
        {
            asks.AddRange(Of(playerId).Select(member => new BadgeAsk(member, member.BadgeEvents)));
        }

        return asks;
    }

    private LobbyMember[] All()
    {
        lock (_lock)
        {
            return [.. _byPlayer.Values.SelectMany(list => list)];
        }
    }

    private LobbyMember[] Of(long playerId)
    {
        lock (_lock)
        {
            return _byPlayer.TryGetValue(playerId, out var list) ? [.. list] : [];
        }
    }

    /// <summary>
    /// Every member told, whatever one of them threw — its socket's line, written on this caller's thread (the bus's): the
    /// members after it were never told (review P4.6 round 9). The faults go on together once every member was.
    /// </summary>
    private static void TellEach(LobbyMember[] members, Action<LobbyMember> tell)
    {
        List<Exception>? faults = null;
        foreach (var member in members)
        {
            try
            {
                tell(member);
            }
            catch (Exception ex)
            {
                (faults ??= []).Add(ex);
            }
        }

        if (faults is not null)
        {
            throw new AggregateException(faults);
        }
    }

    /// <summary>The players with a lobby logged in on this process (a resync reads their balances again).</summary>
    public long[] PlayerIds()
    {
        lock (_lock)
        {
            return [.. _byPlayer.Keys];
        }
    }

    internal void Leave(LobbyMember member)
    {
        lock (_lock)
        {
            if (_byPlayer.TryGetValue(member.PlayerId, out var members) && members.Remove(member) && members.Count == 0)
            {
                _byPlayer.Remove(member.PlayerId);
            }
        }
    }
}

/// <summary>Where a lobby's pushes are queued: the socket whose lobby zone it is.</summary>
internal interface ILobbyListener
{
    /// <summary>
    /// Balances wait in <paramref name="member"/>: queue the work that shows them. False when it could not be queued; the
    /// next offer tries again. Any thread; never waits.
    /// </summary>
    bool BalanceOffered(LobbyMember member);

    /// <summary>
    /// The ticker changed, or this lobby's badges did: queue the work that sends cmd 104 as it stands in its turn. Any thread;
    /// never waits.
    /// </summary>
    void TickerChanged();

    /// <summary>
    /// News was published, whether or not it changed what the lobby's cmd 104 says: a wire that counts its unread news by a call of
    /// its own (generation B) queues the nudge that makes the client ask again; one that reads cmd 104's own numbers does nothing
    /// here, since <see cref="TickerChanged"/> was called already if there was anything to say. Any thread; never waits.
    /// </summary>
    void NewsPublished();
}

/// <summary>
/// One lobby zone logged in as a player, in the <see cref="LobbyDirectory"/>, from its LogIn to its LogOut, kick or socket
/// end: the balances pushed to it wait here for its socket's work loop, and what it shows is kept here. Balances from any
/// source — the bus, a resync, a cmd 310 — are compared by their positions (<see cref="PlayerBalances.IsNewerThan"/>), never
/// by arrival: an event late or delivered twice moves nothing back. A lobby logged in again is a new member, so nothing
/// meant for the old login reaches the new one.
/// </summary>
internal sealed class LobbyMember : IDisposable
{
    private readonly LobbyDirectory _directory;
    private readonly Lock _lock = new();
    private PlayerBalances? _offered;
    private bool _queued;
    private int _left;

    // The lobby's bell and news mark (cmd 104 ur, na), and the badge events that reached it: under _lock.
    private InboxBadge _badge;
    private long _badgeEvents;
    private long _newsPublished;

    internal LobbyMember(LobbyDirectory directory, long playerId, ILobbyListener listener)
    {
        _directory = directory;
        PlayerId = playerId;
        Listener = listener;
    }

    public long PlayerId { get; }

    public ILobbyListener Listener { get; }

    /// <summary>Work loop only: the balances the lobby shows — its LogIn's read, then each newer one. Null before the read.</summary>
    public PlayerBalances? Shown { get; private set; }

    /// <summary>Work loop only: shows <paramref name="balances"/> if none are shown or they are newer. True if it did.</summary>
    public bool TryShow(PlayerBalances balances)
    {
        CheckPlayer(balances);
        if (Shown is { } shown && !balances.IsNewerThan(shown))
        {
            return false;
        }

        Shown = balances;
        return true;
    }

    /// <summary>
    /// Any thread: balances for this lobby. The newest of those offered waits, and one work item at most is queued for
    /// them; it takes whichever is newest in its turn.
    /// </summary>
    public void Offer(PlayerBalances balances)
    {
        CheckPlayer(balances);
        lock (_lock)
        {
            if (_offered is not { } offered || balances.IsNewerThan(offered))
            {
                _offered = balances;
            }

            if (_queued)
            {
                return;
            }

            _queued = true;
        }

        var queued = false;
        try
        {
            queued = Listener.BalanceOffered(this);
        }
        finally
        {
            if (!queued)
            {
                // The socket's queue is full or closing — or its report of that threw, on this caller's thread: the balances
                // wait here for the next offer. Left "queued" by a line that threw, the lobby was never pushed to again (review
                // P4.6 round 9).
                lock (_lock)
                {
                    _queued = false;
                }
            }
        }
    }

    /// <summary>Work loop: the newest balances offered since the last take, if any. From now on an offer queues work again.</summary>
    public PlayerBalances? Take()
    {
        lock (_lock)
        {
            _queued = false;
            var offered = _offered;
            _offered = null;
            return offered;
        }
    }

    /// <summary>
    /// Any thread: what the lobby's cmd 104 says on the bell and the news mark (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4) —
    /// (0, false) as its LogIn's reply says, until a read or an event says otherwise.
    /// </summary>
    public InboxBadge Badge
    {
        get
        {
            lock (_lock)
            {
                return _badge;
            }
        }
    }

    /// <summary>
    /// Any thread: how many times news was published while this lobby has been here. A wire whose unread news is a call of its own
    /// (generation B: the inbox's <c>inbox_system</c>) is nudged once per rise of this, whatever the news mark says — the mark is a
    /// yes-or-no that lights once and never falls, so a second item would never move it (<see cref="OfferNewNews"/>).
    /// </summary>
    public long NewsPublishes
    {
        get
        {
            lock (_lock)
            {
                return _newsPublished;
            }
        }
    }

    /// <summary>Any thread: the badge events that reached this lobby so far — a read asked for now is older than any that comes after.</summary>
    public long BadgeEvents
    {
        get
        {
            lock (_lock)
            {
                return _badgeEvents;
            }
        }
    }

    /// <summary>
    /// Any thread: the player's badges as a <c>player.inbox</c> told them — newer than any read asked for before it. A cmd 104
    /// is queued when they change what the lobby shows.
    /// </summary>
    public void OfferInbox(InboxBadge badge) => _ = ChangeBadge(_ => badge, fromEvent: true, eventsAtAsk: 0);

    /// <summary>
    /// Any thread: news was published (<c>lobby.news</c>): the lobby's count of publishes rises, then its news mark lights — a cmd 104
    /// queued if it was off. The count rises first, so the push that a lit mark queues reads it already.
    /// <para>
    /// The mark lights ONCE and never falls, so from the second item on it queues nothing: then the news event itself is what tells the
    /// listener (<see cref="ILobbyListener.NewsPublished"/>), which a wire that counts its inbox by a call of its own answers with a
    /// nudge. One push either way — never two for one item.
    /// </para>
    /// </summary>
    public void OfferNewNews()
    {
        lock (_lock)
        {
            _newsPublished++;
        }

        if (!ChangeBadge(static shown => shown with { NewNews = true }, fromEvent: true, eventsAtAsk: 0))
        {
            Listener.NewsPublished();
        }
    }

    /// <summary>
    /// Any thread: the badges a read found, asked for when <paramref name="eventsAtAsk"/> events had reached the lobby — dropped
    /// if one came since: it is newer than the read. A cmd 104 is queued when they change what the lobby shows.
    /// </summary>
    public void OfferBadgeRead(InboxBadge badge, long eventsAtAsk) => _ = ChangeBadge(_ => badge, fromEvent: false, eventsAtAsk);

    /// <returns>Whether the badges changed and the listener was told; false when nothing moved.</returns>
    private bool ChangeBadge(Func<InboxBadge, InboxBadge> change, bool fromEvent, long eventsAtAsk)
    {
        lock (_lock)
        {
            if (fromEvent)
            {
                _badgeEvents++;
            }
            else if (_badgeEvents != eventsAtAsk)
            {
                return false;
            }

            var badge = change(_badge);
            if (badge == _badge)
            {
                return false;
            }

            _badge = badge;
        }

        // Outside the lock, as an offer of balances: the push reads the badges in its turn.
        Listener.TickerChanged();
        return true;
    }

    /// <summary>Leaves the directory: nothing more is pushed to this lobby.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _left, 1) == 0)
        {
            _directory.Leave(this);
        }
    }

    private void CheckPlayer(PlayerBalances balances)
    {
        if (balances.PlayerId != PlayerId)
        {
            throw new ArgumentException($"Balances of player {balances.PlayerId} offered to a lobby of player {PlayerId}.", nameof(balances));
        }
    }
}
