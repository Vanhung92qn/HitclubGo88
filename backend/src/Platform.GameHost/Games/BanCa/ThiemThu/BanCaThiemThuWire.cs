using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa.ThiemThu;

/// <summary>
/// Thiềm Thừ's frames (400, Sunwin's bundle 1993; docs/HOP-DONG-BAN-CA.md): the bytes its lobby and desks were sent before the versions
/// had a wire of their own (step B4.3), unchanged.
/// </summary>
internal sealed class BanCaThiemThuWire : IBanCaWire
{
    /// <summary>
    /// "avatar_NN" of the player's id, as before: the default its id gives, whatever it chose (<c>Cc30Rest.AvatarOf</c>, the frame of that
    /// name, CC/r001/utils2.ts:245-275).
    /// </summary>
    public string AvatarOf(long playerId, short? avatarId) => Cc30Rest.AvatarOf(playerId);

    /// <summary>1007 an array (docs §3.3): room 1's 0, then rooms 3 and 4 — room 4's 2033 reads its own entry unguarded.</summary>
    public JsonObject LobbyJackpots(IReadOnlyDictionary<RoomKind, long> amounts) =>
        BanCaFrames.LobbyJackpots([(1, 0), (3, amounts.GetValueOrDefault(RoomKind.Dragon)), (4, amounts.GetValueOrDefault(RoomKind.Frog))]);

    /// <summary><c>typ</c> 1 with the boss's kind: the dragon's banner for room 3, the frog's for room 4 (docs §12.3).</summary>
    public JsonObject? JackpotNotice(int requestId, BanCaPopNotice pop) =>
        BanCaFrames.JackpotNotice(requestId, pop.DisplayName, pop.Room == (short)RoomKind.Dragon ? FishKinds.Dragon : FishKinds.GoldenFrog, pop.Amount);

    /// <summary>The bundle never opens the popup: nothing (docs §15).</summary>
    public JsonObject? AutoBot() => null;

    /// <summary>2002 as it always was: no <c>lpf</c> without a parade (docs §5.3).</summary>
    public JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats) => BanCaFrames.Board(serverTime, room, seats);

    /// <summary>From its side (<c>isL</c>: it swims in from the right when true, gfDragon.ts:58-60; docs §10.1).</summary>
    public BanCaFishShown Dragon(BanCaFishShown dragon, DragonVisit visit) => dragon with { FromLeft = visit.FromLeft };
}
