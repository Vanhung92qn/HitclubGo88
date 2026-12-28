using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The all-games history knows every game this wire plays (ticket C, C2a; the lead, 2026-12-18): against the games a migrated database holds,
/// each game of game.game_switch is either a game of this line — with the client's id of it and the name the cell shows (SimmsJsonRest.
/// AllGamesGames), and a round kind the history reads — or a Sunwin-era game no client of this line plays. A game added without its words
/// or its kind turns this red, before a player sees a row with no name, or no row. And each game's cell (<see cref="AllGamesCell"/>, C2b-2) is
/// one the client has for that id: a detail is sent to exactly the cells that read one.
/// </summary>
public sealed class GenBAllGamesGuardTests(PostgresFixture fixture)
{
    /// <summary>
    /// The round kind of each game this wire plays (docs/cong/go88: each game's contract; LedgerPrimitives.cs): what the history reads it by.
    /// The C5 tables and the gen-B Live games are LiveRound; the card games of the table stack (V604, V607, V110) TableStackRound.
    /// </summary>
    private static readonly Dictionary<short, short> KindOf = new()
    {
        [100] = LedgerReferenceKind.GameRound,
        [2100] = LedgerReferenceKind.GameRound,
        [199] = LedgerReferenceKind.SlotSpin,
        [2202] = LedgerReferenceKind.SlotSpin,
        [2204] = LedgerReferenceKind.SlotSpin,
        [606] = LedgerReferenceKind.SlotSpin,
        [605] = LedgerReferenceKind.SlotSpin,
        [206] = LedgerReferenceKind.TrenDuoiSession,
        [2305] = LedgerReferenceKind.LiveRound,
        [2306] = LedgerReferenceKind.LiveRound,
        [313] = LedgerReferenceKind.LiveRound,
        [320] = LedgerReferenceKind.LiveRound,
        [321] = LedgerReferenceKind.LiveRound,
        [322] = LedgerReferenceKind.LiveRound,
        [323] = LedgerReferenceKind.LiveRound,
        [324] = LedgerReferenceKind.LiveRound,
        [327] = LedgerReferenceKind.LiveRound,
        [328] = LedgerReferenceKind.LiveRound,
        [435] = LedgerReferenceKind.LiveRound,
        [2506] = LedgerReferenceKind.AviatorRound,
        [2009] = LedgerReferenceKind.XocDiaRound,
        [2012] = LedgerReferenceKind.BauCuaRound,
        [3012] = LedgerReferenceKind.BauCuaRound,
        [4012] = LedgerReferenceKind.BauCuaRound,
        [2422] = LedgerReferenceKind.XiDachRound,
        [2407] = LedgerReferenceKind.SicboRound,
        [2420] = LedgerReferenceKind.BaccaratRound,
        [2507] = LedgerReferenceKind.RongHoRound,
        [3407] = LedgerReferenceKind.SicboRound,
        [2400] = LedgerReferenceKind.BanCaSession,
        [2001] = LedgerReferenceKind.TableRound,
        [3001] = LedgerReferenceKind.TableRound,
        [2002] = LedgerReferenceKind.TableRound,
        [2004] = LedgerReferenceKind.TableRound,
        [2008] = LedgerReferenceKind.TableRound,
        [603] = LedgerReferenceKind.TableRound,
        [604] = LedgerReferenceKind.TableRound,
        [2005] = LedgerReferenceKind.TableStackRound,
        [2007] = LedgerReferenceKind.TableStackRound,
        [6] = LedgerReferenceKind.TableStackRound,
        [601] = LedgerReferenceKind.BatMonRound,
        [602] = LedgerReferenceKind.TamHoaRound,
        [608] = LedgerReferenceKind.PlinkoSpin,
        [302] = LedgerReferenceKind.LoDeDraw,
        [610] = LedgerReferenceKind.HacHongRound,
        [611] = LedgerReferenceKind.RussianRouletteRound,
        [612] = LedgerReferenceKind.LongTuRound,
        [2303] = LedgerReferenceKind.LoDeDraw,
        [2415] = LedgerReferenceKind.KenoTwentyOfEightyRound,
        [609] = LedgerReferenceKind.NumberGameRound,
        [607] = LedgerReferenceKind.DaoVangSession,
        [620] = LedgerReferenceKind.Cc30SlotSession,
        [621] = LedgerReferenceKind.Cc30SlotSession,
        [622] = LedgerReferenceKind.Cc30SlotSession,
        [623] = LedgerReferenceKind.Cc30SlotSession,
        [624] = LedgerReferenceKind.Cc30SlotSession,
        [625] = LedgerReferenceKind.Cc30SlotSession,
        [627] = LedgerReferenceKind.Cc30SlotSession,
        [628] = LedgerReferenceKind.Cc30SlotSession,
        [629] = LedgerReferenceKind.Cc30SlotSession,
        [630] = LedgerReferenceKind.Cc30SlotSession,
        [631] = LedgerReferenceKind.Cc30SlotSession,
        [632] = LedgerReferenceKind.Cc30SlotSession,
        [633] = LedgerReferenceKind.Cc30SlotSession,
        [634] = LedgerReferenceKind.Cc30SlotSession,
        // Kho Báu Aztec: the money of the cc30 slot family, the wire its own (C6).
        [635] = LedgerReferenceKind.Cc30SlotSession,
    };

