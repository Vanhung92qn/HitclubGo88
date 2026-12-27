using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// The one Baccarat Kim Tài table as this host holds it: the crowded cc30 table (<see cref="Cc30Table"/>) under the name of
/// this game — the sockets that joined it, their players' balances, the round's guests
/// (<see cref="BaccaratVirtualTable"/>), the seven seats and the table's chat.
/// </summary>
internal sealed class BaccaratRoom : Cc30Table
{
    /// <summary>The table of the game's one version, its chat kept in memory alone, its history every line kept: the tests'.</summary>
    public BaccaratRoom(Cc30Clock clock)
        : this(clock, BaccaratOptions.KimTai.GameId, null, null)
    {
    }

    /// <param name="gameId">The platform's id of the version the table plays: what its bot settings and its chat's tail go by.</param>
    /// <param name="tails">The rooms' tails: the chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    public BaccaratRoom(Cc30Clock clock, short gameId, BotChatTails? tails, IBotKnobs? knobs)
        : base(clock, gameId, BaccaratWire.ServiceId, BaccaratWire.TableId, BaccaratWire.SeatCount, tails, knobs)
    {
    }
}
