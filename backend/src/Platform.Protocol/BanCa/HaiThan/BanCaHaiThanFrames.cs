using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.BanCa.HaiThan;

/// <summary>
/// The frames Hải Thần's bundle (2400, ktek_fish_1999) reads otherwise than Thiềm Thừ's (docs/cong/go88/HOP-DONG-BAN-CA.md §2, §6, §9):
/// every other frame is <see cref="BanCaFrames"/>', the same bytes for both. F9 = subgames/ktek_fish_1999/scripts of the gen-B client.
/// </summary>
public static class BanCaHaiThanFrames
{
    /// <summary>The avatars the bundle's atlas holds: Avatar0..Avatar59 (subgames/ktek_fish_1999/_atlas/avarta.plist).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>The dragon's banner in a jackpot's notice: the kind the bundle's notice table names "32" (§6).</summary>
    public const int DragonBanner = 32;

    /// <summary>
    /// <c>av</c> of 1001 (§2.1): the name of a frame of the bundle's avatar atlas, read with <c>getSpriteFrame(av)</c> — "Avatar0" when
    /// there is none of that name (F9/T225/gfLobbyLayer.js:177-190). Avatar id n (1..<see cref="AtlasAvatars"/>) is the atlas's
    /// "Avatar{n−1}"; any other id is "Avatar0".
    /// </summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 1007 (§2.2): ONE object <c>{am}</c>, the dragon's jackpot. The handler forces kind 32 and reads <c>amount</c>
    /// (F9/T337/MainController1999.js:34-38); Thiềm Thừ's array leaves the label as it was, for good.
    /// </summary>
    public static JsonObject LobbyJackpot(long dragon) =>
        BanCaFrames.Frame(BanCaWire.LobbyJackpot, new JsonObject { ["am"] = BanCaFrames.Int(dragon) });

    /// <summary>
    /// 1008 (a lobby) or 2036 (a desk) <c>{typ: 1, data: [name, amount, banner]}</c> (§6): the positions are the bundle's
    /// (F9/T336/Config1999.js:85-88); the name a string — formatUserName throws on anything else (F9/T335/NotifyJackpot1999.js:57); the
    /// banner compared loosely with the bundle's — another one and the notice is dropped silently (F9/T225/gfNotifyJackpot.js:87-93, 122-129).
    /// </summary>
    public static JsonObject JackpotNotice(int requestId, string name, long amount, int banner) =>
        BanCaFrames.Frame(requestId, new JsonObject
        {
            ["typ"] = BanCaFrames.Int(BanCaWire.JackpotNotice),
            ["data"] = new JsonArray(JsonValue.Create(name), BanCaFrames.Int(amount), BanCaFrames.Int(banner)),
        });

    /// <summary>The golden god's banner in a jackpot's notice, and its kind (<c>FISH_KIND.GOLDEN_GOD</c>, F9/T336/Config1999.js:81; §6).</summary>
    public const int GoldenGodBanner = 79;

    /// <summary>The silver god's banner in a jackpot's notice, and its kind (<c>FISH_KIND.SILVER_GOD</c>, F9/T336/Config1999.js:80; §6).</summary>
    public const int SilverGodBanner = 39;

    /// <summary>
    /// 1012 (a lobby) or 2034 (a desk of room 4) <c>{kind, am}</c> (§2.2): ONE object, a god's jackpot — <c>kind</c> 79 or 39 its
    /// <c>KindID</c>, <c>am</c> its <c>amount</c>; an amount of 0 leaves the label as it was (F9/T336/DataStore1999.js:42-46).
    /// </summary>
    public static JsonObject GodJackpot(int requestId, int kind, long amount) =>
        BanCaFrames.Frame(requestId, new JsonObject { ["kind"] = BanCaFrames.Int(kind), ["am"] = BanCaFrames.Int(amount) });

    /// <summary>
    /// <c>jpifn</c> written into a 1001, 1005 or 2001 (§2.1): <c>{"79": X, "39": Y}</c>, where each god's jackpot is full — BOTH keys: the
    /// client reads both unguarded once the key is there (F9/T336/DataStore1999.js:73-82; the key F9/T337/NetworkParser1999.js:14-16).
    /// </summary>
    public static JsonObject WithGodCeilings(JsonObject frame, long golden, long silver)
    {
        ArgumentNullException.ThrowIfNull(frame);
        frame["content"]!["jpifn"] = new JsonObject
        {
            [GoldenGodBanner.ToString(CultureInfo.InvariantCulture)] = BanCaFrames.Int(golden),
            [SilverGodBanner.ToString(CultureInfo.InvariantCulture)] = BanCaFrames.Int(silver),
        };
        return frame;
    }

