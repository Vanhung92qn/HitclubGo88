using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.Protocol.Cc30;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// A guest of a cc30 table for a round (the game's virtual table): a bot's id and name with the money the virtual table gives
/// it — no socket, no wallet behind it.
/// </summary>
internal readonly record struct Cc30Guest(long PlayerId, string DisplayName, long Money);

/// <summary>
/// A socket at a cc30 table, as the table needs it: who it belongs to and how to queue it the table's channel. Each game, and
/// each version of a game, has its own seat (<c>SicboSession</c> for Sicbo Tài Phú, <c>SicboDragonSession</c> for Sicbo Dragon,
/// <c>BaccaratSession</c> for Baccarat) and the table holds them all the same way — the frames differ, the bookkeeping does not.
/// </summary>
internal interface ICc30Member
{
    long PlayerId { get; }

    string DisplayName { get; }

    /// <summary>The avatar its player is shown with, by the atlas's own name (<see cref="Cc30Session.Avatar"/>).</summary>
    string Avatar { get; }

    /// <summary>A message of the table's channel, encoded once for all: queued only once this socket opened that channel.</summary>
    void SendTable(Cc30WireMessage[] group);

    /// <summary>
    /// A message of the table's CHAT channel. For most games that is the table's own channel, so the default sends it there and
    /// they need no line of their own; a game whose bundle keeps the chat apart — Rồng Hổ 3919 filters it by language and rides
    /// presence-&lt;table&gt;-vi (gameState3919.js:145-148, BTGameStateTable3919.js:160-162) — overrides this, and its table
    /// names the group it was built with (<see cref="Cc30Table.ChatNamespace"/>).
    /// </summary>
    void SendChat(Cc30WireMessage[] group) => SendTable(group);

    /// <summary>A message to this socket alone, on its root.</summary>
    void SendPrivate(string eventName, JsonNode data, string serviceId);

    /// <summary>A message of the player's own row, numbered as it is queued so two tellers never give one client the same version.</summary>
    void SendVersioned(string eventName, Func<long, JsonNode> build);
}

/// <summary>
/// One crowded table of a cc30 game as this host holds it: the sockets that joined it, their players' balances, the round's
/// guests (the game's virtual table), the seats and the table's chat. One table for everybody, as the live games show it
/// (docs/THIET-KE-SICBO.md §4.12 for Sicbo, docs/THIET-KE-BACCARAT.md for Baccarat). The seats go to the richest at the table,
/// a player or a guest alike, chosen anew each round (owner, 2026-10-14: "người với bot như nhau, ai nhiều tiền thì được ngồi
/// ghế" — it replaces the players-first rule of 2026-10-13, under which a player poorer than the guests sat) — and a player
/// who joins among the richest sits at once, in an empty seat or a poorer guest's. A player's balances come from the join's or
/// the round's read and from the bus (<see cref="Cc30Sockets"/>), newest kept; a guest's money is the virtual table's alone,
/// which no balance of the bus touches — a guest is a real bot, whose real wallet may move in another game. Every member is a
/// socket of this host: a player on two hosts is counted by each — only one colour serves at a time.
/// The chat is this host's too: a line reaches the sockets of the host that tells it (<see cref="Tell"/>); its last lines are
/// kept across a deploy (<see cref="Cc30ChatKept"/>).
/// A game names its own table after it (<c>SicboRoom</c>, <c>BaccaratRoom</c>): the name says which game, this class says what
/// a table holds. Nothing here knows a game's gates, its rounds or its frames.
/// </summary>
internal class Cc30Table
{
    /// <summary>Chat lines a table keeps for a <c>get-chat-history</c> (the clients show 20 at a join, GameDirector3979.ts:497).</summary>
    public const int ChatKept = 40;

    private readonly Cc30Clock _clock;
    private readonly Lock _lock = new();
    private readonly Dictionary<long, Member> _members = [];
    private readonly Dictionary<long, Cc30Guest> _guests = [];
    private readonly Cc30ChatKept _chat;
    private long[] _seated = [];