    /// <summary>
    /// The Sunwin-era games still in the switch that no client of this line plays (docs/cong/README.md §5): the card games whose version
    /// here is 2000 + their id (2001, 2002, 2004, 2005, 2007, 2008), Bắn Cá 400 (here 2400), Sicbo 407, Baccarat 420. Lô Đề 302 is played
    /// here from 2026-12-27 (the owner's decision; docs/cong/go88/HOP-DONG-LO-DE.md §3), under the lobby's vgld_1005.
    /// </summary>
    private static readonly HashSet<short> NotOnThisWire = [1, 2, 4, 5, 7, 8, 400, 407, 420];

    /// <summary>gameNameConvert's keys (G T606/GamePlayManager.ts:125-158, H T606 :126-159, the same): a key the table sends is one of them.</summary>
    private static readonly HashSet<string> NameKeys =
    [
        "Xidach Game Center", "STTT:Son Tinh Thuy Tinh", "AKTV:An Khe Tra Vang", "BDMN:Biet Doi My Nu", "DDQATAR:Duong Den Vinh Quang",
        "PLT:Phuc Loc Tho", "TiPhuDaiDuong", "Sportbook", "AiCap:Bi Mat Cleopatra", "TW:The Witcher", "Lotte", "TuLinh:Tu Linh Slot Service",
        "ThanhXaBachXa:Thanh Xa Bach Xa Slot Service", "MaDao:Ma Dao Le Anh", "XMas:Giang Sinh Huyen Bi", "FortuneGong:FortuneGong",
        "LiXi:Li Xi May Man", "Baccarat Game Center", "Tài Xỉu KCB", "KSport", "XD Online", "Tài Xỉu Online", "Xóc Đĩa Online", "Xóc Đĩa Live",
        "Tài Xỉu Live", "Xi Dach", "TetU:TetU", "Lô đề 1 phút", "Lô đề 3 phút", "Lô đề 5 phút", "Tam Hoa", "Treasures of Aztec",
        "Baccarat live Bigwin",
    ];

    /// <summary>
    /// The client ids whose cell reads <c>game_your_bet</c> at all (allowShowGameYourBet's own table, G T607/RMCGameYourBetOK.ts:4-33, H T607
    /// the same with <c>vgmn_108</c> as well): for any other id it prints "-", whatever the row carries. No <c>gameyourbetokConfig</c> is sent
    /// (the lead, plan C2b Q6 A), so this table is the whole of it.
    /// </summary>
    private static readonly HashSet<string> ReadsYourBet =
    [
        "sbt_1004", "sb_gs", "ktmn_5998", "vgmn_100", "vgmn_101", "vgs_204", "vgs_205", "vgmn_202", "kts_9988", "ktmn_5999", "vgld_1005",
        "vgnb_1002", "vgmn_206", "vgcg_9", "qs_txgo-101", "qs_xocdia-102", "vgcg_14", "vgmn_221", "mn_1005", "mn_1006", "mn_1007", "vgmn_224",
        "vgmn_109", "vgmn_110", "sb_volta", "vgmn_230", "vgmn_111", "vgs_270", "vgmn_97", "vgmn_108",
    ];

