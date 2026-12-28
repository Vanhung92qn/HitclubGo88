using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Games.Slots.CungHyPhatTai;
using Games.Slots.LinhChau;
using Games.Slots.NgoKhong;
using Games.Slots.NguLong;
using Games.Slots.GuardianLions;
using Games.Slots.PitchRhythm;
using Games.Slots.SacXuanChoTet;
using Games.Slots.SonTinhThuyTinh;
using Games.Slots.ThoNgo;
using Games.Slots.TuLinh;
using Games.Slots.Witcher;
using Platform.GameHost.Games.Slots.AnKheTraVang;
using Platform.GameHost.Games.Slots.Cleopatra;
using Platform.GameHost.Games.Slots.CungHyPhatTai;
using Platform.GameHost.Games.Slots.LinhChau;
using Platform.GameHost.Games.Slots.NgoKhong;
using Platform.GameHost.Games.Slots.NguLong;
using Platform.GameHost.Games.Slots.GuardianLions;
using Platform.GameHost.Games.Slots.PitchRhythm;
using Platform.GameHost.Games.Slots.SacXuanChoTet;
using Platform.GameHost.Games.Slots.SonTinhThuyTinh;
using Platform.GameHost.Games.Slots.ThoNgo;
using Platform.GameHost.Games.Slots.TuLinh;
using Platform.GameHost.Games.Slots.Witcher;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// A cc30 slot's tile of the generation-B lobby: the client's id of it, the bet levels whose GRAND the client reads there, and the key
/// each is read under — the key the game itself writes, so a tile and its game show the same number.
/// </summary>
internal sealed record Cc30LobbyTile(short GameId, string TileId, Func<int, bool> Shows, Func<int, string> KeyOf);

