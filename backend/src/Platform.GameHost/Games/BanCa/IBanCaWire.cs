using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// The frames a version's bundle reads its own way (step B4.3; docs/cong/go88/HOP-DONG-BAN-CA.md §2, §6, §9): the avatar's name, the
/// lobby's jackpots, a pop's notice and the auto-fire popup's answer. Every other frame is <c>BanCaFrames</c>', the same bytes for every
/// version. One per host, its dialect's (<see cref="IBanCaDialect.Wire"/>): a portal's client carries one fish bundle.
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
}
