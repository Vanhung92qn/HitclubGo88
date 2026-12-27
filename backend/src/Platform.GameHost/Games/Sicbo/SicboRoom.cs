using Games.Sicbo;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// A Sicbo table as this host holds it: the crowded cc30 table (<see cref="Cc30Table"/>) under the name of this game — the
/// sockets that joined it, their players' balances, the round's guests (<see cref="SicboVirtualTable"/>), the seven seats and
/// the table's chat. One table for everybody, as the live game shows it (docs/THIET-KE-SICBO.md §4.12). Every version of the
/// game has one of these (Tài Phú's and Dragon's): what differs is the service id and the table id on the wire, not what the
/// table holds.
/// </summary>
internal sealed class SicboRoom : Cc30Table
{
    /// <summary>Tài Phú's table, its chat kept in memory alone and every line of it: the tests'.</summary>
    public SicboRoom(Cc30Clock clock, short gameId)
        : this(clock, gameId, SicboWire.ServiceId, SicboWire.TableId, null, null)
    {
    }

    /// <param name="gameId">The version the table plays (<see cref="SicboVariants"/>): what its bot settings and its chat's tail go by.</param>
    /// <param name="serviceId">The version's service id on the wire: every message of the table carries it.</param>
    /// <param name="tableId">The version's table id: its channel is presence-&lt;id&gt;, and its chat lines name it as groupId.</param>
    /// <param name="tails">The rooms' tails: the chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    public SicboRoom(Cc30Clock clock, short gameId, string serviceId, string tableId, BotChatTails? tails, IBotKnobs? knobs)
        : base(
            clock,
            SicboVariants.Find(gameId) is not null
                ? gameId
                : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sicbo has this game id."),
            serviceId,
            tableId,
            SicboWire.SeatCount,
            tails,
            knobs)
    {
    }
}
