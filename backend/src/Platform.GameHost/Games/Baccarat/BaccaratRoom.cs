using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// A guest of the virtual table for a round (<see cref="BaccaratVirtualTable"/>): a crowd name's id and name with the money the
/// virtual table gives it — no socket, no wallet behind it.
/// </summary>
internal readonly record struct BaccaratGuest(long PlayerId, string DisplayName, long Money);

/// <summary>
/// The one Baccarat Kim Tài table as this host holds it — Sicbo's room: the sockets that joined it, their players' balances,
/// the round's guests (the virtual table's crowd names, <see cref="BaccaratVirtualTable"/>), the seven seats and the table's
/// chat. The seats go to the seven richest at the table, a player or a guest alike, chosen anew each round (Sicbo's rule of
/// 2026-10-14: "người với bot như nhau, ai nhiều tiền thì được ngồi ghế"), and a player who joins among the seven richest sits
/// at once, in an empty seat or a poorer guest's. A player's balances come from the join's or the round's read and from the
/// bus (<see cref="Cc30Bus"/>), newest kept; a guest's money is the virtual table's alone, which no balance of the bus
/// touches. Every member is a socket of this host: a player on two hosts is counted by each — only one colour serves at a
/// time. The chat is this host's too: a line reaches the sockets of the host that tells it (<see cref="Tell"/>).
/// </summary>
internal sealed class BaccaratRoom(Cc30Clock clock)
{
    public const string TableId = BaccaratWire.TableId;

    public const int SeatCount = BaccaratWire.SeatCount;

    /// <summary>Chat lines the table keeps for a <c>get-chat-history</c>.</summary>
    public const int ChatKept = 40;

    /// <summary>The table's presence channel, opened by the client as /p-&lt;id&gt; (BTGameStateTable.ts:104-107).</summary>
    public static readonly string TableNamespace = Cc30Wire.NamespaceOf(BaccaratWire.TableChannel);

    private readonly Lock _lock = new();
    private readonly Dictionary<long, Member> _members = [];
    private readonly Dictionary<long, BaccaratGuest> _guests = [];
    private readonly Queue<JsonObject> _chat = new(ChatKept);
    private long[] _seated = [];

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

    /// <summary>The round's guests at the table: the virtual table's crowd names, none while it is off.</summary>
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

    /// <summary>The avatar the player is shown with, by name ("avatar_NN"): the lobby's, as the REST login gives it.</summary>
    public static string AvatarOf(long playerId) => Cc30Rest.AvatarOf(playerId);

    /// <summary>The socket joined the table with the player's balances as read for its join.</summary>
    public void Join(BaccaratSession session, PlayerBalances balances)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (_lock)
        {
            Admit(session.PlayerId, session.DisplayName, balances).Sessions.Add(session);
        }
    }

    public void Leave(BaccaratSession session)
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
            Admit(playerId, displayName, balances);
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

    /// <summary>A guest's money as the virtual table moved it (<see cref="BaccaratVirtualTable"/>); nothing for anybody else.</summary>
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
    public BaccaratSession[] Sessions()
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
    public void Seat(IReadOnlyList<BaccaratGuest> guests)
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
    public (int Seats, long StandingPlayersMoney) SeatsFor(IReadOnlyList<BaccaratGuest> guests)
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

    /// <summary>The round's guests: the crowd names the virtual table has at the table now, with their money.</summary>
    public IReadOnlyList<BaccaratGuest> Guests()
    {
        lock (_lock)
        {
            return [.. _guests.Values];
        }
    }

    /// <summary>
    /// Everybody at the table, the richest first (ties: the lower id): the players with a socket here and the round's guests,
    /// each with the money the table holds — the players list of the table (<c>getTablePlayers</c>, BaccaratRest).
    /// </summary>
    public IReadOnlyList<BaccaratSeat> Everybody()
    {
        lock (_lock)
        {
            return [.. _members.Values.Select(SeatOf)
                .Concat(_guests.Values.Where(guest => !_members.ContainsKey(guest.PlayerId)).Select(SeatOf))
                .OrderByDescending(seat => seat.Money)
                .ThenBy(seat => seat.PlayerId)];
        }
    }

    /// <summary>The round's seats as they stand, in seat order: each with its money now, the ones who left the table gone.</summary>
    public IReadOnlyList<BaccaratSeat> Seats()
    {
        lock (_lock)
        {
            var seats = new List<BaccaratSeat>(_seated.Length);
            foreach (var playerId in _seated)
            {
                if (_members.TryGetValue(playerId, out var member))
                {
                    seats.Add(SeatOf(member));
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
    /// A chat line of the table — <c>chat-message</c> on its channel ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId,
    /// av}, as Sicbo's) — under its writer's id, written once: kept for the next <c>get-chat-history</c>, and queued, encoded
    /// once, to every socket of this host that opened the channel. The client splits it at the first ":::" and shows the text
    /// over the writer's seat when the id is seated, in the chat box alone otherwise (GameWriter3971.ts:507-527). A player's
    /// line (<see cref="BaccaratSession"/>) and a guest's (<see cref="BaccaratBotChatter"/>) alike.
    /// </summary>
    public void Tell(long writerId, string writerName, string text)
    {
        ArgumentNullException.ThrowIfNull(writerName);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = writerId.ToString(CultureInfo.InvariantCulture) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = TableId,
            ["av"] = AvatarOf(writerId),
        };
        lock (_lock)
        {
            if (_chat.Count == ChatKept)
            {
                _chat.Dequeue();
            }

            _chat.Enqueue(line);
        }

        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30Wire.SendChat, Cc30Wire.Presence, clock.NowMilliseconds, BaccaratWire.ServiceId, Cc30Session.NewId(), line, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(TableNamespace, json)];
        foreach (var session in Sessions())
        {
            session.SendTable(group);
        }
    }

    /// <summary>The lines kept, oldest first, each a copy.</summary>
    public JsonArray ChatHistory()
    {
        lock (_lock)
        {
            return [.. _chat.Select(line => line.DeepClone())];
        }
    }

    // The player at the table, with the balances read for its join; seated at once if a seat is free to it. Under the lock.
    private Member Admit(long playerId, string displayName, PlayerBalances balances)
    {
        if (!_members.TryGetValue(playerId, out var member))
        {
            _members[playerId] = member = new Member(playerId, displayName, balances);
        }

        member.Offer(balances);
        SeatIfStanding(playerId);
        return member;
    }

    // Everybody at the table with the money the table holds, the richest first (ties: the lower id). Under the lock.
    private IEnumerable<(long PlayerId, long Money)> Ranked() =>
        _members.Values.Select(member => (member.PlayerId, Money: member.Balances.Gold))
            .Concat(_guests.Values.Select(guest => (guest.PlayerId, guest.Money)))
            .OrderByDescending(entry => entry.Money)
            .ThenBy(entry => entry.PlayerId);

    private static BaccaratSeat SeatOf(Member member) => new(member.PlayerId, member.DisplayName, AvatarOf(member.PlayerId), member.Balances.Gold);

    private static BaccaratSeat SeatOf(BaccaratGuest guest) => new(guest.PlayerId, guest.DisplayName, AvatarOf(guest.PlayerId), guest.Money);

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

    private sealed class Member(long playerId, string displayName, PlayerBalances balances)
    {
        public long PlayerId { get; } = playerId;

        public string DisplayName { get; } = displayName;

        public PlayerBalances Balances { get; private set; } = balances;

        public HashSet<BaccaratSession> Sessions { get; } = [];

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
