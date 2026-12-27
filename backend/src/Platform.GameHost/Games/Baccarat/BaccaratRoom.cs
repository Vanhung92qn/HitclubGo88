using Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// A Baccarat table as this host holds it: the crowded cc30 table (<see cref="Cc30Table"/>) under the name of this game — the
/// sockets that joined it, their players' balances, the round's guests (<see cref="BaccaratVirtualTable"/>), the seats and
/// the table's chat. One table for everybody. Every version of the game has one of these (Kim Tài's and Classic's): what
/// differs is the service id, the table id on the wire and HOW MANY SEATS it draws — seven at Kim Tài, six at Classic
/// (ConfigBacarat.js:42 MAX_SEAT, docs/cong/go88/HOP-DONG-BACCARAT-3997.md §1) — not what the table holds.
/// </summary>
internal sealed class BaccaratRoom : Cc30Table
{
    /// <summary>Kim Tài's table, its chat kept in memory alone and every line of it: the tests'.</summary>
    public BaccaratRoom(Cc30Clock clock)
        : this(clock, BaccaratVariants.KimTaiGameId, BaccaratWire.ServiceId, BaccaratWire.TableId, BaccaratWire.SeatCount, null, null)
    {
    }

    /// <param name="gameId">The version the table plays (<see cref="BaccaratVariants"/>): what its bot settings and its chat's tail go by.</param>
    /// <param name="serviceId">The version's service id on the wire: every message of the table carries it.</param>
    /// <param name="tableId">The version's table id: its channel is presence-&lt;id&gt;, and its chat lines name it as groupId.</param>
    /// <param name="seatCount">How many seats its client draws: a guest past them stands.</param>
    /// <param name="tails">The rooms' tails: the chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    public BaccaratRoom(
        Cc30Clock clock, short gameId, string serviceId, string tableId, int seatCount, BotChatTails? tails, IBotKnobs? knobs)
        : base(
            clock,
            BaccaratVariants.Has(gameId)
                ? gameId
                : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Baccarat has this game id."),
            serviceId,
            tableId,
            seatCount,
            tails,
            knobs)
    {
    }
}
