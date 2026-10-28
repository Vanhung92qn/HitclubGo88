using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// The one Baccarat Kim Tài table as this host holds it — Sicbo's room without its virtual guests (the virtual table comes
/// later, docs/THIET-KE-BACCARAT.md §4.12): the sockets that joined it, their players' balances, the seven seats and the
/// table's chat. The seats go to the seven richest at the table, chosen anew each round; a player who joins among the seven
/// richest sits at once in an empty seat. A player's balances come from the join's or the round's read and from the bus
/// (<see cref="Cc30Bus"/>), newest kept. Every member is a socket of this host: a player on two hosts is counted by each —
/// only one colour serves at a time. The chat is this host's too: a line reaches the sockets of the host that tells it.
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

    /// <summary>A player's balances, kept when newer than what the table holds; false for anybody else, or not newer.</summary>
    public bool Offer(PlayerBalances balances)
    {
        lock (_lock)
        {
            return _members.TryGetValue(balances.PlayerId, out var member) && member.Offer(balances);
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

    /// <summary>A round's seats: the seven richest at the table sit — ties to the lower id —, the richest first, for the round.</summary>
    public void Seat()
    {
        lock (_lock)
        {
            _seated = [.. Ranked().Take(SeatCount).Select(member => member.PlayerId)];
        }
    }

    /// <summary>Everybody at the table, the richest first (ties: the lower id): the players list (<c>getTablePlayers</c>).</summary>
    public IReadOnlyList<BaccaratSeat> Everybody()
    {
        lock (_lock)
        {
            return [.. Ranked().Select(SeatOf)];
        }
    }

    /// <summary>The round's seats as they stand, in seat order: each with its money now, the ones who left the table gone.</summary>
    public IReadOnlyList<BaccaratSeat> Seats()
    {
        lock (_lock)
        {
            return [.. _seated.Where(_members.ContainsKey).Select(playerId => SeatOf(_members[playerId]))];
        }
    }

    /// <summary>
    /// A chat line of the table — <c>chat-message</c> on its channel ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId,
    /// av}, as Sicbo's) — under its writer's id, written once: kept for the next <c>get-chat-history</c>, and queued, encoded
    /// once, to every socket of this host that opened the channel.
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

    // Everybody at the table, the richest first (ties: the lower id). Under the lock.
    private IEnumerable<Member> Ranked() =>
        _members.Values.OrderByDescending(member => member.Balances.Gold).ThenBy(member => member.PlayerId);

    private static BaccaratSeat SeatOf(Member member) => new(member.PlayerId, member.DisplayName, AvatarOf(member.PlayerId), member.Balances.Gold);

    // A player without a seat sits at once in an empty seat — a seated player's who left — or a free one. A seated player keeps
    // its seat through the round: the next round seats everybody anew. Under the lock.
    private void SeatIfStanding(long playerId)
    {
        if (Array.IndexOf(_seated, playerId) >= 0)
        {
            return;
        }

        var empty = Array.FindIndex(_seated, id => !_members.ContainsKey(id));
        if (empty >= 0)
        {
            _seated[empty] = playerId;
        }
        else if (_seated.Length < SeatCount)
        {
            _seated = [.. _seated, playerId];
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
