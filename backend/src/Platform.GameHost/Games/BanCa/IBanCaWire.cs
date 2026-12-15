using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// The frames a version's bundle reads its own way (steps B4.3, B4.4, B4.5; docs/cong/go88/HOP-DONG-BAN-CA.md §2, §4.4, §5, §6, §7, §9): the
/// avatar's name, the lobby's jackpots, a pop's notice, the auto-fire popup's answer, the room of 2002, the dragon's way in and the jackpot
/// history's path and request. Every other frame is
/// <c>BanCaFrames</c>', the same bytes for every version — fields only one version's world makes (a lucky fish's times, a boss's items)
/// are written where that data is. One per host, its dialect's (<see cref="IBanCaDialect.Wire"/>): a portal's client carries one fish bundle.
/// </summary>
internal interface IBanCaWire
{
    /// <summary>
    /// A player's avatar (1001 <c>av</c>) as the bundle names it, from <paramref name="avatarId"/> — the one it chose
    /// (<c>Session.AvatarId</c>), or null.
    /// </summary>
    string AvatarOf(long playerId, short? avatarId);

    /// <summary>1007: the jackpots' labels in the lobby, from a version's amounts by room.</summary>
    JsonObject LobbyJackpots(IReadOnlyDictionary<RoomKind, long> amounts);

    /// <summary>A pop's notice — 1008 to a lobby, 2036 to a desk (<paramref name="requestId"/>) — or null: the bundle has no banner for it.</summary>
    JsonObject? JackpotNotice(int requestId, BanCaPopNotice pop);

    /// <summary>The answer to 2048, the auto-fire popup opened, to its sender alone; or null: none.</summary>
    JsonObject? AutoBot();

    /// <summary>2002: the clock, the room and its seats.</summary>
    JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats);

    /// <summary>The dragon of <paramref name="visit"/> as the bundle reads its way in: from its side, or along its path.</summary>
    BanCaFishShown Dragon(BanCaFishShown dragon, DragonVisit visit);

    /// <summary>The jackpot history's path on this host (<see cref="BanCaRest"/>): where the bundle asks it.</summary>
    string JackpotHistoryPath { get; }

    /// <summary>
    /// The room and the bullet levels a jackpot history request asks, read as the bundle writes them, with the type its rows carry; or
    /// null: a room without a jackpot, or none the bundle asked — an empty page.
    /// </summary>
    BanCaJackpotAsk? JackpotAsk(IQueryCollection query);
}
