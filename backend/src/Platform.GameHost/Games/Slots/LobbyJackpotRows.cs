using Platform.GameHost.Games.Live.GenerationB;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.Slots;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.Slots;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using Games.Slots.PitchRhythm;
using Games.Slots.SonTinhThuyTinh;
using Games.Slots.Witcher;
using Games.TaiXiu.Classic;
using Platform.GameHost.Games.Slots.AnKheTraVang;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.PitchRhythm;
using Platform.GameHost.Games.Slots.SonTinhThuyTinh;
using Platform.Protocol.TaiXiu.Md5;
using Platform.Infrastructure.Games.Aviator;
using Platform.Protocol.Aviator.Classic;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;
using Platform.Protocol.BatMon;
using Platform.Protocol.BauCua.FourReels;
using Platform.Protocol.HacHong;
using Platform.Protocol.TamHoa;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// The rows of the lobby's 10000 beside the mini slots', as the host's wire tells them: read with the slots' pools, at a subscription and
/// on the pump's every tick (<see cref="SlotBoard"/>), so a row that moves is pushed as a slot's is. Chosen once with the wire's other
/// services; the business never asks which wire it is.
/// </summary>
internal interface ILobbyJackpotRows
{
    Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The jackpots the lobby reads by tile and key (<see cref="LobbyKeyedJackpot"/>), told in a 10000 of their own
    /// (<see cref="SlotFrames.LobbyKeyedJackpots"/>): read with the rows, in the same reading.
    /// </summary>
    Task<IReadOnlyList<LobbyKeyedJackpot>> ReadKeyedAsync(CancellationToken cancellationToken);
}

/// <summary>None: Sunwin's lobby is told the mini slots' alone, its other icons asking REST (docs/HOP-DONG-MINI-SLOT.md).</summary>
internal sealed class NoLobbyJackpotRows : ILobbyJackpotRows
{
    public static NoLobbyJackpotRows Instance { get; } = new();

    private NoLobbyJackpotRows()
    {
    }

    public Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LobbyJackpotShown>>([]);

    public Task<IReadOnlyList<LobbyKeyedJackpot>> ReadKeyedAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LobbyKeyedJackpot>>([]);
}