    /// <summary>
    /// The ids allowShowGameYourBet lets through whose own branch then throws the value away and writes "-" regardless: Mèo Tài Lộc's
    /// (G T626/LSCAllItem.ts:158-160, H the same). A detail sent for one of these would be read and dropped, so none is sent.
    /// </summary>
    private static readonly HashSet<string> PrintsDashAnyway = ["vgmn_224"];

    /// <summary>The C5 tables, whose cell reads the row before it asks allowShowGameYourBet at all (G T625/LSCAllItem.ts:83, 201-203).</summary>
    private static readonly HashSet<string> C5Tables =
    [
        "lctp_dragontiger_314", "lctp_xocdia_77786", "lctp_sicbo_77783", "lctp_baucua_77784", "lctp_baccarat_77778", "lctp_sicbo_77782",
        "lctp_baccarat_77779", "lctp_roulette_77886",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_game_of_the_switch_is_a_game_the_all_games_history_names_and_reads_or_one_no_client_of_this_line_plays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var games = new List<short>();
        await using (var command = db.Admin.CreateCommand("SELECT game_id FROM game.game_switch ORDER BY game_id"))
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                games.Add(reader.GetInt16(0));
            }
        }

        // It saw the games: a Sunwin-era one this line plays, the line's own, and one of a family the history did not read before.
        Assert.Contains((short)100, games);
        Assert.Contains((short)2100, games);
        Assert.Contains((short)601, games);
        var unplaced = games.Where(game => !KindOf.ContainsKey(game) && !NotOnThisWire.Contains(game)).ToList();
        Assert.True(unplaced.Count == 0, "Games of the switch neither of this line nor named as not on it: " + string.Join(", ", unplaced));
        Assert.False(games.Any(game => KindOf.ContainsKey(game) && NotOnThisWire.Contains(game)), "A game both of this line and not on it.");

        foreach (var (game, kind) in KindOf)
        {
            Assert.True(SimmsJsonRest.AllGamesGames.TryGetValue(game, out var words), $"game {game} has no words in the all-games history");
            Assert.False(string.IsNullOrWhiteSpace(words.ClientId), $"game {game}");
            Assert.True(words.NameKey is null || NameKeys.Contains(words.NameKey), $"game {game}: {words.NameKey} is no key of gameNameConvert");
            // The name it shows when gameNameConvert has none: the game's own, never the history's fallback.
            Assert.True(words.NameKey is not null || HistoryWords.ServiceOf(game) != "Game bài", $"game {game} has no name of its own");
            Assert.True(RoundRef.Of(kind, 1) is not null, $"game {game}: the history reads no round of kind {kind}");
            // A detail is sent to exactly the cells that read one (ticket C, C2b-2): a game whose id the cell does not read must send none
            // (it would print "-" and the read would be wasted), and one it does read must have the shape its branch parses.
            var reads = (ReadsYourBet.Contains(words.ClientId) && !PrintsDashAnyway.Contains(words.ClientId)) || C5Tables.Contains(words.ClientId);
            Assert.True(
                reads == (words.Cell != AllGamesCell.None),
                $"game {game} ({words.ClientId}): cell {words.Cell}, but the client {(reads ? "reads" : "does not read")} its game_your_bet");
            Assert.True(
                C5Tables.Contains(words.ClientId) == (words.Cell == AllGamesCell.C5),
                $"game {game} ({words.ClientId}): only a C5 table's cell reads a C5 round");
        }

        // It saw the cells: the games whose id the client reads are the ones with a detail, and there are both kinds.
        Assert.Equal(
            KindOf.Keys.Count(game => SimmsJsonRest.AllGamesGames[game].Cell != AllGamesCell.None),
            KindOf.Keys.Count(game =>
                (ReadsYourBet.Contains(SimmsJsonRest.AllGamesGames[game].ClientId) && !PrintsDashAnyway.Contains(SimmsJsonRest.AllGamesGames[game].ClientId))
                || C5Tables.Contains(SimmsJsonRest.AllGamesGames[game].ClientId)));
        Assert.Contains(KindOf.Keys, game => SimmsJsonRest.AllGamesGames[game].Cell == AllGamesCell.None);

        // And the table names no game outside the switch's.
        Assert.Empty(SimmsJsonRest.AllGamesGames.Keys.Where(game => !KindOf.ContainsKey(game)));
    }
}
