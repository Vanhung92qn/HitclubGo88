using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;
using Platform.Protocol.BanCa.HaiThan;

namespace Platform.GameHost.Games.BanCa.HaiThan;

/// <summary>Hải Thần's frames (2400, the gen-B bundle ktek_fish_1999; docs/cong/go88/HOP-DONG-BAN-CA.md §2, §6, §9).</summary>
internal sealed class BanCaHaiThanWire : IBanCaWire
{
    /// <summary>
    /// "Avatar{n−1}" of the player's avatar id n (<see cref="AvatarUrls.IdFor"/>: the one it chose, 1..20, else the default its id gives —
    /// the index of every other game's "avatar_NN"); an id the atlas does not hold, "Avatar0" (§2.1).
    /// </summary>
    public string AvatarOf(long playerId, short? avatarId) => BanCaHaiThanFrames.Avatar(AvatarUrls.IdFor(playerId, avatarId));

    /// <summary>1007 <c>{am}</c>: the dragon's jackpot — the version's one jackpot (room 3; its room 4 is closed, §8.1).</summary>
    public JsonObject LobbyJackpots(IReadOnlyDictionary<RoomKind, long> amounts) =>
        BanCaHaiThanFrames.LobbyJackpot(amounts.GetValueOrDefault(RoomKind.Dragon));

    /// <summary>The dragon's banner for a pop of room 3; none for another room — the bundle would drop its notice anyway (§6).</summary>
    public JsonObject? JackpotNotice(int requestId, BanCaPopNotice pop) =>
        pop.Room == (short)RoomKind.Dragon
            ? BanCaHaiThanFrames.JackpotNotice(requestId, pop.DisplayName, pop.Amount, BanCaHaiThanFrames.DragonBanner)
            : null;

    /// <summary><c>{}</c>: the popup's waiting screen ends (§9).</summary>
    public JsonObject? AutoBot() => BanCaHaiThanFrames.AutoBot();

    /// <summary>2002 with <c>lpf</c> always, empty without a parade (§4.4).</summary>
    public JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats) => BanCaHaiThanFrames.Board(serverTime, room, seats);

    /// <summary>Along its path (<c>ip</c> 1..3, never <c>isL</c>: F9/T342/gfDragon.js:14-17, 87; §5).</summary>
    public BanCaFishShown Dragon(BanCaFishShown dragon, DragonVisit visit) => dragon with { PathId = visit.Path };
}