/// <summary>
/// Every cc30 slot's tile, one entry a version, by gid (docs/cong/go88/THEM-SLOT-KTEK.md). A level no reader of the client names is left
/// out where the version's own note says so: a key nothing reads is a row nothing shows.
/// </summary>
internal static class Cc30LobbyTiles
{
    public static IReadOnlyList<Cc30LobbyTile> All { get; } =
    [
        // The Witcher keeps ONE pool, which every bet level plays for: its four bet tabs read the one key, under 1K, 5K, 10K and 100K
        // (go88.capturedLobby.json:104-108, hitclub.capturedLobby.json:104-108).
        new(WitcherGame.Gid, "kts_9985", level => level == WitcherGame.PoolLevel, _ => WitcherFrames.PoolKey),

        // Hắc Thoại Ngộ Không keeps a pool at every bet level: the lobby's four rows read 9831_7_GRAND, _8_, _a_ and _b_, and
        // jackpotConfig.json names 9, a and b. Every level is told, the client reads the ones its own config names.
        new(NgoKhongGame.Gid, "kts_9831", _ => true, level => Cc30SlotFrame.PoolKey(NgoKhongFrames.Prefix, level, JackpotTier.Grand)),

        // Linh Châu Ất Tỵ (T589/LobbyConstants.ts:62 LINHCHAUATTY) keeps a pool at every bet level, and the captured lobbies read
        // four of them: 9848_7_GRAND to 9848_a_GRAND (go88.capturedLobby.json :185, :416, :677, :878; hitclub.capturedLobby.json
        // :175, :412, :679, :896). jackpotConfig.json :65 names the last three, and the tile's own label is the LAST key of that
        // entry (LobbyViewController.ts:1170-1193 takes a[a.length - 1]). Levels 1 to 6 are played for and never shown.
        new(LinhChauGame.Gid, "kts_9848", level => level is >= 7 and <= 10, level => Cc30SlotFrame.PoolKey(LinhChauFrames.Prefix, level, JackpotTier.Grand)),

        // Ăn Khế Trả Vàng: the jackpot table has a line of it under 1K, 5K and 100K alone — levels 2, 3 and 5, AKTV_JP_4_GRAND, _20_ and
        // _400_ (configJackpotsNode/mucCuocJackpots, tabs 0, 1 and 3 of both captured lobbies). The tile itself has one label and shows
        // the LAST key its jackpotConfig entry names (LobbyViewController.ts:1170-1193 takes a[a.length - 1]), the dearest of them: the
        // lead, 27/12. Its other two levels (250 and 25,000) keep pools the lobby never shows (docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md §7).
        new(AnKheTraVangGame.Gid, "kts_9998", level => level is 2 or 3 or 5, level => AnKheTraVangFrames.PoolKeyAt(level, JackpotTier.Grand)),

        // Sơn Tinh Thuỷ Tinh names the level's COIN in the key: its three bet tabs read STTT_JACKPOT_500, _2500 and _25000
        // (go88.capturedLobby.json:114-118, hitclub.capturedLobby.json the same; T588/JackpotConfigManager.ts:106-109). All six are told.
        new(SonTinhThuyTinhGame.Gid, "kts_9999", _ => true, SonTinhThuyTinhFrames.KeyOf),

        // Ngũ Long's pools are its EXTRA bet's, one GRAND a level (NguLongGame.PoolBet), and the client names levels 3, 4 and 5 alone: the
        // tile's label the last of jackpotConfig.json's kts_9987 (T588/JackpotConfigManager.ts:97, LobbyViewController.ts:1135-1137), the
        // jackpot table's two lines FDRAGON_JP_4_GRAND and _5_GRAND (JackpotContent.ts:66-71). Levels 1 and 2 are played for, never shown.
        new(NguLongGame.Gid, "kts_9987", level => level is >= 3 and <= 5, level => Cc30SlotFrame.PoolKey(NguLongFrames.Prefix, level, JackpotTier.Grand)),

        // Kho Báu Tứ Linh keeps a pool at every BET level (T322/Jackpot.js, which T557/Jackpot9991.js does not override). The jackpot
        // table has four kts_9991 lines, TL_JP_1_GRAND, _2_, _3_ and _5_ (configJackpotsNode/mucCuocJackpots of both captures), and
        // jackpotConfig.json:58 names _2_, _5_ and _6_, the last of which is the tile's own label
        // (LobbyViewController.ts:1170-1193 takes a[a.length - 1]). The union is 1, 2, 3, 5 and 6; levels 4, 7 and 8 keep pools the
        // lobby never shows (docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md §7 — the ticket's "1, 2, 5, 6" left level 3 out).
        new(TuLinhGame.Gid, "kts_9991", level => level is 1 or 2 or 3 or 5 or 6, level => Cc30SlotFrame.PoolKey(TuLinhFrames.Prefix, level, JackpotTier.Grand)),
        // Cung Hỷ Phát Tài keeps a pool at every bet level: its four bet tabs read FTGONG_JP_3_GRAND to _6_GRAND
        // (go88.capturedLobby.json :166, :397, :658, :859; hitclub.capturedLobby.json :156, :393, :660, :877) and the jackpot table
        // reads the last three of them (jackpotConfig.json, kts_9968). Levels 1 and 2 are played for, never shown.
        new(CungHyPhatTaiGame.Gid, "kts_9968", level => level is >= 3 and <= 6, level => CungHyPhatTaiFrames.PoolKeyAt(level, JackpotTier.Grand)),

        // Nhịp Điệu Sân Cỏ (T589/LobbyConstants.ts:63 SOCCER_BEAST): its four bet tabs read levels 6 to 9 (go88.capturedLobby.json :268,
        // :508, :760, :952; hitclub.capturedLobby.json :274, :520, :778, :986). Its tile has THREE labels (jackPotType "Mini"), and the
        // client's own table names the tenth level alone (T588/JackpotConfigManager.ts:154-157), which left two of them at 0 (the owner,
        // 2026-12-29): jackpotConfig.json names three, 9710_4_GRAND, _7_ and _a_ — 5, 50 and 500 million at their seeds.
        new(PitchRhythmGame.Gid, "kts_9710", level => level is 4 or (>= 6 and <= 10), level => Cc30SlotFrame.PoolKey(PitchRhythmFrames.Prefix, level, JackpotTier.Grand)),

        // Thỏ Ngố: its three bet tabs read levels 1, 3 and 5 (go88.capturedLobby.json :138, :378, :639; hitclub.capturedLobby.json
        // :2648, :2895, :3124) and the tile's own label the tenth, 9697_a_GRAND — the LAST key of its jackpotConfig.json row
        // (LobbyViewController.ts:1170-1193 takes a[a.length - 1]), the dearest of them, as Nhịp Điệu Sân Cỏ's does. Its other six
        // levels keep pools the lobby never shows.
        new(ThoNgoGame.Gid, "kts_9697", level => level is 1 or 3 or 5 or 10, level => Cc30SlotFrame.PoolKey(ThoNgoFrames.Prefix, level, JackpotTier.Grand)),
        // Bí Mật Cleopatra keeps a pool at each of its five bet levels, and its two readers name different ones: the jackpot table's
        // four lines read AICAP_JP_2_GRAND, _3_, _4_ and _5_ (go88.capturedLobby.json :203, :434, :695, :896; hitclub :193, :430,
        // :697, :914) while jackpotConfig.json names 1, 3 and 5 (:62), the tile's own label being the LAST of them,
        // AICAP_JP_5_GRAND (LobbyViewController.ts:1170-1193 takes a[a.length - 1]). Every level is told; each reader takes its own.
        new(CleopatraGame.Gid, "kts_9988", _ => true, level => Cc30SlotFrame.PoolKey(CleopatraFrames.Prefix, level, JackpotTier.Grand)),
        // Sắc Xuân Chợ Tết keeps a pool at every one of its seven bet levels, and between them the client's two readers name all seven:
        // the four bet tabs read 9906_1_GRAND, _2_, _3_ and _5_ (go88.capturedLobby.json :403, :664, :865 and hitclub.capturedLobby.json
        // :162, :399 — the tabs skip level 4), and the jackpot table reads the other three, _4_, _6_ and _7_ (jackpotConfig.json :63).
        new(SacXuanChoTetGame.Gid, "kts_9906", level => level is >= 1 and <= 7, level => Cc30SlotFrame.PoolKey(SacXuanChoTetFrames.Prefix, level, JackpotTier.Grand)),
        // Sư Tử Hộ Vệ: its four bet tabs read the four DEAREST levels, 9775_a_GRAND, _b_, _c_ and _d_ (go88.capturedLobby.json :285,
        // :517, :769, :961; hitclub.capturedLobby.json :291, :529, :787, :995). The client's own JackpotConfigManager names no key for
        // kts_9775 at all, so jackpotConfig.json carries those same four and the tile's label shows the last, the dearest
        // (LobbyViewController.ts:1170-1193 takes a[a.length - 1]). The nine cheaper levels keep pools the lobby never shows.
        new(GuardianLionsGame.Gid, "kts_9775", level => level is >= 10 and <= 13, level => Cc30SlotFrame.PoolKey(GuardianLionsFrames.Prefix, level, JackpotTier.Grand)),
    ];

    /// <summary>
    /// What the tiles are told of <paramref name="pools"/> (<see cref="Cc30SlotPoolReader.ReadIconPoolsAsync"/>: every OPEN game's GRAND, by
    /// bet level). A closed game has none, and so no made-up 0: its tile keeps the client's own label (the lead's Q1, 15/12).
    /// </summary>
    public static IEnumerable<LobbyKeyedJackpot> Rows(IReadOnlyList<Cc30SlotIconPool> pools) =>
        from tile in All
        from pool in pools
        where pool.GameId == tile.GameId && tile.Shows(pool.BetLevel)
        select new LobbyKeyedJackpot(tile.TileId, tile.KeyOf(pool.BetLevel), pool.Amount);
}
