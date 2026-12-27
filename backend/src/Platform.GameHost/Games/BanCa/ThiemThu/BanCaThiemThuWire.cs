using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Core.Identity;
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
    /// "avatar_NN" of the player's id, as before: the default its id gives, whatever it chose (the frame of that name,
    /// CC/r001/utils2.ts:245-275) — Sunwin's own spelling (<see cref="AvatarUrls"/>), not the generation-B atlas's.
    /// </summary>
    public string AvatarOf(long playerId, short? avatarId) => Path.GetFileNameWithoutExtension(AvatarUrls.UrlFor(playerId));

    /// <summary>1007 an array (docs §3.3): room 1's 0, then rooms 3 and 4 — room 4's 2033 reads its own entry unguarded.</summary>
    public JsonObject LobbyJackpots(IReadOnlyDictionary<RoomKind, long> amounts) =>
        BanCaFrames.LobbyJackpots([(1, 0), (3, amounts.GetValueOrDefault(RoomKind.Dragon)), (4, amounts.GetValueOrDefault(RoomKind.Frog))]);

    /// <summary><c>typ</c> 1 with the boss's kind: the dragon's banner for room 3, the frog's for room 4 (docs §12.3).</summary>
    public JsonObject? JackpotNotice(int requestId, BanCaPopNotice pop) =>
        BanCaFrames.JackpotNotice(requestId, pop.DisplayName, pop.Room == (short)RoomKind.Dragon ? FishKinds.Dragon : FishKinds.GoldenFrog, pop.Amount);

    /// <summary>The bundle never opens the popup: nothing (docs §15).</summary>
    public JsonObject? AutoBot() => null;

    /// <summary>None: Thiềm Thừ has no gods.</summary>
    public IReadOnlyList<JsonObject> GodJackpots(int requestId, IReadOnlyDictionary<BanCaPot, long> gods) => [];

    /// <summary>The frame as it is: Thiềm Thừ has no gods.</summary>
    public JsonObject WithGodCeilings(JsonObject frame, IReadOnlyList<BanCaPotRow> pots) => frame;

    /// <summary>None: Thiềm Thừ has no gods.</summary>
    public JsonObject? GodItems(GodVisit visit, IReadOnlyList<(int ItemId, short Seat, long Won)> items) => null;

    /// <summary>None: Thiềm Thừ has no gods.</summary>
    public JsonObject? GodPopped(short winner, long amount) => null;

    /// <summary>None: Thiềm Thừ has no gods.</summary>
    public JsonObject? GodGone() => null;

    /// <summary>2002 as it always was: no <c>lpf</c> without a parade (docs §5.3).</summary>
    public JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats) => BanCaFrames.Board(serverTime, room, seats);

    /// <summary>From its side (<c>isL</c>: it swims in from the right when true, gfDragon.ts:58-60; docs §10.1).</summary>
    public BanCaFishShown Dragon(BanCaFishShown dragon, DragonVisit visit) => dragon with { FromLeft = visit.FromLeft };

    /// <summary><c>/cc30/jackpothistory/fish/v2</c> (docs §13; F/r010/PopupJackpotHistory1993.ts:71-111).</summary>
    public string JackpotHistoryPath => Cc30Rest.Prefix + "jackpothistory/fish/v2";

    /// <summary>The room <c>roomType</c> names, 3 or 4, of the levels <c>betIDs</c> names; its rows carry no type (docs §13).</summary>
    public BanCaJackpotAsk? JackpotAsk(IQueryCollection query) =>
        int.TryParse(query["roomType"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var room) && room is ((int)RoomKind.Dragon or (int)RoomKind.Frog)
            ? new BanCaJackpotAsk((RoomKind)room, BanCaRest.Levels(query["betIDs"].ToString()), Type: null)
            : null;
}