/// <summary>
/// The generation-B lobby's (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4 step 6): its 10000 is the only way its icons and its jackpot table
/// hear of a game's jackpot.
/// <list type="bullet">
/// <item>Trên Dưới (206): the three stakes Sunwin's icon shows, 1,000, 10,000 and 100,000 — the client lists the last three by stake and
/// would show 50K, 100K and 500K of five (docs/cong/go88/HOP-DONG-TREN-DUOI.md §6.2) —, while its game is open
/// (<see cref="TrenDuoiHistoryStore.ReadIconPoolsAsync"/>).</item>
/// <item>Tài Xỉu (100), only while its jackpot runs (<paramref name="taiXiuJackpot"/>: <c>JackpotSwitch</c> as the host read it at its
/// start) and its game is open: one row, <c>b</c> 0 — no reader of it filters by stake (configJackpotsNode's <c>mucCuoc</c> is empty,
/// JackpotContent.ts:41-44; its <c>jackpotKeys</c> is empty, LobbyViewController.ts:1098-1108) and the client keeps one row a
/// (<c>b</c>, <c>aid</c>), MiniGameData.ts:102-133 —; <c>J</c> the pool as the game has told it, never the seed a pop not yet settled
/// left (the lobby list's rule, C4b); <c>lRs</c> the totals of the last <see cref="ResultsShown"/> SETTLED rounds
/// (<see cref="TaiXiuClassicJackpotHistoryStore.ReadLobbyRowAsync"/>). Its jackpot off, no row: a row without <c>J</c> would show
/// <c>undefined</c> — and the Hitclub icon's road (<c>lRs</c>) waits for it (docs/cong/go88/HOP-DONG-TAI-XIU.md §1).</item>
/// <item>Tài Xỉu MD5 (2100, the client's gid 101 — the row is written under it), on a portal that serves it (<paramref name="taiXiuMd5"/>)
/// and while its game is open: <c>{gid:101, b:0, aid:1, J:0, lRs}</c> for the tile's road (configLobby.json <c>soiCauData</c>
/// <c>jackpotGameID</c> 101: Hitclub's, and Go88's since its lobby is the real site's, 17/12). <c>lRs</c> the totals of the last <see cref="ResultsShown"/>
/// SETTLED rounds, fewer while it has fewer — the tile's first marks stay blank then, as Tài Xỉu 100's (the lead's Q3 of M3e, 2026-12-15).
/// <c>J</c> is <see cref="Md5Jackpot"/>: MD5 has no jackpot.</item>
/// <item>Xóc Đĩa SevenGates (2009, the client's gid 9 — the row is written under it), when <paramref name="xocDia"/> is given and while its
/// game is open: <c>{gid:9, b:0, aid:1, J, lRs}</c> for both tiles (configLobby.json <c>soiCauData</c> <c>jackpotGameID</c> 9;
/// LobbySoiCauManager.ts:119-135 reads each mark's parity, Chẵn or Lẻ). Both are the Phoenix room's (<see cref="XocDiaRoadTable"/>), the one
/// with a jackpot: <c>lRs</c> the white counts (<c>rt</c>, 0 to 4) of its last <see cref="ResultsShown"/> SETTLED rounds, <c>J</c> "Hũ Phụng"
/// as the room has told it (<see cref="XocDiaLobbyResults.ReadJackpotAsync"/>) while it runs (<paramref name="xocDiaJackpot"/>), else 0 — for
/// the tile's label (<c>jackPotType "SingleLarge"</c>, <c>indexKey "0"</c>) and the jackpot table's lines of gid 9.</item>
/// <item>Aviator Classic (2506, the client's gid 221 — the row is written under it), only while its jackpot runs (<paramref name="aviatorClassic"/>:
/// its history store when <c>AviatorClassicJackpot.On</c>, else null) and its game is open, its switch read in the same statement: one row,
/// <c>b</c> 0, <c>J</c> the pool as the game has told it (<see cref="AviatorHistoryStore.ReadLobbyPoolAsync"/>), no <c>lRs</c> — for its
/// tile's label (<c>jackPotType "SingleLarge"</c>, <c>indexKey "0"</c>) and the jackpot table's Aviator lines, whose <c>mucCuoc</c> is empty
/// (docs/cong/go88/HOP-DONG-AVIATOR.md §8).</item>
/// <item>Bát Môn (601, the client's gid 99 — the row is written under it), on a portal that serves it and only while its jackpot runs
/// (<paramref name="batMon"/>: its round store, else null) and its game is open: one row, <c>b</c> 0, <c>J</c> what a 6005 or a 6006 has
/// told (<see cref="IBatMonRoundStore.ReadLobbyPoolAsync"/>: the amount popped until its round is paid — never the seed between the close
/// and the 6006), no <c>lRs</c> — for Hitclub's jackpot table line of gid 99, whose <c>mucCuoc</c> is empty; Go88's has none
/// (docs/cong/go88/HOP-DONG-BAT-MON.md §11).</item>
/// <item>Cò Quay Nga (611, the client's gid 98 — the row is written under it), on a portal that serves it and only while its jackpot runs
/// (<paramref name="russianRoulette"/>: its round store, else null) and its game is open: one row, <c>b</c> 0, <c>J</c> what an 8000 or an
/// 8006 has told (<see cref="IRussianRouletteRoundStore.ReadLobbyPoolAsync"/>: the amount popped until its round is paid — never the seed
/// between the close and the 8006), no <c>lRs</c> — for both clients' jackpot table line of gid 98, whose <c>mucCuoc</c> is empty
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §11).</item>
/// <item>Bầu Cua FourReels (2012, the client's gid 14 — the row is written under it), only while its jackpot runs (<paramref name="bauCua"/>:
/// its history store, else null) and its game is open: one row, <c>b</c> 0, <c>J</c> the pool as its table has told it
/// (<see cref="BauCuaHistoryStore.ReadLobbyPoolAsync"/>), no <c>lRs</c> — for both clients' tile (<c>indexKey "0"</c>) and their jackpot
/// table's line of gid 14, which hides itself under 50,000,000 (docs/cong/go88/HOP-DONG-BAU-CUA.md §9.1).</item>
/// <item>Hắc Hồng (610, the client's gid 88 — the row is written under it), on a portal that serves it and only while its jackpot runs
/// (<paramref name="hacHong"/>: its round store, else null) and its game is open: one row, <c>b</c> 0, <c>J</c> what a 5000 or a 5006 has
/// told (<see cref="IHacHongRoundStore.ReadLobbyPoolAsync"/>: the amount popped until its round is paid — never the seed between the close
/// and the 5006), no <c>lRs</c> — for the tile's label (<c>jackPotType "SingleMini"</c>, whose <c>jackPotDefault</c> is "0,000,000" on both
/// clients) and Hitclub's jackpot table lines of gid 88, whose <c>mucCuoc</c> is empty; Go88's table has none
/// (docs/cong/go88/HOP-DONG-HAC-HONG.md §11).</item>
/// <item>Tam Hoa (602, the client's gid 89 — the row is written under it), as Bát Môn's (<paramref name="tamHoa"/>: its round store, else
/// null; <see cref="ITamHoaRoundStore.ReadLobbyPoolAsync"/>): for the tile's label (<c>jackPotType "SingleMini"</c>) and both clients' jackpot
/// table lines of gid 89, whose <c>mucCuoc</c> is empty (docs/cong/go88/HOP-DONG-TAM-HOA.md §11).</item>
/// <item>Tài Xỉu Live (2305, the clients' gid 10110) and Xóc Đĩa Live (2306, 10109), while the game is open and its table told
/// (<paramref name="live"/>: their narrators' — no read of the database here): one row, <c>b</c> 0, <c>J</c> the pool as the game's pages were
/// last told it, 0 while its jackpot is off, for the jackpot table's lines of those gids, whose <c>mucCuoc</c> is empty; <c>lRs</c> the last
/// <see cref="ResultsShown"/> results, for the Hitclub tiles' road (docs/cong/go88/HOP-DONG-LIVE.md §4).</item>
/// </list>
/// Keyed (<see cref="ReadKeyedAsync"/>): the C5 Baccarat BigWin tile's clock (324; docs/cong/THIET-KE-C5-DOI-B.md §2.12), the jackpot its
/// table shows, as Sunwin's Live icons read theirs (<see cref="LiveJackpotIcons"/>): the newest Dealer round's amount while its switch is
/// open; The Witcher's tile (620, <paramref name="cc30Slots"/>), whose four bet tabs read ONE key — none else — never a 0 made up: the
/// tile keeps the client's own label then (the lead's Q1, 15/12); Sơn Tinh Thuỷ Tinh's (625), whose three bet tabs read a key each, one a
/// bet level; and Nhịp Điệu Sân Cỏ's (631), whose four bet tabs read a key EACH and whose jackpot table reads a fifth
/// (<see cref="PitchRhythmJackpotLevels"/>, the lead, 27/12).
/// </summary>
internal sealed class SimmsJsonLobbyJackpotRows(
    TrenDuoiHistoryStore trenDuoi,
    TaiXiuClassicJackpotHistoryStore taiXiu,
    bool taiXiuJackpot,
    TaiXiuLobbyResults? taiXiuMd5,
    LiveJackpotIcons liveJackpots,
    AviatorHistoryStore? aviatorClassic = null,
    IBatMonRoundStore? batMon = null,
    IRussianRouletteRoundStore? russianRoulette = null,
    XocDiaLobbyResults? xocDia = null,
    BauCuaHistoryStore? bauCua = null,
    IHacHongRoundStore? hacHong = null,
    ITamHoaRoundStore? tamHoa = null,
    bool xocDiaJackpot = false,
    IReadOnlyList<ILiveGenerationBLobbyRow>? live = null,
    Cc30SlotPoolReader? cc30Slots = null) : ILobbyJackpotRows
{
    /// <summary>The key the Baccarat BigWin tile reads its jackpot by (JackpotConfigManager.ts:158-161, Go88 and Hitclub alike).</summary>
    public const string BaccaratBigWinKey = "BCR_BIGWIN_JP_GRAND";

    /// <summary>
    /// The Witcher's tile and the one key its four bet tabs read (go88.capturedLobby.json:104-108, hitclub.capturedLobby.json:104-108: the
    /// same <c>gameIdJackpot</c> and <c>mucCuoc</c> under 1K, 5K, 10K and 100K). It is the in-game key too (<c>WitcherFrames.PoolKey</c>):
    /// the version has ONE pool, which every bet level plays for, so the tile and the game show the same number.
    /// </summary>
    public const string WitcherTileId = "kts_9985";

    /// <inheritdoc cref="WitcherTileId"/>
    public const string WitcherJackpotKey = "TWITCHER_JP_GRAND";

    /// <summary>Ăn Khế Trả Vàng's tile and jackpot-table lines (docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md §7).</summary>
    public const string AnKheTraVangTileId = "kts_9998";

    /// <summary>
    /// The bet levels Ăn Khế Trả Vàng's lobby reads: the jackpot table has a line of kts_9998 under 1K, 5K and 100K alone — levels 2, 3
    /// and 5 — each naming the pool key of that level (<c>AKTV_JP_4_GRAND</c>, <c>AKTV_JP_20_GRAND</c>, <c>AKTV_JP_400_GRAND</c>;
    /// go88.capturedLobby.json and hitclub.capturedLobby.json, <c>configJackpotsNode/mucCuocJackpots</c> tabs 0, 1 and 3). The tile itself
    /// has one label and shows the LAST of the keys its jackpotConfig entry names (LobbyViewController.ts:1170-1193 takes
    /// <c>a[a.length - 1]</c>), which is the dearest of them: the lead, 27/12. The game's other two levels (250 and 25,000) keep pools the
    /// lobby never shows.
    /// </summary>
    private static readonly int[] AnKheTraVangTileLevels = [2, 3, 5];

    /// <summary>
    /// Sơn Tinh Thuỷ Tinh's tile and the three keys its bet tabs read (go88.capturedLobby.json:114-118, hitclub.capturedLobby.json the
    /// same: <c>mucCuoc</c> STTT_JACKPOT_500, _2500 and _25000 under 1K, 5K and 10K; T588/JackpotConfigManager.ts:106-109 names the same
    /// three). Each is a pool of a bet level — the version keeps one at every level — so the tile and the game show the same numbers.
    /// </summary>
    public const string SonTinhThuyTinhTileId = "kts_9999";

    /// <summary>Nhịp Điệu Sân Cỏ's tile (T589/LobbyConstants.ts:63 SOCCER_BEAST).</summary>
    public const string PitchRhythmTileId = "kts_9710";

    /// <summary>
    /// The bet levels of Nhịp Điệu Sân Cỏ whose GRAND a client reads, each under its own key
    /// (<see cref="Cc30SlotFrame.PoolKey"/>): its four bet tabs read 6, 7, 8 and 9 — <c>9710_6_GRAND</c> to <c>9710_9_GRAND</c>
    /// (go88.capturedLobby.json :268, :508, :760, :952; hitclub.capturedLobby.json :274, :520, :778, :986) — and the jackpot table reads
    /// the tenth, <c>9710_a_GRAND</c> (jackpotConfig.json :69, T588/JackpotConfigManager.ts:154-157). The levels this version has no
    /// reader for are left out: a key nothing reads is a row nothing shows.
    /// </summary>
    public static readonly IReadOnlyList<int> PitchRhythmJackpotLevels = [6, 7, 8, 9, 10];

    /// <summary>C5 Baccarat BigWin, 324: the one C5 table whose tile reads a jackpot (its <c>baccarat2</c> entry of the profile).</summary>
    public static C5GenerationBTable BaccaratBigWin { get; } = C5GenerationBTables.All.Single(table => table.ConfigKey == "baccarat2");

    /// <summary>The totals the Hitclub icon draws: its ten marks (LobbySoiCauGameIcon's <c>icons</c> in NewLobby.prefab), the newest last.</summary>
    public const int ResultsShown = 10;

    /// <summary>
    /// <c>J</c> of MD5's row: 0, a constant of the wire — NEVER read from the house fund or any account (the lead's Q2 of M3e, 2026-12-15).
    /// No client draws it: MD5's tile has two labels, its sides' totals, and its jackpot goes to a third it does not have (<c>indexKey</c>
    /// "2", JackpotConfigManager.ts:90-93 ⇒ LobbyViewController.ts:1120-1143); the jackpot table has no line of gid 101
    /// (configJackpotsNode.json). A row without <c>J</c> would hand the client <c>undefined</c> (MiniGameData.ts:110-133).
    /// </summary>
    public const long Md5Jackpot = 0;

    /// <summary>
    /// The 2009 room the Xóc Đĩa tile shows: the Phoenix house room (<see cref="XocDiaSevenGatesHouse.Phoenix"/>, room 9), the one whose
    /// jackpot is on the tile — a player who enters it sees the tile's number and the tile's marks there (the owner, 2026-12-26; Long's
    /// from 18/12 to then). It always plays, as the other house rooms do.
    /// </summary>
    public const short XocDiaRoadTable = (short)(XocDiaSevenGatesWire.FirstHouseRoom + (int)XocDiaSevenGatesHouse.Phoenix);

    public async Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken)
    {
        var rows = (await trenDuoi.ReadIconPoolsAsync(cancellationToken).ConfigureAwait(false))
            .Select(pool => new LobbyJackpotShown(TrenDuoiOptions.GameId, pool.Stake, pool.Amount))
            .ToList();
        if (taiXiuJackpot && await taiXiu.ReadLobbyRowAsync(ResultsShown, cancellationToken).ConfigureAwait(false) is { } row)
        {
            rows.Add(new LobbyJackpotShown(TaiXiuClassicGame.GameId, 0, row.Amount, row.Totals));
        }

        if (taiXiuMd5 is not null && await taiXiuMd5.ReadAsync(ResultsShown, cancellationToken).ConfigureAwait(false) is { } totals)
        {
            rows.Add(new LobbyJackpotShown(TaiXiuMd5Wire.ClientGameId, 0, Md5Jackpot, totals));
        }

        // No row when the game closed between the two reads: never a 0 for a jackpot that runs.
        if (xocDia is not null && await xocDia.ReadAsync(ResultsShown, cancellationToken).ConfigureAwait(false) is { } whites
            && (xocDiaJackpot ? await xocDia.ReadJackpotAsync(cancellationToken).ConfigureAwait(false) : 0) is { } phoenix)
        {
            rows.Add(new LobbyJackpotShown((short)XocDiaSevenGatesWire.GameId, 0, phoenix, whites));
        }

        if (aviatorClassic is not null && await aviatorClassic.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } pool)
        {
            rows.Add(new LobbyJackpotShown(AviatorClassicWire.ClientGameId, 0, pool));
        }

        if (batMon is not null && await batMon.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } batMonPool)
        {
            rows.Add(new LobbyJackpotShown(BatMonWire.ClientGameId, 0, batMonPool));
        }

        if (russianRoulette is not null && await russianRoulette.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } roulettePool)
        {
            rows.Add(new LobbyJackpotShown(RussianRouletteWire.ClientGameId, 0, roulettePool));
        }

        if (bauCua is not null && await bauCua.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } bauCuaPool)
        {
            rows.Add(new LobbyJackpotShown((short)BauCuaFourReelsWire.ClientGameId, 0, bauCuaPool));
        }

        if (hacHong is not null && await hacHong.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } hacHongPool)
        {
            rows.Add(new LobbyJackpotShown(HacHongWire.ClientGameId, 0, hacHongPool));
        }

        if (tamHoa is not null && await tamHoa.ReadLobbyPoolAsync(cancellationToken).ConfigureAwait(false) is { } tamHoaPool)
        {
            rows.Add(new LobbyJackpotShown(TamHoaWire.ClientGameId, 0, tamHoaPool));
        }

        rows.AddRange((live ?? []).Select(table => table.LobbyRow).OfType<LobbyJackpotShown>());

        return rows;
    }

    public async Task<IReadOnlyList<LobbyKeyedJackpot>> ReadKeyedAsync(CancellationToken cancellationToken)
    {
        var keyed = (await liveJackpots.ReadIconPoolsAsync(cancellationToken).ConfigureAwait(false))
            .Where(icon => icon.GameId == BaccaratBigWin.GameId)
            .Select(icon => new LobbyKeyedJackpot(BaccaratBigWin.PageId, BaccaratBigWinKey, icon.Amount))
            .ToList();
        if (cc30Slots is not null)
        {
            // One reading for the whole family. A closed game has no pool here (Cc30SlotPoolReader.ReadIconPoolsAsync reads the open
            // games alone), and so no made-up 0.
            var pools = await cc30Slots.ReadIconPoolsAsync(cancellationToken).ConfigureAwait(false);

            // The number the Witcher's four tabs read is the one pool itself (WitcherGame.PoolLevel): it keeps a single GRAND for every
            // bet level, and the tile's key is the in-game key.
            if (pools.FirstOrDefault(pool => pool.GameId == WitcherGame.Gid && pool.BetLevel == WitcherGame.PoolLevel) is { } witcher)
            {
                keyed.Add(new LobbyKeyedJackpot(WitcherTileId, WitcherJackpotKey, witcher.Amount));
            }

            // Sơn Tinh Thuỷ Tinh keeps a pool at every bet level and names the level's COIN in the key, so every pool is a key of its
            // own (SonTinhThuyTinhFrames.PoolKeyOf) — the in-game keys again. All six go out; the client looks up the three its tile
            // names, STTT_JACKPOT_500, _2500 and _25000 (T588/JackpotConfigManager.ts:106-109), and never reads the rest.
            foreach (var pool in pools.Where(pool => pool.GameId == SonTinhThuyTinhGame.Gid))
            {
                keyed.Add(new LobbyKeyedJackpot(SonTinhThuyTinhTileId, SonTinhThuyTinhFrames.KeyOf(pool.BetLevel), pool.Amount));
            }

            // Nhịp Điệu Sân Cỏ keeps a GRAND at every bet level, and its tile reads five of them by name: the number a tab
            // shows is the pool its own bet plays for, the same number the game shows in its own jackpot label.
            foreach (var pool in pools
                .Where(pool => pool.GameId == PitchRhythmGame.Gid && PitchRhythmJackpotLevels.Contains(pool.BetLevel))
                .OrderBy(pool => pool.BetLevel))
            {
                keyed.Add(new LobbyKeyedJackpot(
                    PitchRhythmTileId,
                    Cc30SlotFrame.PoolKey(PitchRhythmFrames.Prefix, pool.BetLevel, JackpotTier.Grand),
                    pool.Amount));
            }

            keyed.AddRange(pools
                .Where(pool => pool.GameId == AnKheTraVangGame.Gid && AnKheTraVangTileLevels.Contains(pool.BetLevel))
                .Select(pool => new LobbyKeyedJackpot(
                    AnKheTraVangTileId,
                    AnKheTraVangFrames.PoolKeyAt(pool.BetLevel, JackpotTier.Grand),
                    pool.Amount)));
        }

        return keyed;
    }
}