    /// <summary>
    /// 2042 for the golden god (§5): a BARE array of <c>{iid, staId, grw}</c> — each item it dropped (ItemID 1..7: another one has no
    /// picture and throws, F9/T343/GoldenGodConfig1999.js:54-73; F9/T343/GodEffectLayer1999.js:91-92), the seat it flies to (a seat with a
    /// player: F9/T343/GodItemDrop1999.js:28-29), what it paid. The client sets the god's drop position on the array itself
    /// (F9/T343/GodManager1999.js:73-78): never for the silver god, which has none.
    /// </summary>
    public static JsonObject GodItems(IReadOnlyList<(int ItemId, short Seat, long Won)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = new JsonArray();
        foreach (var (itemId, seat, won) in items)
        {
            list.Add(new JsonObject { ["iid"] = BanCaFrames.Int(itemId), ["staId"] = BanCaFrames.Int(seat), ["grw"] = BanCaFrames.Int(won) });
        }

        return new JsonObject { ["requestId"] = BanCaFrames.Int(BanCaWire.GameBossAward), ["content"] = list };
    }

    /// <summary>
    /// 2043 for a god popped (§5): <c>{w: true, r: [{staId, wam}]}</c> — the winner, a seat with a player (F9/T343/GoldenGod1999.js:192-195,
    /// 247-248; F9/T343/SilverGod1999.js:56-59, 77-80), and the jackpot. Never <c>w: false</c>: a god swims out by itself, and a <c>w: false</c>
    /// while the winner's popup is open breaks it (F9/T343/GodEffectLayer1999.js:57-69).
    /// </summary>
    public static JsonObject GodPopped(short winner, long amount) =>
        BanCaFrames.Frame(BanCaWire.GameBossEnd, new JsonObject
        {
            ["w"] = true,
            ["r"] = new JsonArray(new JsonObject { ["staId"] = BanCaFrames.Int(winner), ["wam"] = BanCaFrames.Int(amount) }),
        });

    /// <summary>2057 <c>{}</c> (§5): the golden god vanishes, its jackpot popped at another desk — its content not read.</summary>
    public static JsonObject GoldenGodGone() => BanCaFrames.Frame(BanCaWire.GameGoldenGodGone, new JsonObject());

    /// <summary>The gem's item (<c>iid</c> 6): struck, Trấn Hải Thần dies — never a big win of its own (F9/T224/gfMiniBoss33.js:445).</summary>
    public const int GemItem = 6;

    /// <summary>
    /// 2002 (§4.4): Thiềm Thừ's, with <c>lpf</c> ALWAYS — an empty array when no parade is under way: a seat sitting down looks for the
    /// boss in it (<c>listFishGroup.find</c>, F9/T238/gfSoundController.js:56-68).
    /// </summary>
    public static JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats)
    {
        var board = BanCaFrames.Board(serverTime, room, seats);
        var data = board["content"]!["rd"]!.AsObject();
        if (!data.ContainsKey("lpf"))
        {
            data["lpf"] = new JsonArray();
        }

        return board;
    }

    /// <summary>
    /// 2007 down for a hit on Trấn Hải Thần that won an item without killing it (§4.5): a fin (<c>iid</c> 1) or a piece of its armour
    /// (2..5) — <c>{fid, staId, grw, bmul, wl, mnbi: {iid}}</c>, <c>grw</c> what the item paid; the boss drops it (F9/T224/gfMiniBoss33.js:298-351,
    /// 438-459). Never <c>lItm</c>: the client would read it as the catcher's items (G/T224/gfFishManager.js:166-175).
    /// </summary>
    public static JsonObject MiniBossItem(short seat, long bossFishId, long won, long bet, long wallet, int item)
    {
        var frame = BanCaFrames.Caught(seat, bossFishId, won, bet, wallet);
        frame["content"]!["mnbi"] = new JsonObject { ["iid"] = BanCaFrames.Int(item) };
        return frame;
    }

    /// <summary>
    /// 2007 down for Trấn Hải Thần caught by its gem (§4.5): <c>grw</c> the WHOLE pay — the boss and every guard that died with it, the
    /// catcher's gold grows by it alone (G/T224/gfFishManager.js:161-165) —, <c>mnbi {iid: 6, die: true, bf: [{fid, grw}]}</c> those guards:
    /// each "suicides" on every screen without touching the wallet (F9/T224/gfMiniBoss33.js:454-473). The guards have no 2007 of their own.
    /// </summary>
    public static JsonObject MiniBossCaught(short seat, long bossFishId, long won, long bet, long wallet, IReadOnlyList<(long FishId, long Won)> guards)
    {
        var frame = BanCaFrames.Caught(seat, bossFishId, won, bet, wallet);
        frame["content"]!["mnbi"] = new JsonObject { ["iid"] = BanCaFrames.Int(GemItem), ["die"] = true, ["bf"] = BanCaFrames.Killed(guards) };
        return frame;
    }

    /// <summary>
    /// 2048 down: <c>{}</c>, the auto-fire popup's answer — its fish list and its time take their defaults; without it the popup's waiting
    /// screen never ends (§9; F9/T334/PopupAutoBotSetting1999.js:244-270, 396-414).
    /// </summary>
    public static JsonObject AutoBot() => BanCaFrames.Frame(BanCaWire.GameAutoBot, new JsonObject());
}