    /// <param name="clock">The host's clock: what a chat line is stamped with.</param>
    /// <param name="gameId">The platform's id of the game the table plays: what its bot settings and its chat's tail go by.</param>
    /// <param name="serviceId">The game's service id on the wire: every message of the table carries it.</param>
    /// <param name="tableId">The table's id: its channel is presence-&lt;id&gt;, and its chat lines name it as groupId.</param>
    /// <param name="seatCount">The seats the client draws: that many of the richest sit.</param>
    /// <param name="tails">The rooms' tails: the chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    /// <param name="chatGroup">
    /// The group the table's chat lines name, and so the channel they ride (presence-&lt;group&gt;). Null, the usual: the
    /// table's own id and its own channel. Rồng Hổ 3919 passes "&lt;tableId&gt;-vi", because its bundle filters the chat by
    /// language and opens a second channel for it (gameState3919.js:145-148, BTGameStateTable3919.js:160-162,
    /// BTGameState3919.js:1886-1918).
    /// </param>
    protected Cc30Table(
        Cc30Clock clock,
        short gameId,
        string serviceId,
        string tableId,
        int seatCount,
        BotChatTails? tails,
        IBotKnobs? knobs,
        string? chatGroup = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seatCount);
        GameId = gameId;
        ServiceId = serviceId;
        TableId = tableId;
        SeatCount = seatCount;
        TableNamespace = Cc30Wire.NamespaceOf(Cc30Wire.Presence + "-" + tableId);
        ChatGroup = string.IsNullOrEmpty(chatGroup) ? tableId : chatGroup;
        ChatNamespace = Cc30Wire.NamespaceOf(Cc30Wire.Presence + "-" + ChatGroup);
        _clock = clock;
        _chat = new Cc30ChatKept(gameId, string.Empty, ChatKept, clock, tails, knobs);
    }

    /// <summary>The platform's id of the game the table plays: what its bot settings and its chat's tail go by.</summary>
    public short GameId { get; }

    /// <summary>The game's service id on the wire.</summary>
    public string ServiceId { get; }

    /// <summary>The table's id: its presence channel is presence-&lt;id&gt;, opened as /p-&lt;id&gt; (BTGameStateTable.ts:104-107).</summary>
    public string TableId { get; }

    /// <summary>That channel as the client opens it.</summary>
    public string TableNamespace { get; }

    /// <summary>The seats the client draws: that many of the richest at the table sit.</summary>
    public int SeatCount { get; }

    /// <summary>
    /// What a chat line of this table names as its <c>groupId</c>, and what a <c>get-chat-history</c> asks for: the table
    /// itself, unless the game was built with a chat group of its own (Rồng Hổ 3919 appends the language).
    /// </summary>
    public string ChatGroup { get; }

    /// <summary>
    /// The channel a chat line rides, as the client opens it: the group's, so the group a line names and the channel it rides
    /// are always the same one — /p-&lt;table&gt; for most games, /p-&lt;table&gt;-vi for Rồng Hổ 3919. A client listens on
    /// one and reads the other, and a mismatch between them drops every line with no error anywhere.
    /// </summary>
    public string ChatNamespace { get; }

    /// <summary>Distinct players at the table with a socket of this host.</summary>
    public int PlayerCount
    {
        get
        {
            lock (_lock)
            {
                return _members.Count;
            }
        }
    }

    /// <summary>The round's guests at the table: the virtual table's bots, none while it is off.</summary>
    public int GuestCount
    {
        get
        {
            lock (_lock)
            {
                return _guests.Count;
            }
        }
    }

    /// <summary>The avatar a guest is shown with, by the atlas's own name (<see cref="Cc30Rest.AvatarOf"/>): a bot picks none.</summary>
    public static string AvatarOf(long playerId) => Cc30Rest.AvatarOf(playerId);

    /// <summary>The socket joined the table with the player's balances as read for its join.</summary>
    public void Join(ICc30Member session, PlayerBalances balances)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (_lock)
        {
            Admit(session.PlayerId, session.DisplayName, session.Avatar, balances).Sessions.Add(session);
        }
    }

    public void Leave(ICc30Member session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (_lock)
        {
            if (_members.TryGetValue(session.PlayerId, out var member) && member.Sessions.Remove(session) && member.Sessions.Count == 0)
            {
                _members.Remove(session.PlayerId);
            }
        }
    }

    /// <summary>A player at the table without a socket here: the tests' own, to seat players without sockets.</summary>
    internal void Join(long playerId, string displayName, PlayerBalances balances)
    {
        lock (_lock)
        {
            Admit(playerId, displayName, AvatarOf(playerId), balances);
        }
    }

    /// <summary>The tests' own: the player without a socket leaves the table.</summary>
    internal void Leave(long playerId)
    {
        lock (_lock)
        {
            _members.Remove(playerId);
        }
    }

    /// <summary>
    /// A player's balances, kept when newer than what the table holds; false for anybody else, or not newer. Never a guest's:
    /// its money is the virtual table's (<see cref="Show"/>).
    /// </summary>
    public bool Offer(PlayerBalances balances)
    {
        lock (_lock)
        {
            return _members.TryGetValue(balances.PlayerId, out var member) && member.Offer(balances);
        }
    }

    /// <summary>A guest's money as the game's virtual table moved it; nothing for anybody else.</summary>
    public void Show(long guestId, long money)
    {
        lock (_lock)
        {
            if (_guests.TryGetValue(guestId, out var guest))
            {
                _guests[guestId] = guest with { Money = money };
            }
        }
    }

    /// <summary>The player's main balance as the table holds it; null for a player not at it.</summary>
    public long? GoldOf(long playerId)
    {
        lock (_lock)
        {
            return _members.TryGetValue(playerId, out var member) ? member.Balances.Gold : null;
        }
    }

    /// <summary>Every socket at the table, now.</summary>
    public ICc30Member[] Sessions()
    {
        lock (_lock)
        {
            return [.. _members.Values.SelectMany(member => member.Sessions)];
        }
    }

    /// <summary>The players at the table, now.</summary>
    public long[] Players()
    {
        lock (_lock)
        {
            return [.. _members.Keys];
        }
    }

    /// <summary>
    /// A round's seats: <paramref name="guests"/> are its guests from now on (the virtual table's, with their money). The seven
    /// richest at the table sit, a player or a guest alike — by the money the table holds, ties to the lower id —, the richest
    /// first. They keep their seats through the round; a player who leaves the table leaves an empty seat, which a player
    /// joining among the seven richest takes.
    /// </summary>
    public void Seat(IReadOnlyList<Cc30Guest> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        lock (_lock)
        {
            _guests.Clear();
            foreach (var guest in guests)
            {
                if (!_members.ContainsKey(guest.PlayerId))
                {
                    _guests.TryAdd(guest.PlayerId, guest);
                }
            }

            _seated = [.. Ranked().Take(SeatCount).Select(entry => entry.PlayerId)];
        }
    }

    /// <summary>
    /// How <paramref name="guests"/> would sit beside the players at the table now (<see cref="Seat"/>): how many of them take a
    /// seat — the richest of them —, and the most a player left standing holds (0 for none). What the virtual table plans the
    /// seated guests' bets by: never below anybody standing.
    /// </summary>
    public (int Seats, long StandingPlayersMoney) SeatsFor(IReadOnlyList<Cc30Guest> guests)
    {
        ArgumentNullException.ThrowIfNull(guests);
        lock (_lock)
        {
            var everybody = _members.Values.Select(member => (member.PlayerId, Money: member.Balances.Gold, Guest: false))
                .Concat(guests.Where(guest => !_members.ContainsKey(guest.PlayerId)).Select(guest => (guest.PlayerId, guest.Money, Guest: true)))
                .OrderByDescending(entry => entry.Money)
                .ThenBy(entry => entry.PlayerId)
                .ToList();
            return (everybody.Take(SeatCount).Count(entry => entry.Guest),
                everybody.Skip(SeatCount).Where(entry => !entry.Guest).Select(entry => entry.Money).DefaultIfEmpty(0).Max());
        }
    }

    /// <summary>The round's guests: the bots the virtual table has at the table now, with their money.</summary>
    public IReadOnlyList<Cc30Guest> Guests()
    {
        lock (_lock)
        {
            return [.. _guests.Values];
        }
    }

    /// <summary>
    /// Everybody at the table, the richest first (ties: the lower id): the players with a socket here and the round's guests,
    /// each with the money the table holds — the players list of the table (<c>getTablePlayers</c>, the game's REST).
    /// </summary>
    public IReadOnlyList<Cc30TableSeat> Everybody()
    {
        lock (_lock)
        {
            return [.. _members.Values.Select(member => new Cc30TableSeat(member.PlayerId, member.DisplayName, member.Avatar, member.Balances.Gold))
                .Concat(_guests.Values.Where(guest => !_members.ContainsKey(guest.PlayerId)).Select(SeatOf))
                .OrderByDescending(seat => seat.Money)
                .ThenBy(seat => seat.PlayerId)];
        }
    }

    /// <summary>The round's seats as they stand, in seat order: each with its money now, the ones who left the table gone.</summary>
    public IReadOnlyList<Cc30TableSeat> Seats()
    {
        lock (_lock)
        {
            var seats = new List<Cc30TableSeat>(_seated.Length);
            foreach (var playerId in _seated)
            {
                if (_members.TryGetValue(playerId, out var member))
                {
                    seats.Add(new Cc30TableSeat(playerId, member.DisplayName, member.Avatar, member.Balances.Gold));
                }
                else if (_guests.TryGetValue(playerId, out var guest))
                {
                    seats.Add(SeatOf(guest));
                }
            }

            return seats;
        }
    }

    /// <summary>
    /// A chat line of the table — <c>chat-message</c> on its channel (live {senderName, content "&lt;id&gt;:::&lt;text&gt;",
    /// groupId, av}; Sicbo Dragon's GameWriter3979.ts:429-449, Baccarat's GameWriter3971.ts:507-527) — under its writer's id,
    /// written once: kept for the next <c>get-chat-history</c>, and queued, encoded once, to every socket of this host that
    /// opened the channel. The client splits it at the first ":::" and shows the text over the writer's seat when the id sits
    /// in <c>ps</c>, over the crowd otherwise (GameWriter3979.ts:432-434, BTPlayerManager.ts:389-410). A player's line (the
    /// game's session) and a bot's (the game's chatter) alike.
    /// </summary>
    public void Tell(long writerId, string writerName, string text)
    {
        ArgumentNullException.ThrowIfNull(writerName);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = writerId.ToString(CultureInfo.InvariantCulture) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = ChatGroup,
            ["av"] = AvatarShown(writerId),
        };
        _chat.Add(line);
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30Wire.SendChat, Cc30Wire.Presence, _clock.NowMilliseconds, ServiceId, Cc30Session.NewId(), line, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(ChatNamespace, json)];
        foreach (var session in Sessions())
        {
            session.SendChat(group);
        }
    }

    /// <summary>
    /// The lines a joining client gets, oldest first, each a copy (<see cref="Cc30ChatKept.History"/>), every one stamped with
    /// the table's chat group as it is NOW. 🔴 The stamp is not decoration: a line read back from the room's tail
    /// (<see cref="RestoreChatAsync"/>) carries the group it was written under, which is the wrong one for every line said
    /// before this table's group changed — and a client that filters by group drops such a line without a word.
    /// </summary>
    public JsonArray ChatHistory()
    {
        var history = _chat.History();
        var group = ChatGroup;
        foreach (var line in history)
        {
            if (line is JsonObject body)
            {
                body["groupId"] = group;
            }
        }

        return history;
    }

    /// <summary>The chat's last lines before this host started, read back with their time: before the bots' first line (the narrator's start).</summary>
    public Task RestoreChatAsync(CancellationToken cancellationToken) => _chat.RestoreAsync(cancellationToken);

    // The player at the table, with the balances read for its join; seated at once if a seat is free to it. Under the lock.
    private Member Admit(long playerId, string displayName, string avatar, PlayerBalances balances)
    {
        if (!_members.TryGetValue(playerId, out var member))
        {
            _members[playerId] = member = new Member(playerId, displayName, avatar, balances);
        }

        member.Offer(balances);
        SeatIfStanding(playerId);
        return member;
    }

    // The avatar a writer sits with: a player's own, a guest's by its id.
    private string AvatarShown(long writerId)
    {
        lock (_lock)
        {
            return _members.TryGetValue(writerId, out var member) ? member.Avatar : AvatarOf(writerId);
        }
    }

    // Everybody at the table with the money the table holds, the richest first (ties: the lower id). Under the lock.
    private IEnumerable<(long PlayerId, long Money)> Ranked() =>
        _members.Values.Select(member => (member.PlayerId, Money: member.Balances.Gold))
            .Concat(_guests.Values.Select(guest => (guest.PlayerId, guest.Money)))
            .OrderByDescending(entry => entry.Money)
            .ThenBy(entry => entry.PlayerId);

    private static Cc30TableSeat SeatOf(Cc30Guest guest) => new(guest.PlayerId, guest.DisplayName, AvatarOf(guest.PlayerId), guest.Money);

    // A player without a seat sits at once when it is among the seven richest at the table: in an empty seat — a seated
    // player's who left —, else in the poorest seated guest's when richer than it. A seated player keeps its seat through the
    // round, a poorer one too: the next round seats everybody anew. Under the lock.
    private void SeatIfStanding(long playerId)
    {
        if (Array.IndexOf(_seated, playerId) >= 0 || !Ranked().Take(SeatCount).Any(entry => entry.PlayerId == playerId))
        {
            return;
        }

        var empty = Array.FindIndex(_seated, id => !_members.ContainsKey(id) && !_guests.ContainsKey(id));
        if (empty >= 0)
        {
            _seated[empty] = playerId;
            return;
        }

        if (_seated.Length < SeatCount)
        {
            _seated = [.. _seated, playerId];
            return;
        }

        var gold = _members[playerId].Balances.Gold;
        var poorest = -1;
        for (var seat = 0; seat < _seated.Length; seat++)
        {
            if (_guests.TryGetValue(_seated[seat], out var guest)
                && (poorest < 0 || guest.Money < _guests[_seated[poorest]].Money
                    || (guest.Money == _guests[_seated[poorest]].Money && guest.PlayerId > _seated[poorest])))
            {
                poorest = seat;
            }
        }

        if (poorest >= 0 && (gold > _guests[_seated[poorest]].Money || (gold == _guests[_seated[poorest]].Money && playerId < _seated[poorest])))
        {
            _seated[poorest] = playerId;
        }
    }

    private sealed class Member(long playerId, string displayName, string avatar, PlayerBalances balances)
    {
        public long PlayerId { get; } = playerId;

        public string DisplayName { get; } = displayName;

        public string Avatar { get; } = avatar;

        public PlayerBalances Balances { get; private set; } = balances;

        public HashSet<ICc30Member> Sessions { get; } = [];

        public bool Offer(PlayerBalances offered)
        {
            if (!offered.IsNewerThan(Balances))
            {
                return false;
            }

            Balances = offered;
            return true;
        }
    }
}
