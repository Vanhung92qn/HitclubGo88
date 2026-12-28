using Games.TaiXiu;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The operator's switch (docs/THIET-KE-P5.md §4.14; V012): a game opens a round only while its switch is open — a rule
/// of the DATABASE, a condition of the statement that opens a round — and a round already open is played to its end.
/// On real PostgreSQL, through the runtime role.
/// </summary>
public sealed class GameSwitchTests(PostgresFixture fixture)
{
    /// <summary>
    /// The switches the base stream brings, each saying "migration V…": the fixture's database runs the base stream alone. A line's stream
    /// brings its games' switches on its own databases (LineMigrations, docs/KE-HOACH-TAI-CAU-TRUC.md §2.5) — never counted here.
    /// </summary>
    internal const long BaseStreamSwitches = 75;

    private const short TaiXiu = TaiXiuClassicGame.GameId;
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Tài Xỉu was live when the switch came: its row is there, open, and says where it is from.</summary>
    [Fact]
    public async Task The_migration_leaves_tai_xiu_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);

        var row = await switches.ReadAsync(TaiXiu, Ct);

        Assert.NotNull(row);
        Assert.True(row.Open);
        Assert.Equal("migration V012", row.ChangedBy);
        Assert.Null(await switches.ReadAsync(3, Ct));   // Ba Cây: a gid the client has no game for

        // Tài Xỉu's row, and the rows of game 1 that V013 brings, of Sicbo (407) that V014 brings, of Bầu Cua (16) that V021
        // brings, of Xóc Đĩa Tứ Linh (14) that V023 brings, of the classic Xóc Đĩa (9) that V027 brings, of Bầu Cua Classic
        // (12) that V028 brings, and of the six card games of the lanes — Sâm Lốc (2, V051), Mậu Binh (4, V080), Liêng (5,
        // V060), Poker (6, V110), Xì Tố (7, V120), Phỏm (8, V070) — and of Rồng Hổ (507, V100), Lô Đề's two (302, 303, V130)
        // and Baccarat Kim Tài (420, V150), the mini slots' three (199, 202, 219, V170), Trên Dưới (206, V180), Roulette 3D (427, V190), Aviator (506, V200) and Thần Tài (204, V220), all closed (CardTableSchemaTests, SicboRoundStoreTests; Bầu Cua's, Xóc Đĩa's, the
        // card games' and the others here: each opens with its game-switch open).
        // And Thần Tài (204, V220), closed too.
        // And Thủy Cung (205, V223), closed too.
        // And Na Tra (421, V280), closed too.
        // And Avenger (218, V224), closed too.
        // And Ông Đồ (418, V283), closed too.
        // And Bắn Cá (400, V340), closed too.
        // And Hải Tặc (217, V225), closed too.
        // And the nine live games (305, 306, 320, 321, 322, 323, 324, 327, 329, V356), closed too.
        // And the four of Đợt Live 2 (313, 325, 328, 435, V450), closed too.
        // And Bí Ngô Ma Quái (429, V392), closed too.
        // And Tứ Thần Thú (411, V410), closed too.
        // And Lân Sinh Phú Quý (330, V400), closed too.
        // And Frankenstein (433, V393), closed too.
        // And Tây Du (412, V401), closed too.
        // And Santa Hậu Đậu (431, V411), closed too.
        // And Momotaro (432, V394), closed too.
        // And Lộc Mã Như Ý (333, V420), closed too.
        // And Kim Cương AnyTwo (2202, V571), closed too.
        // And Sâm Lốc with pair straights (2002, V572), closed too.
        // And Aviator Classic (2506, V573), closed too, with its lease row.
        // And Mậu Binh ScaledScoops (2004, V580), closed too.
        // And the gen-B portals' two live games (2305, 2306, V587), closed too, each with its lease row.
        // And Tài Xỉu MD5 (2100, V581), closed too, with its lease row; and Phỏm RisingEats (2008, V579), closed too.
        // And Bắn Cá Hải Thần (2400, V590), closed too.
        // And Tiến Lên HeavyBombs (2001, V583), closed too.
        // And Tiến Lên StakeMultiples (3001, V584), closed too.
        // And Liêng ThreeBettingRounds (2005, V604), closed too.
        // And Xì Tố UncappedThreeStreets (2007, V607), closed too.
        // And Thần Tài WildPops (2204, V608), closed too.
        // And Xóc Đĩa SevenGates (2009, V585), closed too, with its lease row.
        // And Keno TwentyOfEighty (2415, V690), closed too, with its lease row.
        // And Bầu Cua FourReels (2012, V640), closed too, with its lease row and its jackpot pool.
        // And Lô Đề MD5 (2303, V680), closed too.
        // And Bầu Cua Bonus (3012, V710), closed too, with its lease row.
        // Less Xèng's (404, V250), Sun Rồng's (501, V230) and Kỳ Lân's (508, V290): V730 takes them away with their lease rows.
        // Less Blackjack's (13, V160), Cờ Úp's (402, V330) and Chắn's (408, V320): V731 takes them away with theirs.
        // Less the sixteen slot games' — the ten cc30 slots (330, 333, 411, 412, 418, 421, 429, 431, 432, 433) and Sunwin's six Simms
        // slots (202, 204, 205, 217, 218, 219): V732 takes them away with their lease rows.
        // Less Keno's (415, V240), Xì Dách Hoàng Gia's (422, V260) and Poker AOF's (426, V310): V733 takes them away with theirs.
        // Less Roulette 3D's (427, V190) and Rồng Hổ's (507, V100): V734 takes them away with theirs.
        // Less Bầu Cua Lộc Thú's (16) and Classic's (12), Xóc Đĩa Tứ Linh's (14) and Classic's (9), Lô Đề Nhanh's (303) and Aviator Sun
        // Phụng's (506): V735 takes them away with their lease rows.
        // Less Tài Xỉu Live's (305), Xóc Đĩa Live's (306), Xóc Đĩa Jackpot's (329, V356) and Volta S's (325, V450): V736 takes them away
        // with their lease rows.
        // And Bát Môn (601, V750), closed too, with its lease row and its jackpot pool.
        // And Catte (603, V760), closed too.
        // And Cào Rùa (604, V763), closed too.
        // And Tam Hoa (602, V790), closed too, with its lease row and its jackpot pool.
        // And Tây Du Ký (606, V870), closed too, with its three jackpot pools.
        // And Hắc Hồng (610, V920), closed too, with its lease row and its jackpot pool.
        // And Number Game (609, V900), closed too, with its lease row.
        // And Cò Quay Nga (611, V930), closed too, with its lease row and its jackpot pool.
        // And Long Tu (612, V940), closed too, with its lease row.
        // And Plinko (608, V890), closed too, with a jackpot pool for each of its bet levels; it has no round and no lease.
        // And Mèo Tài Lộc (605, V860), closed too, with its five slot pools.
        // And Đào Vàng (607, V880), closed too; it has no round and no lease: a session is one player's.
        // The Witcher 620, the first Ktek slot (V960): one more.
        // And Kho Báu Aztec (635, V1105), closed too: the first game over the C6 wire, with no round, no lease and no pool.
        Assert.Equal(BaseStreamSwitches, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch"));

        // They are the base stream's, all of them: the fixture's database ran it alone — no line's history table beside the base's, which
        // holds every migration of the base stream and nothing else.
        Assert.Equal(BaseStreamSwitches, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch WHERE changed_by LIKE 'migration V%'"));
        Assert.Equal(
            "__EFMigrationsHistory",
            await db.ScalarAsync<string>("SELECT string_agg(tablename, ',' ORDER BY tablename) FROM pg_tables WHERE tablename LIKE '\\_\\_EFMigrationsHistory%'"));
        await using (var context = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(db.Admin).Options))
        {
            Assert.Equal(context.Database.GetMigrations().LongCount(), await db.ScalarAsync<long>("SELECT count(*) FROM \"__EFMigrationsHistory\""));
        }

        Assert.Null(await switches.ReadAsync(404, Ct));
        Assert.Null(await switches.ReadAsync(13, Ct));
        Assert.Null(await switches.ReadAsync(402, Ct));
        Assert.Null(await switches.ReadAsync(408, Ct));
        Assert.False((await switches.ReadAsync(2, Ct))!.Open);
        Assert.False((await switches.ReadAsync(4, Ct))!.Open);
        Assert.False((await switches.ReadAsync(5, Ct))!.Open);
        Assert.False((await switches.ReadAsync(6, Ct))!.Open);
        Assert.False((await switches.ReadAsync(8, Ct))!.Open);
        Assert.Null(await switches.ReadAsync(507, Ct));
        Assert.Null(await switches.ReadAsync(506, Ct));
        Assert.Null(await switches.ReadAsync(501, Ct));
        Assert.False((await switches.ReadAsync(7, Ct))!.Open);
        Assert.Null(await switches.ReadAsync(16, Ct));
        Assert.False((await switches.ReadAsync(206, Ct))!.Open);
        Assert.Null(await switches.ReadAsync(415, Ct));
        Assert.Null(await switches.ReadAsync(14, Ct));
        Assert.Null(await switches.ReadAsync(12, Ct));
        Assert.Null(await switches.ReadAsync(9, Ct));
        Assert.Null(await switches.ReadAsync(303, Ct));
        Assert.Null(await switches.ReadAsync(204, Ct));
        Assert.Null(await switches.ReadAsync(205, Ct));
        Assert.Null(await switches.ReadAsync(508, Ct));
        Assert.Null(await switches.ReadAsync(421, Ct));
        Assert.Null(await switches.ReadAsync(218, Ct));
        Assert.Null(await switches.ReadAsync(426, Ct));
        Assert.Null(await switches.ReadAsync(427, Ct));
        Assert.Null(await switches.ReadAsync(418, Ct));
        Assert.False((await switches.ReadAsync(400, Ct))!.Open);
        Assert.Null(await switches.ReadAsync(217, Ct));
        Assert.Null(await switches.ReadAsync(429, Ct));
        Assert.Null(await switches.ReadAsync(411, Ct));
        Assert.Null(await switches.ReadAsync(330, Ct));
        Assert.Null(await switches.ReadAsync(433, Ct));
        Assert.Null(await switches.ReadAsync(412, Ct));
        Assert.Null(await switches.ReadAsync(431, Ct));
        Assert.Null(await switches.ReadAsync(432, Ct));
        Assert.Null(await switches.ReadAsync(202, Ct));
        Assert.Null(await switches.ReadAsync(219, Ct));
        Assert.Null(await switches.ReadAsync(333, Ct));
        // The nine live games (V356, docs/THIET-KE-LIVE.md §6.4) come in closed; V736 takes 305, 306 and 329 away.
        Assert.Null(await switches.ReadAsync(305, Ct));
        Assert.Null(await switches.ReadAsync(306, Ct));
        Assert.False((await switches.ReadAsync(320, Ct))!.Open);
        Assert.False((await switches.ReadAsync(321, Ct))!.Open);
        Assert.False((await switches.ReadAsync(322, Ct))!.Open);
        Assert.False((await switches.ReadAsync(323, Ct))!.Open);
        Assert.False((await switches.ReadAsync(324, Ct))!.Open);
        Assert.False((await switches.ReadAsync(327, Ct))!.Open);
        Assert.Null(await switches.ReadAsync(329, Ct));
        // Đợt Live 2's four (V450) come in closed the same way, each with its lease row; V736 takes Volta S's (325) away, its lease row with it.
        Assert.Null(await switches.ReadAsync(325, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id IN (305, 306, 325, 329)"));
        foreach (short game in new short[] { 313, 328, 435 })
        {
            var live = (await switches.ReadAsync(game, Ct))!;
            Assert.False(live.Open);
            Assert.Equal("migration V450", live.ChangedBy);
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {game}"));
        }

        // Aviator Classic (V573) comes in closed the same way, with its lease row: its driver runs on every host and only holds the lease.
        var classic = (await switches.ReadAsync(2506, Ct))!;
        Assert.False(classic.Open);
        Assert.Equal("migration V573", classic.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2506"));

        // Mậu Binh ScaledScoops (V580) comes in closed the same way, a card game of the tables: its row of game.card_game, no lease.
        var scaledScoops = (await switches.ReadAsync(2004, Ct))!;
        Assert.False(scaledScoops.Open);
        Assert.Equal("migration V580", scaledScoops.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 2004"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2004"));

        // Phỏm RisingEats (V579) comes in closed the same way, a card game of the tables: its row of game.card_game, no lease.
        var risingEats = (await switches.ReadAsync(2008, Ct))!;
        Assert.False(risingEats.Open);
        Assert.Equal("migration V579", risingEats.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 2008"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2008"));

        // Tiến Lên HeavyBombs (V583), Đếm Lá of the gen-B portals, comes in closed the same way: its row of game.card_game, no lease.
        var heavyBombs = (await switches.ReadAsync(2001, Ct))!;
        Assert.False(heavyBombs.Open);
        Assert.Equal("migration V583", heavyBombs.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 2001"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2001"));

        // Tiến Lên StakeMultiples (V584), Miền Nam of the gen-B portals, comes in closed the same way: its row of game.card_game, no lease.
        var stakeMultiples = (await switches.ReadAsync(3001, Ct))!;
        Assert.False(stakeMultiples.Open);
        Assert.Equal("migration V584", stakeMultiples.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 3001"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 3001"));

        // Liêng ThreeBettingRounds (V604), three betting rounds for the gen-B portals, comes in closed the same way: its row of
        // game.card_game under the table stack (money model 2) as Sunwin's Liêng's, no lease.
        var threeBettingRounds = (await switches.ReadAsync(2005, Ct))!;
        Assert.False(threeBettingRounds.Open);
        Assert.Equal("migration V604", threeBettingRounds.ChangedBy);
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT money_model::bigint FROM game.card_game WHERE game_id = 2005"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2005"));

        // Xì Tố UncappedThreeStreets (V607), no raise cap and betting from the third card for the gen-B portals, comes in closed the same
        // way: its row of game.card_game under the table stack (money model 2) as Sunwin's Xì Tố's, no lease.
        var uncappedThreeStreets = (await switches.ReadAsync(2007, Ct))!;
        Assert.False(uncappedThreeStreets.Open);
        Assert.Equal("migration V607", uncappedThreeStreets.ChangedBy);
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT money_model::bigint FROM game.card_game WHERE game_id = 2007"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2007"));

        // Thần Tài WildPops (V608), Thần Tài of the gen-B portals, comes in closed the same way: its three pools, no lease.
        var wildPops = (await switches.ReadAsync(2204, Ct))!;
        Assert.False(wildPops.Open);
        Assert.Equal("migration V608", wildPops.ChangedBy);
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_pool WHERE game_id = 2204"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2204"));

        // Xóc Đĩa SevenGates (V585), the Hitclub and Go88 Xóc Đĩa at the classic tables, comes in closed the same way, with its lease
        // row: its six tables' rounds are the family's, driven under one lease, as game 9's.
        var sevenGates = (await switches.ReadAsync(2009, Ct))!;
        Assert.False(sevenGates.Open);
        Assert.Equal("migration V585", sevenGates.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2009"));

        // Bầu Cua FourReels (V640), the Hitclub and Go88 Bầu Cua, comes in closed the same way, with its lease row — its one room's rounds
        // are the family's, driven under a lease, as 12's — and its jackpot pool: 650 of a loser's money, no cap, and the 50,000,000 it
        // starts again from after a win (V980; the classic's 5,000,000 before it).
        var fourReels = (await switches.ReadAsync(2012, Ct))!;
        Assert.False(fourReels.Open);
        Assert.Equal("migration V640", fourReels.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2012"));
        Assert.Equal(
            "50000000,50000000,650,",
            await db.ScalarAsync<string>("SELECT amount || ',' || seed || ',' || contribution_bps || ',' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = 2012"));

        // The gen-B portals' Live Tài Xỉu and Live Xóc Đĩa (V587) come in closed the same way, each with its lease row.
        foreach (short game in new short[] { 2305, 2306 })
        {
            var live = (await switches.ReadAsync(game, Ct))!;
            Assert.False(live.Open);
            Assert.Equal("migration V587", live.ChangedBy);
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {game}"));
        }

        // Tài Xỉu MD5 (V581) comes in closed the same way, with its lease row: its rounds are the family's, driven under a lease.
        var md5 = (await switches.ReadAsync(2100, Ct))!;
        Assert.False(md5.Open);
        Assert.Equal("migration V581", md5.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2100"));

        // Bắn Cá Hải Thần (V590) comes in closed, with no lease: each player's session serves it, as Thiềm Thừ (400).
        var haiThan = (await switches.ReadAsync(2400, Ct))!;
        Assert.False(haiThan.Open);
        Assert.Equal("migration V590", haiThan.ChangedBy);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2400"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.session_game WHERE game_id = 2400"));

        // Bầu Cua Bonus (V710) comes in closed, with its lease row: its rounds are the family's, driven under a lease.
        var bauCuaBonus = (await switches.ReadAsync(3012, Ct))!;
        Assert.False(bauCuaBonus.Open);
        Assert.Equal("migration V710", bauCuaBonus.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 3012"));
        // Xì Dách AutoDrawTo21 (V721), the gen-B portals' Xì Dách, comes in closed with its lease row and its six public tables.
        var autoDrawTo21 = (await switches.ReadAsync(2422, Ct))!;
        Assert.False(autoDrawTo21.Open);
        Assert.Equal("migration V721", autoDrawTo21.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2422"));
        Assert.Equal(6L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_table WHERE game_id = 2422 AND kind = 1 AND capacity = 4"));

        // Catte (V760), a family Sunwin has not, comes in closed as a card game of the tables: its row of game.card_game, no lease.
        var catte = (await switches.ReadAsync(603, Ct))!;
        Assert.False(catte.Open);
        Assert.Equal("migration V760", catte.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 603 AND money_model = 1"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 603"));

        // Cào Rùa (V763), a family Sunwin has not, comes in closed as a card game of the tables: its row of game.card_game, the house
        // paying three stakes at most (the bonus of J♥ Q♥ K♥, its C# rules' bound: CardTableSchemaTests holds the two equal), no lease.
        var caoRua = (await switches.ReadAsync(604, Ct))!;
        Assert.False(caoRua.Open);
        Assert.Equal("migration V763", caoRua.ChangedBy);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 604 AND money_model = 1 AND house_bonus_stakes = 3"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 604"));
    }

    /// <summary>
    /// The rule itself, in the statement: while the game is closed the opening is refused — whoever asks, with the lease
    /// good and nothing else in its way — and it applies once the game is opened again.
    /// </summary>
    [Fact]
    public async Task No_round_is_opened_while_the_game_is_closed_and_one_is_once_it_is_opened_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.NotNull(await switches.SetAsync(TaiXiu, open: false, "the operator", "maintenance", Ct));
        var refused = await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);
        var still = await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);
        Assert.NotNull(await switches.SetAsync(TaiXiu, open: true, "the operator", null, Ct));
        var opened = await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);

        Assert.Null(refused);
        Assert.Null(still);
        Assert.NotNull(opened);
        Assert.Equal(1, opened.Sid);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.round"));
    }

    /// <summary>
    /// Closing never voids and never touches money: a round that is open when the game is closed takes its bets, is
    /// closed at its time and settled like any round — every coin where the outcome puts it. Only the NEXT round does
    /// not open.
    /// </summary>
    [Fact]
    public async Task A_round_already_open_is_played_to_its_end_under_a_closed_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.NotNull(await switches.SetAsync(TaiXiu, open: false, "the operator", "closing after this round", Ct));
        var bets = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.MakePaidAsync(Ct);
        var next = await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct);

        Assert.Equal(2, bets.Taken.Count);
        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        // Thirteen: Tài wins the 5,000 matched, less the 2% rake on it.
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(tai.Main, Ct));
        Assert.Equal(5_000, await world.BalanceAsync(xiu.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Null(next);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.round"));
    }

    /// <summary>
    /// The command's write: it says who and when; asked for what the row already is it changes NOTHING (who closed the
    /// game stays who closed it); a game without a row is refused, not made.
    /// </summary>
    [Fact]
    public async Task Setting_the_switch_writes_who_and_when_once_and_refuses_a_game_it_does_not_know()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var before = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");

        var closed = await switches.SetAsync(TaiXiu, open: false, "  the operator ", "  maintenance  ", Ct);
        var again = await switches.SetAsync(TaiXiu, open: false, "somebody else", "another note", Ct);
        var unknown = await switches.SetAsync(3, open: false, "the operator", null, Ct);

        Assert.NotNull(closed);
        Assert.True(closed.Value.Before.Open);
        Assert.Equal("migration V012", closed.Value.Before.ChangedBy);
        Assert.Equal(new GameSwitchRow(TaiXiu, false, closed.Value.After.ChangedAt, "the operator", "maintenance"), closed.Value.After);
        Assert.InRange(closed.Value.After.ChangedAt.UtcDateTime, before, await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"));
        // Already closed: the row before and after are the row as the first command left it.
        Assert.NotNull(again);
        Assert.Equal(closed.Value.After, again.Value.Before);
        Assert.Equal(closed.Value.After, again.Value.After);
        Assert.Equal(closed.Value.After, await switches.ReadAsync(TaiXiu, Ct));
        Assert.Null(unknown);

        // No row was added for the game it does not know: Tài Xỉu's, game 1's (V013), Sicbo's (V014), Bầu Cua's two (V021,
        // V028), Xóc Đĩa's two (V023, V027), the six card games' of the lanes (V051, V080, V060, V110, V120, V070), Rồng Hổ's
        // (V100), Lô Đề's two (V130), Baccarat's (V150), the mini slots' three (V170), Trên Dưới's (V180), Roulette's (V190), Aviator's (V200), as before.
        // And Thần Tài's (V220).
        // And Thủy Cung's (V223).
        // And Na Tra's (V280).
        // And Avenger's (V224).
        // And Ông Đồ's (V283).
        // And Bắn Cá's (V340).
        // And Hải Tặc's (V225).
        // And the nine live games' (V356).
        // And Đợt Live 2's four (V450).
        // And Bí Ngô's (V392).
        // And Tứ Thần Thú's (V410).
        // And Lân Sinh's (V400).
        // And Frankenstein's (V393).
        // And Tây Du's (V401).
        // And Santa's (V411).
        // And Momotaro's (V394).
        // And Lộc Mã Như Ý's (V420).
        // And Kim Cương AnyTwo's (V571).
        // And Sâm Lốc with pair straights' (V572).
        // And Aviator Classic's (V573).
        // And Mậu Binh ScaledScoops' (V580).
        // And the gen-B portals' two live games' (V587).
        // And Tài Xỉu MD5's (V581), and Phỏm RisingEats' (V579).
        // And Bắn Cá Hải Thần's (V590).
        // And Tiến Lên HeavyBombs' (V583).
        // And Tiến Lên StakeMultiples' (V584).
        // And Liêng ThreeBettingRounds' (V604).
        // And Xì Tố UncappedThreeStreets' (V607).
        // And Thần Tài WildPops' (V608).
        // And Xóc Đĩa SevenGates' (V585).
        // And Keno TwentyOfEighty's (V690).
        // Less the three V730 takes away (404, 501, 508) and the three V731 takes away (13, 402, 408).
        // Less the sixteen V732 takes away, the three V733 takes away (415, 422, 426) and the two V734 takes away (427, 507).
        // Less the six V735 takes away (9, 12, 14, 16, 303, 506).
        // Less the four V736 takes away (305, 306, 325, 329).
        // And Bát Môn's (V750).
        // And Catte's (V760).
        // And Cào Rùa's (V763).
        // And Tam Hoa's (V790).
        // And Kho Báu Aztec's (V1105).
        Assert.Equal(BaseStreamSwitches, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch"));
    }

    /// <summary>
    /// Two operators close the same game at the same moment (review P5.6 round 4, M4-8): the second WAITS for the first
    /// — the command reads the row FOR UPDATE — and then finds the game already closed: it writes nothing, and who
    /// closed the game, and when, stay the first's. Read without the lock, the second saw the game still open, wrote
    /// over the first, and both were told "changed": "asked for the state the row already has, it changes NOTHING" was
    /// true of one caller at a time only.
    /// </summary>
    [Fact]
    public async Task Two_operators_closing_at_once_are_one_change_the_second_waits_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        // The first operator's command, in flight: its row written, not yet committed.
        await using var first = await db.Admin.OpenConnectionAsync(Ct);
        await using var writing = await first.BeginTransactionAsync(Ct);
        await using (var close = new NpgsqlCommand(
            "UPDATE game.game_switch SET open = false, changed_at = clock_timestamp(), changed_by = 'the first operator', note = NULL WHERE game_id = 100",
            first,
            writing))
        {
            Assert.Equal(1, await close.ExecuteNonQueryAsync(Ct));
        }

        var second = switches.SetAsync(TaiXiu, open: false, "the second operator", "mine", Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, first.ProcessID, 1, Ct));
        await writing.CommitAsync(Ct);
        var answered = await second;

        Assert.NotNull(answered);
        Assert.Equal(answered.Value.Before, answered.Value.After);
        Assert.Equal((false, "the first operator", (string?)null), (answered.Value.After.Open, answered.Value.After.ChangedBy, answered.Value.After.Note));
        Assert.Equal(answered.Value.After, await switches.ReadAsync(TaiXiu, Ct));
    }

    /// <summary>
    /// A game is added by its migration and never removed: the runtime role may change the four columns of a row, and
    /// neither insert a row, delete one, nor rename a game.
    /// </summary>
    [Theory]
    [InlineData("INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES (7, true, now(), 'a host')")]
    [InlineData("DELETE FROM game.game_switch WHERE game_id = 100")]
    [InlineData("UPDATE game.game_switch SET game_id = 7 WHERE game_id = 100")]
    [InlineData("TRUNCATE game.game_switch")]
    public async Task The_runtime_role_can_neither_add_a_game_remove_one_nor_rename_one(string statement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand(statement);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    /// <summary>A game without a row opens no round: a new game is closed until its migration says otherwise.</summary>
    [Fact]
    public async Task A_game_without_a_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // The game's crowd settings first: they name its switch (V019), and a switch they name is not deleted.
        await using (var crowd = db.Admin.CreateCommand("DELETE FROM game.crowd_settings WHERE game_id = 100"))
        {
            Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
        }

        await using (var delete = db.Admin.CreateCommand("DELETE FROM game.game_switch WHERE game_id = 100"))
        {
            Assert.Equal(1, await delete.ExecuteNonQueryAsync(Ct));
        }

        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
        Assert.Null(await new GameSwitchStore(db.App).ReadAsync(TaiXiu, Ct));
    }

    // ---- The two commands of the worker (GameCommands) ----

    [Fact]
    public async Task The_switch_command_prints_the_row_before_and_after_in_one_line_and_is_idempotent()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var printed = new Printed(switches);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var first = await GameCommands.SwitchAsync(printed.SetAsync, ["100", "close", "--by", "hung", "--note", "bảo trì 15 phút"], output, errors, Ct);
        var second = await GameCommands.SwitchAsync(printed.SetAsync, ["100", "close", "--note", "again", "--by", "somebody else"], output, errors, Ct);
        var text = Lines(output);
        var lines = text.Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();

        Assert.Equal((GameCommands.Done, GameCommands.Done), (first, second));
        Assert.Empty(Lines(errors));
        // One line a command: the game, whether anything was written, the row before and the row after.
        Assert.Equal(2, lines.Count);
        Assert.Equal(100, (int)lines[0]["game"]!);
        Assert.True((bool)lines[0]["changed"]!);
        Assert.Equal(["open", "changed_at", "changed_by", "note"], lines[0]["before"]!.AsObject().Select(property => property.Key));
        Assert.True((bool)lines[0]["before"]!["open"]!);
        Assert.Equal("migration V012", (string?)lines[0]["before"]!["changed_by"]);
        Assert.False((bool)lines[0]["after"]!["open"]!);
        Assert.Equal("hung", (string?)lines[0]["after"]!["changed_by"]);
        // The note as it was typed, not as escapes: a person reads this line.
        Assert.Contains("""Z","changed_by":"hung","note":"bảo trì 15 phút"},"switch_unknown_to_driver":null,"tell_after_seconds":""", text[0], StringComparison.Ordinal);
        // Just closed, before any round: nobody can tell yet whether the host that drives honours it — a value, and for how long.
        Assert.Equal(["game", "changed", "before", "after", "switch_unknown_to_driver", "tell_after_seconds", "pending"], lines[0].Select(property => property.Key));
        Assert.Equal(TwoSecondsFromTheClose(printed.Statuses[0]), (double)lines[0]["tell_after_seconds"]!);
        Assert.StartsWith(
            "cannot tell yet whether the host that drives game 100 knows the switch: look again after ", (string?)lines[0]["pending"], StringComparison.Ordinal);
        // Asked again: nothing written — the row as the first command left it, before and after.
        Assert.False((bool)lines[1]["changed"]!);
        Assert.Equal(lines[0]["after"]!.ToJsonString(), lines[1]["before"]!.ToJsonString());
        Assert.Equal(lines[0]["after"]!.ToJsonString(), lines[1]["after"]!.ToJsonString());
        var world = new TaiXiuWorld(db);
        Assert.Null(await world.Store.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), TaiXiuWorld.Parameters, Ct));

        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "open", "--by", "hung"], output, errors, Ct));
        var opened = System.Text.Json.Nodes.JsonNode.Parse(Lines(output)[^1])!.AsObject();
        Assert.True((bool)opened["changed"]!);
        Assert.True((bool)opened["after"]!["open"]!);
        Assert.Null(opened["after"]!["note"]);
        // An open game: nothing to know, nothing to wait for, nothing after the two fields.
        Assert.Equal(["game", "changed", "before", "after", "switch_unknown_to_driver", "tell_after_seconds"], opened.Select(property => property.Key));
        Assert.EndsWith(""","switch_unknown_to_driver":false,"tell_after_seconds":null}""", Lines(output)[^1], StringComparison.Ordinal);
        Assert.True((await switches.ReadAsync(TaiXiu, Ct))!.Open);
    }

    [Fact]
    public async Task The_switch_command_refuses_a_game_it_does_not_know_and_changes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await GameCommands.SwitchAsync(new GameSwitchStore(db.App), ["3", "close", "--by", "hung"], output, errors, Ct);

        Assert.Equal(GameCommands.UnknownGame, exit);
        Assert.Empty(Lines(output));
        Assert.Contains("game 3 has no switch", Assert.Single(Lines(errors)), StringComparison.Ordinal);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch WHERE open"));
    }

    [Theory]
    [InlineData("100", "close")]
    [InlineData("100", "shut", "--by", "hung")]
    [InlineData("tai-xiu", "close", "--by", "hung")]
    [InlineData("0", "close", "--by", "hung")]
    [InlineData("100", "close", "--by", " ")]
    [InlineData("100", "close", "--by")]
    [InlineData("100", "close", "--by", "hung", "--by", "other")]
    [InlineData("100", "close", "--by", "hung", "--force", "yes")]
    [InlineData("100")]
    public async Task The_switch_command_given_anything_else_says_how_it_is_used_and_writes_nothing(params string[] arguments)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await GameCommands.SwitchAsync(new GameSwitchStore(db.App), arguments, output, errors, Ct);

        Assert.Equal(GameCommands.CouldNotRun, exit);
        Assert.Empty(Lines(output));
        Assert.Equal(GameCommands.SwitchUsage, Assert.Single(Lines(errors)));
        Assert.Equal("migration V012", (await new GameSwitchStore(db.App).ReadAsync(TaiXiu, Ct))!.ChangedBy);
    }

    /// <summary>
    /// The codes a person, or a script, branches on (review P5.6 round 4, M4-10): none of them is one that something
    /// ELSE on the way returns. 1 is `docker exec`'s own — the container is not running, or does not exist — and what a
    /// process that died returns; 2 is the worker's refusal of a command it does not have (an image of before the
    /// switch); 125 to 127 are Docker's "could not run it"; 128 and above, a signal. "Unknown game" used to be 1: a
    /// worker being recreated read as "this database does not know the game".
    /// </summary>
    [Fact]
    public void The_commands_exit_with_codes_that_are_neither_dockers_nor_the_workers_own()
    {
        Assert.Equal((0, 3, 4), (GameCommands.Done, GameCommands.UnknownGame, GameCommands.CouldNotRun));
        int[] taken = [1, Platform.Infrastructure.Hosting.HostArguments.UnknownCommand, 125, 126, 127];
        Assert.DoesNotContain(GameCommands.UnknownGame, taken);
        Assert.DoesNotContain(GameCommands.CouldNotRun, taken);
        Assert.Equal(2, Platform.Infrastructure.Hosting.HostArguments.UnknownCommand);
    }

    /// <summary>A command that cannot reach the database is never "done": its own code, and no row printed.</summary>
    [Fact]
    public async Task A_command_that_cannot_reach_the_database_exits_as_one_that_could_not_run_and_says_nothing_is_known()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var nowhere = new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Port = 1, Timeout = 1 }.ConnectionString;
        await using var source = NpgsqlDataSource.Create(nowhere);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var switched = await GameCommands.SwitchAsync(new GameSwitchStore(source), ["100", "close", "--by", "hung"], output, errors, Ct);
        var status = await GameCommands.StatusAsync(new GameSwitchStore(source), ["100"], output, errors, Ct);

        Assert.Equal((GameCommands.CouldNotRun, GameCommands.CouldNotRun), (switched, status));
        Assert.Empty(Lines(output));
        var said = Lines(errors);
        Assert.Equal(2, said.Count);
        Assert.StartsWith("game-switch could not run, so the switch of game 100 is NOT known to be closed: ", said[0], StringComparison.Ordinal);
        Assert.StartsWith("game-status could not run, so nothing is known of game 100: ", said[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// One line of JSON: the switch, whose the lease is and for how long, the newest round's status and age — before
    /// the first lease and the first round, with a round taking bets, and once that round is over.
    /// </summary>
    [Fact]
    public async Task The_status_command_prints_one_line_the_switch_the_lease_and_the_newest_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        var printed = new Printed(switches);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(printed.ReadStatusAsync, ["100"], output, errors, Ct));
        var lease = await world.LeaseAsync("host-blue", Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(printed.ReadStatusAsync, ["100"], output, errors, Ct));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.NotNull(await switches.SetAsync(TaiXiu, open: false, "hung", "maintenance", Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(printed.ReadStatusAsync, ["100"], output, errors, Ct));

        var lines = Lines(output).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Empty(Lines(errors));
        // Before anything: the game, its switch, a lease nobody ever took, no round.
        Assert.Equal(100, (int)lines[0]["game"]!);
        Assert.True((bool)lines[0]["switch"]!["open"]!);
        Assert.Equal("migration V012", (string?)lines[0]["switch"]!["changed_by"]);
        Assert.Null(lines[0]["lease"]!["holder_host"]);
        Assert.False((bool)lines[0]["lease"]!["held"]!);
        Assert.Null(lines[0]["lease"]!["held_seconds"]);
        Assert.Null(lines[0]["round"]);
        // A round taking bets, under host-blue's lease.
        Assert.Equal("host-blue", (string?)lines[1]["lease"]!["holder_host"]);
        Assert.Equal(lease.Epoch, (long)lines[1]["lease"]!["epoch"]!);
        Assert.True((bool)lines[1]["lease"]!["held"]!);
        Assert.False((bool)lines[1]["lease"]!["offered"]!);
        Assert.InRange((double)lines[1]["lease"]!["held_seconds"]!, 0, 3_600);
        Assert.InRange((double)lines[1]["lease"]!["expires_in_seconds"]!, 0, 300);
        Assert.Equal(round.Sid, (long)lines[1]["round"]!["sid"]!);
        Assert.Equal("open", (string?)lines[1]["round"]!["status"]);
        Assert.InRange((double)lines[1]["round"]!["closes_in_seconds"]!, 0, 50);
        // Refunded, and the game closed.
        Assert.Equal("voided", (string?)lines[2]["round"]!["status"]);
        Assert.False((bool)lines[2]["switch"]!["open"]!);
        Assert.Equal("hung", (string?)lines[2]["switch"]!["changed_by"]);
        Assert.Equal("maintenance", (string?)lines[2]["switch"]!["note"]);
        // Open, a round opened since the row was written: nothing to know, nothing to wait for.
        Assert.Equal(["game", "at", "switch", "lease", "round", "cadence", "switch_unknown_to_driver", "tell_after_seconds"], lines[1].Select(property => property.Key));
        Assert.False((bool)lines[1]["switch_unknown_to_driver"]!);
        Assert.Null(lines[1]["tell_after_seconds"]);
        // Tài Xỉu's rounds are not the live ones: no rhythm of its own for the probe.
        Assert.Null(lines[1]["cadence"]);
        // Closed this instant: cannot tell yet — not "false".
        Assert.Equal(
            ["game", "at", "switch", "lease", "round", "cadence", "switch_unknown_to_driver", "tell_after_seconds", "pending"], lines[2].Select(property => property.Key));
        Assert.Null(lines[2]["switch_unknown_to_driver"]);
        // The round was refunded before the close: no paying time after a refund, so two seconds from the close.
        Assert.Equal(TwoSecondsFromTheClose(printed.Statuses[2]), (double)lines[2]["tell_after_seconds"]!);
    }

    // ---- A game host that does not know the switch (review P5.6 round 4, M4-2) ----

    /// <summary>
    /// The state the first rollout that carries the switch passes through — and stays in, if it stops half-way: the
    /// table is there, the worker has the commands, and the game host that DRIVES is still the old one, whose statement
    /// that opens a round carries no condition. <c>game-switch close</c> changes the row, answers "changed", exits 0 —
    /// and the rounds go on. The data says it: the switch is closed, and the newest round opened AFTER it was closed.
    /// <c>game-status</c> says so in so many words, and so does <c>game-switch close</c> asked again; both used to
    /// print a closed switch beside a round taking bets and leave the reader to work it out.
    /// </summary>
    [Fact]
    public async Task The_commands_say_when_a_round_opened_after_the_switch_was_closed_that_the_host_driving_does_not_know_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var lease = await world.LeaseAsync("host-blue", Ct);

        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "hung"], output, errors, Ct));
        var round = await OpenAsAHostThatDoesNotKnowTheSwitchAsync(db, world, lease);
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "somebody else"], output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "open", "--by", "hung"], output, errors, Ct));

        var lines = Lines(output).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Empty(Lines(errors));
        var warning = $"round #{round.Sid} opened after the switch was closed: the host that drives game 100 does not know the switch — an older game host, "
            + "a rollout that has not finished: finish the rollout. (A round whose opening was in flight when the switch closed reads the same: "
            + "no round follows that one, and this ends with its schedule.)";
        // The first close could not know: nothing had opened since — and it says "cannot tell yet", not "false".
        Assert.True((bool)lines[0]["changed"]!);
        Assert.Null(lines[0]["switch_unknown_to_driver"]);
        Assert.True(lines[0].ContainsKey("pending"));
        Assert.False(lines[0].ContainsKey("warning"));
        // The status: a closed switch, a round taking bets, and what that means.
        Assert.False((bool)lines[1]["switch"]!["open"]!);
        Assert.Equal("open", (string?)lines[1]["round"]!["status"]);
        Assert.True((bool)lines[1]["switch_unknown_to_driver"]!);
        Assert.Equal(warning, (string?)lines[1]["warning"]);
        Assert.Equal(["game", "at", "switch", "lease", "round", "cadence", "switch_unknown_to_driver", "tell_after_seconds", "warning"], lines[1].Select(property => property.Key));
        Assert.Null(lines[1]["tell_after_seconds"]);
        // Asked to close again: nothing written, and the same warning — in the command's own line.
        Assert.False((bool)lines[2]["changed"]!);
        Assert.True((bool)lines[2]["switch_unknown_to_driver"]!);
        Assert.Equal(warning, (string?)lines[2]["warning"]);
        Assert.Equal(["game", "changed", "before", "after", "switch_unknown_to_driver", "tell_after_seconds", "warning"], lines[2].Select(property => property.Key));
        Assert.Null(lines[2]["tell_after_seconds"]);
        // Opened again: there is nothing left to warn of — a game that is open has no switch to be unknown.
        Assert.False((bool)lines[3]["switch_unknown_to_driver"]!);
        Assert.False(lines[3].ContainsKey("warning") || lines[3].ContainsKey("pending"));
    }

    /// <summary>
    /// The evidence EXPIRES (review P5.6 round 5, D5-1). "The newest round opened after the switch was closed" is a fact
    /// about that ROUND; it says "the host that drives does not know the switch" only while that round is live, or
    /// while a next one could still open by its schedule. Once the round has ended and none followed in its paying time
    /// and a driver's turn, whoever drives HONOURS the switch — and the commands say so:
    /// <list type="bullet">
    /// <item>sequence A — the rollout that brings the switch finishes: the new colour takes the lease, plays the round
    ///   the old one opened to its end, and is refused its own opening;</item>
    /// <item>sequence B — a healthy stack: the round's opening was in flight when the close committed (D4-4), and the
    ///   host that opened it, which knows the switch, plays it to its end and opens no other.</item>
    /// </list>
    /// Both used to read <c>true</c>, with "the game goes on … finish the rollout", for as long as the game stayed
    /// closed: of a driver that knows the switch, a rollout that has finished and a game that stands still.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Once_the_round_opened_after_the_close_has_ended_and_none_followed_the_commands_no_longer_say_the_driver_does_not_know(
        bool anotherHostTakesOver)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var lease = await world.LeaseAsync("host-blue", Ct);
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "hung"], output, errors, Ct));
        // Closed a day ago, as far as the row says: the hours this test moves its round back by stay "after the close".
        await AsOwnerAsync(db, "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 100");
        var round = await OpenAsAHostThatDoesNotKnowTheSwitchAsync(db, world, lease);

        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        if (anotherHostTakesOver)
        {
            Assert.True(await world.Store.OfferLeaseAsync(lease, Ct));
            lease = await world.LeaseAsync("host-green", Ct);
        }

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // The paying time is over (an hour ago) and a driver's turn with it: the host that drives asks, and the switch refuses.
        await AsOwnerAsync(
            db, $"UPDATE game.round SET closed_at = closed_at - interval '30 minutes', settled_at = settled_at - interval '30 minutes' WHERE id = {round.Id}");
        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "somebody else"], output, errors, Ct));

        var lines = Lines(output).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Empty(Lines(errors));
        // While the round was live: it opened after the close, and that is all anybody could know.
        Assert.True((bool)lines[1]["switch_unknown_to_driver"]!);
        Assert.True(lines[1].ContainsKey("warning"));
        // Ended, and none followed within its schedule: the status, and a close asked again, say nothing of the kind.
        foreach (var line in lines[2..])
        {
            Assert.False((bool)line["switch_unknown_to_driver"]!);
            Assert.Null(line["tell_after_seconds"]);
            Assert.False(line.ContainsKey("warning") || line.ContainsKey("pending"));
        }

        Assert.Equal((round.Sid, "settled"), ((long)lines[2]["round"]!["sid"]!, (string?)lines[2]["round"]!["status"]));
        Assert.False((bool)lines[3]["changed"]!);
    }

    /// <summary>
    /// The same expiry for a round that ended REFUNDED (D5-1): a refund is followed by the next opening at once, so the
    /// schedule a driver that ignores the switch would keep is the instant of the refund and a driver's turn. Refunded
    /// half an hour ago, and no round since: honoured.
    /// </summary>
    [Fact]
    public async Task A_round_opened_after_the_close_and_refunded_stops_counting_once_a_drivers_turn_has_passed_with_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var lease = await world.LeaseAsync("host-blue", Ct);
        Assert.NotNull(await switches.SetAsync(TaiXiu, open: false, "hung", null, Ct));
        await AsOwnerAsync(db, "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 100");
        var round = await OpenAsAHostThatDoesNotKnowTheSwitchAsync(db, world, lease);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        await AsOwnerAsync(
            db,
            "UPDATE game.round SET opens_at = opens_at - interval '1 hour', closes_at = closes_at - interval '1 hour', "
            + $"closed_at = closed_at - interval '30 minutes', voided_at = voided_at - interval '30 minutes' WHERE id = {round.Id}");

        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));

        var line = System.Text.Json.Nodes.JsonNode.Parse(Assert.Single(Lines(output)))!.AsObject();
        Assert.Equal("voided", (string?)line["round"]!["status"]);
        Assert.False((bool)line["switch_unknown_to_driver"]!);
        Assert.False(line.ContainsKey("warning") || line.ContainsKey("pending"));
    }

    /// <summary>
    /// The other side of the expiry (D5-1): a host that does NOT know the switch goes on driving, round after round. At
    /// every look — a round taking bets, a round settled inside its paying time, the next one taking bets — the answer
    /// is <c>true</c>, with the warning naming the newest round: it never falls back to <c>false</c> between two rounds
    /// that follow each other on schedule.
    /// </summary>
    [Fact]
    public async Task A_host_that_does_not_know_the_switch_is_told_at_every_look_through_several_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var lease = await world.LeaseAsync("host-blue", Ct);
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "hung"], output, errors, Ct));
        await AsOwnerAsync(db, "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 100");
        var sids = new List<long>();

        for (var i = 0; i < 3; i++)
        {
            var round = await OpenAsAHostThatDoesNotKnowTheSwitchAsync(db, world, lease);
            sids.AddRange([round.Sid, round.Sid, round.Sid]);
            Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
            // Past its close time — and its paying time, an hour ago — and still open: a close that is late. Still live.
            await world.MakeDueAsync(round.Id, Ct);
            Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
            Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
            // Settled, its paying time (fifteen seconds) just begun: the next round is still to come.
            Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        }

        var looks = Lines(output).Skip(1).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Empty(Lines(errors));
        Assert.Equal(sids, looks.Select(look => (long)look["round"]!["sid"]!));
        Assert.Equal(
            ["open", "open", "settled", "open", "open", "settled", "open", "open", "settled"], looks.Select(look => (string?)look["round"]!["status"]));
        Assert.All(looks, look => Assert.True((bool)look["switch_unknown_to_driver"]!));
        Assert.All(looks, look => Assert.StartsWith($"round #{(long)look["round"]!["sid"]!} opened after the switch was closed: ", (string?)look["warning"], StringComparison.Ordinal));
    }

    /// <summary>
    /// "Cannot tell yet" is a VALUE, in both commands (D5-1): a game closed while a round that opened BEFORE the close
    /// is still being played — nothing can say yet whether the host that drives will open another. <c>null</c>, the
    /// seconds after which it can be told (the round's close, its paying time, a driver's turn), and a plain sentence;
    /// no warning. It used to read <c>false</c> — "the driver knows". Once the round has ended and its schedule has
    /// passed with no round after it, the answer is <c>false</c>, and there is nothing left to wait for.
    /// </summary>
    [Fact]
    public async Task A_game_closed_too_recently_to_tell_says_null_and_for_how_long_then_false_once_no_round_followed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var lease = await world.LeaseAsync("host-blue", Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(switches, ["100", "close", "--by", "hung"], output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        // The round's schedule passed an hour ago and the close is ten minutes old, as the rows say — and the round is
        // STILL open (its close is late): no round could have followed it. Still "cannot tell", with nothing left to count.
        await world.MakeDueAsync(round.Id, Ct);
        await AsOwnerAsync(db, "UPDATE game.game_switch SET changed_at = changed_at - interval '10 minutes' WHERE game_id = 100");
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));
        // The round is played to its end — by a host that knows the switch — and its paying time passed half an hour ago.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await AsOwnerAsync(
            db, $"UPDATE game.round SET closed_at = closed_at - interval '30 minutes', settled_at = settled_at - interval '30 minutes' WHERE id = {round.Id}");
        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(switches, ["100"], output, errors, Ct));

        var lines = Lines(output).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Empty(Lines(errors));
        Assert.Equal(("open", 0.0), ((string?)lines[2]["round"]!["status"], (double)lines[2]["tell_after_seconds"]!));
        Assert.True(lines[2].ContainsKey("switch_unknown_to_driver") && lines[2]["switch_unknown_to_driver"] is null);
        lines.RemoveAt(2);
        foreach (var line in lines[..2])
        {
            Assert.True(line.ContainsKey("switch_unknown_to_driver"));
            Assert.Null(line["switch_unknown_to_driver"]);
            // Fifty seconds of betting, fifteen of paying, two for the driver's turn — less what this test has taken.
            var after = (double)line["tell_after_seconds"]!;
            Assert.InRange(after, 67.0 - 20, 67.0);
            Assert.Equal(
                $"cannot tell yet whether the host that drives game 100 knows the switch: look again after {line["tell_after_seconds"]!.ToJsonString()} s",
                (string?)line["pending"]);
            Assert.False(line.ContainsKey("warning"));
        }

        Assert.Equal(["game", "at", "switch", "lease", "round", "cadence", "switch_unknown_to_driver", "tell_after_seconds"], lines[2].Select(property => property.Key));
        Assert.False((bool)lines[2]["switch_unknown_to_driver"]!);
        Assert.Null(lines[2]["tell_after_seconds"]);
    }

    /// <summary>
    /// How long before the status can tell (M4-2). A close that has just been written cannot know whether the host that
    /// drives will honour it; it answers with the seconds after which <c>game-status</c> can: when a host that does not
    /// know the switch would have opened its next round — the newest round's schedule, and two seconds for the
    /// driver's turn. Nothing live: two seconds. A round taking bets: its close time and its paying time. A closed one:
    /// its close and its paying time. An opening has nothing to wait for.
    /// </summary>
    [Fact]
    public async Task Closing_a_game_says_after_how_many_seconds_the_status_can_tell_whether_its_driver_knows_the_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var switches = new GameSwitchStore(db.App);
        var printed = new Printed(switches);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        string[] close = ["100", "close", "--by", "hung"];
        // An hour to the close, a paying time of two hours (the owner writes both below: neither can be mistaken for the
        // other, nor left out) and the driver's turn (2 s); and the two minutes this test may take to get there.
        var (least, most) = (10_802.0 - 120, 10_802.0);

        string[] open = ["100", "open", "--by", "hung"];
        // Before the first round: a host would open one at once.
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, close, output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, open, output, errors, Ct));
        // A round refunded a moment ago: the next one is asked for at once — no paying time after a refund.
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, close, output, errors, Ct));
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, open, output, errors, Ct));
        // A round taking bets, opened now, its close an hour away and its paying time two hours, as the owner writes them.
        var round = await world.OpenAsync(lease, Ct);
        await AsOwnerAsync(db, $"UPDATE game.round SET bet_ms = 3600000, pay_ms = 7200000, closes_at = opens_at + interval '1 hour' WHERE id = {round.Id}");
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, close, output, errors, Ct));
        // Closed — an hour from now, as the owner writes it: the paying time counts from the CLOSE, not from the close time.
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        await AsOwnerAsync(db, $"UPDATE game.round SET closed_at = now() + interval '1 hour' WHERE id = {round.Id}");
        Assert.Equal(GameCommands.Done, await GameCommands.SwitchAsync(printed.SetAsync, close, output, errors, Ct));

        var lines = Lines(output).Select(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(6, lines.Count);
        Assert.Empty(Lines(errors));
        // A driver's turn (two seconds) from the close itself: less what passed between the write and the read.
        Assert.Equal(TwoSecondsFromTheClose(printed.Statuses[0]), (double)lines[0]["tell_after_seconds"]!);
        Assert.True(lines[1].ContainsKey("tell_after_seconds"));
        Assert.Null(lines[1]["tell_after_seconds"]);
        Assert.Equal(TwoSecondsFromTheClose(printed.Statuses[2]), (double)lines[2]["tell_after_seconds"]!);
        Assert.InRange((double)lines[4]["tell_after_seconds"]!, least, most);
        Assert.InRange((double)lines[5]["tell_after_seconds"]!, least, most);
        // Every close here is too young to tell — null, a value of its own; an opening has nothing to tell.
        int[] closes = [0, 2, 4, 5];
        Assert.All(closes, i => Assert.Null(lines[i]["switch_unknown_to_driver"]));
        Assert.All(closes, i => Assert.True(lines[i].ContainsKey("pending") && !lines[i].ContainsKey("warning")));
        Assert.All((int[])[1, 3], i => Assert.False((bool)lines[i]["switch_unknown_to_driver"]!));
    }

    /// <summary>
    /// A round opened as a game host of before V012 opens one: whatever the switch says. The owner lifts the rule for the
    /// length of one opening and puts the row back as the operator left it — who closed it, and when, untouched.
    /// </summary>
    private static async Task<RoundRecord> OpenAsAHostThatDoesNotKnowTheSwitchAsync(TestDatabase db, TaiXiuWorld world, TaiXiuLease lease)
    {
        await AsOwnerAsync(db, "UPDATE game.game_switch SET open = true WHERE game_id = 100");
        var round = await world.OpenAsync(lease, Ct);
        await AsOwnerAsync(db, "UPDATE game.game_switch SET open = false WHERE game_id = 100");
        return round;
    }

    /// <summary>One row rewritten as the database's owner, triggers off: a state no command of the platform makes.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    [Theory]
    [InlineData]
    [InlineData("100", "now")]
    [InlineData("tai-xiu")]
    public async Task The_status_command_given_anything_else_says_how_it_is_used(params string[] arguments)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await GameCommands.StatusAsync(new GameSwitchStore(db.App), arguments, output, errors, Ct);

        Assert.Equal(GameCommands.CouldNotRun, exit);
        Assert.Empty(Lines(output));
        Assert.Equal(GameCommands.StatusUsage, Assert.Single(Lines(errors)));
    }

    [Fact]
    public async Task The_status_command_refuses_a_game_it_does_not_know()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await GameCommands.StatusAsync(new GameSwitchStore(db.App), ["3"], output, errors, Ct);

        Assert.Equal(GameCommands.UnknownGame, exit);
        Assert.Empty(Lines(output));
        Assert.Contains("game 3 has no switch", Assert.Single(Lines(errors)), StringComparison.Ordinal);
    }

    private static List<string> Lines(StringWriter writer) =>
        [.. writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>
    /// What a close with nothing live to wait for prints: the driver's turn (two seconds) less what had passed since the close,
    /// both instants as the database's clock read them for that line, to one decimal. Held to the line's own status, not to a
    /// window: a slow machine moves both sides alike (the window 1.5 … 2.0 it replaces went red on one).
    /// </summary>
    private static double TwoSecondsFromTheClose(GameStatus status)
    {
        Assert.False(status.Switch.Open);
        var since = (status.At - status.Switch.ChangedAt).TotalSeconds;
        Assert.InRange(since, 0, 2);
        Assert.Equal(since, status.SwitchChangedSecondsAgo, 6);
        return Math.Round(2 - since, 1);
    }

    /// <summary>The store, each status it answered kept in order: what each command's line was printed from (GameCommands' test seam).</summary>
    private sealed class Printed(GameSwitchStore switches)
    {
        public List<GameStatus> Statuses { get; } = [];

        public async Task<(GameSwitchRow Before, GameSwitchRow After, GameStatus Status)?> SetAsync(
            short game, bool open, string by, string? note, CancellationToken cancellationToken)
        {
            var rows = await switches.SetAsync(game, open, by, note, cancellationToken);
            if (rows is { } set)
            {
                Statuses.Add(set.Status);
            }

            return rows;
        }

        public async Task<GameStatus?> ReadStatusAsync(short game, CancellationToken cancellationToken)
        {
            var status = await switches.ReadStatusAsync(game, cancellationToken);
            if (status is not null)
            {
                Statuses.Add(status);
            }

            return status;
        }
    }
}
