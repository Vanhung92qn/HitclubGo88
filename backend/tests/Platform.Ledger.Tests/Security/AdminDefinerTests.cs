using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Baccarat;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Qilin;
using Platform.Ledger.Tests.RongHo;
using Platform.Ledger.Tests.Roulette;
using Platform.Ledger.Tests.SunRong;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XocDia;
using Platform.Ledger.Tests.Xeng;
using BaccaratGate = Games.Baccarat.Gate;
using BaccaratWinner = Games.Baccarat.Winner;
using BauCuaAnimal = Games.BauCua.Animal;
using BauCuaDice = Games.BauCua.Dice;
using RongHoCoupKind = Games.RongHo.CoupKind;
using RongHoGate = Games.RongHo.Gate;
using TaiXiuSide = Games.TaiXiu.Side;
using XengGate = Games.Xeng.Gate;
using XengSymbol = Games.Xeng.SymbolKind;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Security;

/// <summary>
/// The admin pages' SECURITY DEFINER functions (V037–V092) belong to NOLOGIN roles of their own since V140 — admin_board_reader
/// for the four reads, jackpot_asker for the two jackpot asks — never to the superuser that migrated them (CLAUDE.md §3.3);
/// Rồng Hổ's board and ask (V102, V103) and Baccarat's board (V152) are made after V140 and given to the same two, and Rồng
/// Hổ's set result (V104) to a third, result_setter.
/// Each runs here as backoffice_app, the one role that may EXECUTE it, over live rounds that make EVERY statement of it run:
/// a grant its owner lacks is "permission denied" only when the statement that needs it runs (Tài Xỉu's lifetime net of a
/// bettor, through report.player_lifetime over every game's rounds; an ask's INSERT once a round takes bets).
/// </summary>
public sealed class AdminDefinerTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_definer_function_of_the_admin_pages_belongs_to_its_nologin_role_that_is_a_member_of_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "admin_ask_baucua_jackpot:jackpot_asker,admin_ask_keno_jackpot:jackpot_asker,admin_ask_qilin_jackpot:jackpot_asker,admin_ask_rongho_jackpot:jackpot_asker,admin_ask_roulette_jackpot:jackpot_asker,admin_ask_sunrong_jackpot:jackpot_asker,admin_ask_taixiu_jackpot:jackpot_asker,admin_ask_xocdia_jackpot:jackpot_asker,"
            + "admin_order_poker_winner:result_setter,admin_set_aviator_crash:result_setter,admin_set_lode_result:result_setter,admin_set_qilin_result:result_setter,admin_set_rongho_result:result_setter,admin_set_sicbo_result:result_setter,admin_set_sunrong_result:result_setter,admin_set_xidach_result:result_setter,"
            + "aviator_admin_day:admin_board_reader,aviator_admin_round:admin_board_reader,aviator_admin_table:admin_board_reader,baccarat_admin_table:admin_board_reader,baucua_admin_table:admin_board_reader,chan_admin_day:admin_board_reader,chan_admin_round:admin_board_reader,chan_admin_table:admin_board_reader,coup_admin_day:admin_board_reader,coup_admin_round:admin_board_reader,coup_admin_table:admin_board_reader,house_fund_admin:admin_board_reader,keno_admin_table:admin_board_reader,live_round_has_real_bettor:admin_board_reader,lode_admin_board:admin_board_reader,lode_admin_exposure:admin_board_reader,"
            + "poker_admin_day:admin_board_reader,poker_admin_table:admin_board_reader,qilin_admin_day:admin_board_reader,qilin_admin_round:admin_board_reader,qilin_admin_table:admin_board_reader,rongho_admin_table:admin_board_reader,roulette_admin_table:admin_board_reader,sicbo_admin_day:admin_board_reader,sicbo_admin_period:admin_board_reader,sicbo_admin_round:admin_board_reader,sicbo_admin_table:admin_board_reader,sunrong_admin_day:admin_board_reader,sunrong_admin_round:admin_board_reader,sunrong_admin_table:admin_board_reader,taixiu_admin_jackpot:admin_board_reader,taixiu_admin_table:admin_board_reader,xeng_admin_table:admin_board_reader,xidach_admin_day:admin_board_reader,xidach_admin_round:admin_board_reader,xidach_admin_table:admin_board_reader,xocdia_admin_table:admin_board_reader",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname, ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.prosecdef
                   AND p.proname IN ('taixiu_admin_table', 'baucua_admin_table', 'xocdia_admin_table', 'live_round_has_real_bettor',
                                     'rongho_admin_table', 'admin_ask_baucua_jackpot', 'admin_ask_xocdia_jackpot',
                                     'admin_ask_rongho_jackpot', 'baccarat_admin_table', 'admin_set_rongho_result',
                                     'admin_set_lode_result', 'lode_admin_board', 'lode_admin_exposure', 'roulette_admin_table', 'admin_ask_roulette_jackpot',
                                     'admin_set_aviator_crash', 'aviator_admin_table', 'keno_admin_table', 'aviator_admin_day', 'aviator_admin_round', 'xeng_admin_table', 'admin_ask_keno_jackpot',
                                     'admin_set_sunrong_result', 'sunrong_admin_table', 'admin_ask_sunrong_jackpot', 'sunrong_admin_day', 'sunrong_admin_round',
                                     'admin_set_qilin_result', 'qilin_admin_table', 'admin_ask_qilin_jackpot', 'qilin_admin_day', 'qilin_admin_round',
                                     'admin_set_sicbo_result', 'sicbo_admin_table', 'sicbo_admin_period', 'sicbo_admin_day', 'sicbo_admin_round',
                                     'admin_set_xidach_result', 'xidach_admin_table', 'xidach_admin_day', 'xidach_admin_round',
                                     'admin_order_poker_winner', 'poker_admin_table', 'poker_admin_day',
                                     'chan_admin_table', 'chan_admin_round', 'chan_admin_day',
                                     'coup_admin_table', 'coup_admin_round', 'coup_admin_day',
                                     'admin_ask_taixiu_jackpot', 'taixiu_admin_jackpot', 'house_fund_admin')
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles
             WHERE rolname IN ('admin_board_reader', 'jackpot_asker', 'result_setter')
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_roles WHERE rolname IN ('admin_board_reader', 'jackpot_asker', 'result_setter')"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_auth_members
             WHERE member IN ('admin_board_reader'::regrole, 'jackpot_asker'::regrole, 'result_setter'::regrole)
                OR roleid IN ('admin_board_reader'::regrole, 'jackpot_asker'::regrole, 'result_setter'::regrole)
            """));
    }

    /// <summary>Tài Xỉu's board over a round with a real bettor: its sides, the bettor with its wallets, lifetime net and IP; and the set-result gate.</summary>
    [Fact]
    public async Task The_tai_xiu_board_and_the_set_result_gate_run_as_the_backoffice_over_a_round_with_a_bettor()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, TaiXiuSide.Tai, 6_000)), Ct);

        var board = await BoardAsync(backoffice, "SELECT game.taixiu_admin_table($1)", TaiXiuClassicGame.GameId);

        Assert.Equal(round.Sid, (long)board["round"]!["sid"]!);
        Assert.Equal(6_000L, (long)board["round"]!["taiStake"]!);
        var bettor = Assert.Single(board["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 94_000L, 0L), ((long)bettor["id"]!, (long)bettor["balance"]!, (long)bettor["pnl"]!));

        // Lab (V043): nothing blocks set-result — the gate runs, and answers no.
        Assert.Equal(false, await ScalarAsync<bool?>(backoffice, "SELECT game.live_round_has_real_bettor($1)", TaiXiuClassicGame.GameId));
    }

    /// <summary>
    /// Tài Xỉu's jackpot ask and pool board (V577) as the backoffice over the round taking bets: a gate that is no side refused; the
    /// ask refused while a set result waits, written once it is cleared — on the round's session —, a second refused by the arbiter;
    /// the board shows the pool and the ask; the ask refused once no round takes bets for one more second.
    /// </summary>
    [Fact]
    public async Task The_tai_xiu_jackpot_ask_and_its_board_run_as_the_backoffice_over_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        static string Refused(int gate) => $"SELECT game.admin_ask_taixiu_jackpot($1, {gate}::smallint, 'owner', NULL) ->> 'refused'";

        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(3), TaiXiuClassicGame.GameId));
        await db.ScalarAsync<int>("WITH s AS (INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES (100, 1, 2, 3, 'admin:owner') RETURNING 1) SELECT count(*)::int FROM s");
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, Refused(1), TaiXiuClassicGame.GameId));
        Assert.Equal(1, await db.ScalarAsync<int>("WITH s AS (UPDATE game.taixiu_result_override SET status = 3 WHERE game_id = 100 AND status = 1 RETURNING 1) SELECT count(*)::int FROM s"));

        var asked = JsonNode.Parse((await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_taixiu_jackpot($1, 2::smallint, 'owner', 'thử')::text", TaiXiuClassicGame.GameId))!)!;
        Assert.Equal(round.Sid, (long)asked["gn"]!);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, Refused(1), TaiXiuClassicGame.GameId));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT round_id FROM game.jackpot_pop WHERE id = {(long)asked["id"]!} AND status = 1 AND gate = 2"));

        var board = await BoardAsync(backoffice, "SELECT game.taixiu_admin_jackpot($1)", TaiXiuClassicGame.GameId);
        Assert.Equal(await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 100"), (long)board["amount"]!);
        var ask = Assert.Single(board["asks"]!.AsArray())!;
        Assert.Equal(((long)asked["id"]!, 2, 1, "thử", 0L), ((long)ask["id"]!, (int)ask["gate"]!, (int)ask["status"]!, (string)ask["note"]!, (long)ask["shares"]!));

        await world.CloseInAsync(round.Id, TimeSpan.FromMilliseconds(500), Ct);
        Assert.Equal("closed", await ScalarAsync<string>(backoffice, Refused(1), TaiXiuClassicGame.GameId));
    }

    /// <summary>Bầu Cua's board over the round taking bets, and the jackpot's ask of it: one ask written, a second refused by the arbiter.</summary>
    [Fact]
    public async Task The_bau_cua_board_and_its_jackpot_ask_run_as_the_backoffice_over_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, new BauCuaDice(BauCuaAnimal.Deer, BauCuaAnimal.Deer, BauCuaAnimal.Fish), Ct);

        var board = await BoardAsync(backoffice, "SELECT game.baucua_admin_table($1)", BauCuaWorld.GameId);
        Assert.Equal(round.Gn, (long)board["round"]!["gn"]!);

        var asked = await ScalarAsync<long?>(backoffice, "SELECT game.admin_ask_baucua_jackpot($1, 4::smallint, 'owner', 'thử')", BauCuaWorld.GameId);
        Assert.NotNull(asked);
        Assert.Null(await ScalarAsync<long?>(backoffice, "SELECT game.admin_ask_baucua_jackpot($1, 3::smallint, 'owner', NULL)", BauCuaWorld.GameId));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT round_id FROM game.jackpot_pop WHERE id = {asked} AND status = 1"));
    }

    /// <summary>Xóc Đĩa's board of Hoàng Kim Long over the round taking bets, and the jackpot's ask of it.</summary>
    [Fact]
    public async Task The_xoc_dia_board_and_its_jackpot_ask_run_as_the_backoffice_over_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);

        var board = await BoardAsync(backoffice, $"SELECT game.xocdia_admin_table($1, {XocDiaWorld.HoangKimLong}::smallint)", XocDiaWorld.GameId);
        Assert.Equal(round.Gn, (long)board["round"]!["gn"]!);

        var asked = await ScalarAsync<long?>(
            backoffice, $"SELECT game.admin_ask_xocdia_jackpot($1, {XocDiaWorld.HoangKimLong}::smallint, 0::smallint, 'owner', NULL)", XocDiaWorld.GameId);
        Assert.NotNull(asked);
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT round_id FROM game.jackpot_pop WHERE id = {asked} AND status = 1"));
    }

    /// <summary>
    /// Rồng Hổ's set result, board and jackpot ask over the round taking bets, as the backoffice (V104, V270): the set written for
    /// the round; the board with a wallet's stake on a gate and its count, the result waiting to be laid, the jackpot; the ask
    /// refused on any side while the result is set — with its reason; the wallet's gate no longer refuses it (the jackpot's
    /// version 2: the wallet shares the pop) —, then, the result cleared, written on the wallet's own gate, and a second refused
    /// by the arbiter; a set is then refused, the ask standing.
    /// </summary>
    [Fact]
    public async Task The_rong_ho_set_result_board_and_jackpot_ask_run_as_the_backoffice_over_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, RongHoWorld.Deal("ks", "9h"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(player, 1, (RongHoGate.Tiger, 6_000)));

        var set = JsonNode.Parse((await ScalarAsync<string>(
            backoffice, $"SELECT game.admin_set_rongho_result($1, {(short)RongHoCoupKind.Tie}::smallint, NULL, NULL, 'admin:owner', NULL)::text", RongHoWorld.GameId))!)!;
        Assert.Equal(round.Gn, (long)set["gn"]!);
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT round_id FROM game.rongho_result_override WHERE id = {(long)set["id"]!} AND status = 1"));

        var board = await BoardAsync(backoffice, "SELECT game.rongho_admin_table($1)", RongHoWorld.GameId);
        Assert.Equal(round.Gn, (long)board["round"]!["gn"]!);
        var gate = Assert.Single(board["gates"]!.AsArray())!;
        Assert.Equal((6_000L, 1L), ((long)gate["stake"]!, (long)gate["players"]!));
        Assert.Equal((int)RongHoCoupKind.Tie, (int)board["pending"]!["coupKind"]!);
        Assert.Equal((int)RongHoCoupKind.Tie, (int)board["lever"]!["result"]!["coupKind"]!);
        Assert.Equal(50_000_000L, (long)board["jackpot"]!["pot"]!);

        Assert.Equal("forced", await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_rongho_jackpot($1, 2::smallint, 'owner', NULL) ->> 'refused'", RongHoWorld.GameId));
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_rongho_jackpot($1, 1::smallint, 'owner', NULL) ->> 'refused'", RongHoWorld.GameId));
        await using (var clear = backoffice.CreateCommand("UPDATE game.rongho_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = 507 AND status = 1"))
        {
            Assert.Equal(1, await clear.ExecuteNonQueryAsync(Ct));
        }

        var asked = long.Parse((await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_rongho_jackpot($1, 2::smallint, 'owner', 'thử') ->> 'id'", RongHoWorld.GameId))!, CultureInfo.InvariantCulture);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_rongho_jackpot($1, 3::smallint, 'owner', NULL) ->> 'refused'", RongHoWorld.GameId));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT round_id FROM game.jackpot_pop WHERE id = {asked} AND status = 1"));
        Assert.Equal("popping", await ScalarAsync<string>(
            backoffice, "SELECT game.admin_set_rongho_result($1, 0::smallint, NULL, NULL, 'admin:owner', NULL) ->> 'refused'", RongHoWorld.GameId));
        Assert.Equal((int)RongHoGate.Tiger, (int)(await BoardAsync(backoffice, "SELECT game.rongho_admin_table($1)", RongHoWorld.GameId))["lever"]!["pop"]!["gate"]!);
    }

    /// <summary>
    /// Rồng Hổ's board shows who plays (V105), read as the backoffice: a real player on two gates with its username, label,
    /// balance, IP and stakes while the round takes bets; once settled the round stays on the board, its cards shown, with what
    /// it returned the player and the player's lifetime net — every statement of the bettors' block run over a live player.
    /// </summary>
    [Fact]
    public async Task The_rong_ho_board_shows_the_rounds_real_players_while_betting_and_once_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, RongHoWorld.Deal("ks", "9h"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(player, 1, (RongHoGate.Tiger, 6_000), (RongHoGate.TigerRed, 2_000)));
        var username = await db.ScalarAsync<string>($"SELECT username FROM identity.player WHERE id = {player.Id}");

        var betting = Assert.Single((await BoardAsync(backoffice, "SELECT game.rongho_admin_table($1)", RongHoWorld.GameId))["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, username, 8_000L, 92_000L), ((long)betting["id"]!, (string)betting["username"]!, (long)betting["stake"]!, (long)betting["balance"]!));
        Assert.Equal("[{\"gate\":2,\"stake\":6000},{\"gate\":7,\"stake\":2000}]", betting["gates"]!.ToJsonString());
        Assert.Null(betting["returned"]);
        Assert.Null(betting["jackpot"]);

        // K♠ against 9♥: the Dragon wins, both of the player's gates lose.
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var board = await BoardAsync(backoffice, "SELECT game.rongho_admin_table($1)", RongHoWorld.GameId);
        Assert.Equal((round.Gn, 3), ((long)board["round"]!["gn"]!, (int)board["round"]!["status"]!));
        Assert.Equal((int)RongHoWorld.Deal("ks", "9h").DragonCard.Kind, (int)board["round"]!["dragonCard"]!);
        var settled = Assert.Single(board["bettors"]!.AsArray())!;
        Assert.Equal((0L, 92_000L, -8_000L), ((long)settled["returned"]!, (long)settled["balance"]!, (long)settled["pnl"]!));
    }

    /// <summary>
    /// Aviator's crash lever and board as the backoffice runs them over every part of a round (V202): an order taking the round's lock, the board
    /// with a wallet's bet and the order, no crash before the flight; the crash in flight, moved, and the settled round in the history, steered.
    /// </summary>
    [Fact]
    public async Task The_aviator_crash_lever_and_board_run_as_the_backoffice_over_a_whole_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 6_000, 150), Ct)).Refusal);

        Assert.Equal("ground", await ScalarAsync<string>(backoffice, "SELECT game.admin_set_aviator_crash($1, 300, 19000, 'admin:owner', NULL) ->> 'phase'", AviatorWorld.GameId));

        var open = await BoardAsync(backoffice, "SELECT game.aviator_admin_table($1)", AviatorWorld.GameId);
        Assert.Equal(round.Gn, (long)open["round"]!["gn"]!);
        Assert.Null(open["round"]!["crashRate"]);
        var bet = Assert.Single(open["bets"]!.AsArray())!;
        Assert.Equal((6_000L, 150), ((long)bet["stake"]!, (int)bet["autoRate"]!));
        Assert.Equal(300, (int)open["pending"]!["crashRate"]!);

        await world.LiftAsync(lease, round.Id, 500, cancellationToken: Ct);
        Assert.Equal(300, (int)(await BoardAsync(backoffice, "SELECT game.aviator_admin_table($1)", AviatorWorld.GameId))["round"]!["crashRate"]!);

        Assert.Equal("flight", await ScalarAsync<string>(backoffice, $"SELECT game.admin_set_aviator_crash($1, 400, {SunPhungRules.Curve.MsOf(400)}, 'admin:owner', NULL) ->> 'phase'", AviatorWorld.GameId));

        var moved = await BoardAsync(backoffice, "SELECT game.aviator_admin_table($1)", AviatorWorld.GameId);
        Assert.Equal(400, (int)moved["round"]!["crashRate"]!);
        Assert.Equal((2, 300), ((int)moved["lever"]!["kind"]!, (int)moved["lever"]!["fromRate"]!));
        Assert.Equal(2, moved["log"]!.AsArray().Count);

        await world.CrashAsync(lease, round.Id, Ct);
        var settled = Assert.Single((await BoardAsync(backoffice, "SELECT game.aviator_admin_table($1)", AviatorWorld.GameId))["history"]!.AsArray())!;
        Assert.Equal((400, 6_000L, 9_000L, true), ((int)settled["crashRate"]!, (long)settled["stake"]!, (long)settled["won"]!, (bool)settled["steered"]!));
    }

    /// <summary>
    /// Sun Rồng's set result and board (V232) as the backoffice runs them over a whole round: a colour set for the round taking bets,
    /// the board showing its real money and bettor, the order waiting and 🔴 no turn while bets are taken (V230 holds none); closed on
    /// the colour set, the order applied with the colour the wheel had drawn; settled, the round first in the history, marked by its
    /// source; and the admin's clear of an order that waits.
    /// </summary>
    [Fact]
    public async Task The_sun_rong_set_result_and_board_run_as_the_backoffice_over_a_whole_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Games.SunRong.Gem.Purple, 6_000)), Ct)).Taken);

        var set = JsonNode.Parse((await ScalarAsync<string>(
            backoffice, "SELECT game.admin_set_sunrong_result($1, 4::smallint, 'admin:owner', NULL)::text", SunRongWorld.GameId))!)!;
        Assert.Equal(round.Gn, (long)set["gn"]!);

        var open = await BoardAsync(backoffice, "SELECT game.sunrong_admin_table($1)", SunRongWorld.GameId);
        Assert.Equal((round.Gn, 1), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["segment"]);
        Assert.Null(open["round"]!["gem"]);
        var bettor = Assert.Single(open["players"]!.AsArray())!;
        Assert.Equal((player.Id, 6_000L), ((long)bettor["id"]!, (long)bettor["stake"]!));
        var colour = Assert.Single(bettor["gates"]!.AsArray())!;
        Assert.Equal((4, 6_000L), ((int)colour["gem"]!, (long)colour["stake"]!));
        Assert.Equal((4, 6_000L), ((int)open["gates"]![0]!["gem"]!, (long)open["gates"]![0]!["stake"]!));
        Assert.Equal(4, (int)open["pending"]!["gem"]!);

        await world.CloseAsync(lease, round.Id, SunRongWorld.On(Games.SunRong.Gem.White), Ct);
        var closed = await BoardAsync(backoffice, "SELECT game.sunrong_admin_table($1)", SunRongWorld.GameId);
        Assert.Equal((4, 2), ((int)closed["round"]!["gem"]!, (int)closed["round"]!["source"]!));
        Assert.Equal((1, 2, 7), ((int)closed["lever"]!["kind"]!, (int)closed["lever"]!["status"]!, (int)closed["lever"]!["fromGem"]!));
        Assert.Null(closed["pending"]);

        await world.ShiftAsync(round.Id, Games.SunRong.RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = Assert.Single((await BoardAsync(backoffice, "SELECT game.sunrong_admin_table($1)", SunRongWorld.GameId))["history"]!.AsArray())!;
        Assert.Equal((round.Gn, 4, 2, 6_000L, 72_000L), ((long)settled["gn"]!, (int)settled["gem"]!, (int)settled["source"]!, (long)settled["stake"]!, (long)settled["returned"]!));

        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Result, Ct);
        await world.OpenAsync(lease, Ct);
        await ScalarAsync<string>(backoffice, "SELECT game.admin_set_sunrong_result($1, 1::smallint, 'admin:owner', NULL)::text", SunRongWorld.GameId);
        await using (var clear = backoffice.CreateCommand("UPDATE game.sunrong_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = 501 AND status = 1"))
        {
            Assert.Equal(1, await clear.ExecuteNonQueryAsync(Ct));
        }

        Assert.Null((await BoardAsync(backoffice, "SELECT game.sunrong_admin_table($1)", SunRongWorld.GameId))["pending"]);
    }

    /// <summary>
    /// Kỳ Lân's set result and board (V292) as the backoffice runs them over a whole round: a tile set for the round taking bets, the
    /// board showing its real money and bettor, where the round starts, the order waiting and 🔴 no throw while bets are taken (V290
    /// holds none); closed on the tile set, the order applied with the tile the dice had drawn; settled, the round first in the history,
    /// marked by its source; the next round starting where it stopped; and the admin's clear of an order that waits.
    /// </summary>
    [Fact]
    public async Task The_qilin_set_result_and_board_run_as_the_backoffice_over_a_whole_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Games.Qilin.Gate.Blue, 6_000)), Ct)).Taken);

        var set = JsonNode.Parse((await ScalarAsync<string>(
            backoffice, "SELECT game.admin_set_qilin_result($1, 10::smallint, false, 'admin:owner', NULL)::text", QilinWorld.GameId))!)!;
        Assert.Equal(round.Gn, (long)set["gn"]!);

        var open = await BoardAsync(backoffice, "SELECT game.qilin_admin_table($1)", QilinWorld.GameId);
        Assert.Equal((round.Gn, 1, 1), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!, (int)open["round"]!["start"]!));
        Assert.Null(open["round"]!["end"]);
        Assert.Null(open["round"]!["d1"]);
        Assert.Null(open["round"]!["gem1"]);
        var bettor = Assert.Single(open["players"]!.AsArray())!;
        Assert.Equal((player.Id, 6_000L), ((long)bettor["id"]!, (long)bettor["stake"]!));
        var gate = Assert.Single(bettor["gates"]!.AsArray())!;
        Assert.Equal((6, 6_000L), ((int)gate["gate"]!, (long)gate["stake"]!));
        Assert.Equal((6, 6_000L), ((int)open["gates"]![0]!["gate"]!, (long)open["gates"]![0]!["stake"]!));
        Assert.Equal((10, false), ((int)open["pending"]!["tile"]!, (bool)open["pending"]!["triple"]!));

        await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 12), Ct);
        var closed = await BoardAsync(backoffice, "SELECT game.qilin_admin_table($1)", QilinWorld.GameId);
        Assert.Equal((10, 2), ((int)closed["round"]!["end"]!, (int)closed["round"]!["source"]!));
        Assert.Equal((1, 2, 12), ((int)closed["lever"]!["kind"]!, (int)closed["lever"]!["status"]!, (int)closed["lever"]!["fromTile"]!));
        Assert.Null(closed["pending"]);

        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = Assert.Single((await BoardAsync(backoffice, "SELECT game.qilin_admin_table($1)", QilinWorld.GameId))["history"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, 1, 10, 2, 6_000L, 18_000L),
            ((long)settled["gn"]!, (int)settled["start"]!, (int)settled["end"]!, (int)settled["source"]!, (long)settled["stake"]!, (long)settled["returned"]!));

        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Rest, Ct);
        Assert.Equal(10, (await world.OpenAsync(lease, Ct)).StartPosition);
        await ScalarAsync<string>(backoffice, "SELECT game.admin_set_qilin_result($1, 14::smallint, false, 'admin:owner', NULL)::text", QilinWorld.GameId);
        await using (var clear = backoffice.CreateCommand("UPDATE game.qilin_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = 508 AND status = 1"))
        {
            Assert.Equal(1, await clear.ExecuteNonQueryAsync(Ct));
        }

        Assert.Null((await BoardAsync(backoffice, "SELECT game.qilin_admin_table($1)", QilinWorld.GameId))["pending"]);
    }

    /// <summary>
    /// Baccarat's board (V152) as the backoffice reads it, over a round taking bets: its gates, its real bettor with its gates,
    /// wallets, lifetime net and IP, the pending set result — and 🔴 no card while the bets are open (CLAUDE.md rule 17: the
    /// coup dealt at the opening may still be steered at the close). Closed by the set result and settled: its cards, of the
    /// class asked, the round marked steered, the bettor's return and net, the round first in the history the roads are drawn
    /// from, nothing pending.
    /// </summary>
    [Fact]
    public async Task The_baccarat_board_runs_as_the_backoffice_and_shows_a_rounds_cards_only_once_its_bets_are_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BaccaratWorld.CreateAsync(db, Ct, BaccaratWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // A Player natural 9 against the Banker's 5, no pair: what the close is asked to steer away from.
        var round = await world.BettingAsync(lease, BaccaratWorld.Deal("9h Kc", "2s 3d"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(player, 1, (BaccaratGate.Player, 6_000), (BaccaratGate.Tie, 1_000)));
        await world.SetResultAsync(BaccaratWinner.Banker, playerPair: false, bankerPair: true);

        var open = await BoardAsync(backoffice, "SELECT game.baccarat_admin_table($1)", BaccaratWorld.GameId);
        Assert.Equal((round.Gn, 1), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["playerCards"]);
        Assert.Null(open["round"]!["bankerCards"]);
        Assert.Equal(
            "1:6000:1,3:1000:1",
            string.Join(',', open["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}:{(long)gate["players"]!}")));
        var bettor = Assert.Single(open["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 7_000L, 93_000L, 0L), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["balance"]!, (long)bettor["pnl"]!));
        Assert.Null(bettor["returned"]);
        Assert.Equal("1:6000,3:1000", string.Join(',', bettor["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}")));
        Assert.Equal(((int)BaccaratWinner.Banker, false, true), ((int)open["pending"]!["winner"]!, (bool)open["pending"]!["playerPair"]!, (bool)open["pending"]!["bankerPair"]!));
        Assert.Empty(open["history"]!.AsArray());

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var settled = await BoardAsync(backoffice, "SELECT game.baccarat_admin_table($1)", BaccaratWorld.GameId);
        var shown = settled["round"]!;
        Assert.Equal((round.Gn, 3, true), ((long)shown["gn"]!, (int)shown["status"]!, (bool)shown["steered"]!));
        var coup = new Games.Baccarat.Coup(
            [.. shown["playerCards"]!.AsArray().Select(card => new Games.Baccarat.Card((int)card!))],
            [.. shown["bankerCards"]!.AsArray().Select(card => new Games.Baccarat.Card((int)card!))]);
        Assert.Equal(new Games.Baccarat.OutcomeClass(BaccaratWinner.Banker, false, true), Games.Baccarat.OutcomeClass.Of(coup));
        Assert.Null(settled["pending"]);
        var paid = Assert.Single(settled["bettors"]!.AsArray())!;
        Assert.Equal((0L, 93_000L, -7_000L), ((long)paid["returned"]!, (long)paid["balance"]!, (long)paid["pnl"]!));
        var first = settled["history"]!.AsArray()[0]!;
        Assert.Equal((round.Gn, true), ((long)first["gn"]!, (bool)first["steered"]!));
        Assert.Equal(shown["playerCards"]!.ToJsonString(), first["playerCards"]!.ToJsonString());
    }

    /// <summary>
    /// 🔴 The number does not reach the board until the bets are closed; a cancelled bet is off the money and off the players' gates, its amount named apart. As the backoffice: the definer's
    /// grants are all it reads with (report.player_lifetime over every game's rounds included).
    /// </summary>
    [Fact]
    public async Task The_roulette_board_runs_as_the_backoffice_and_shows_a_rounds_number_only_once_its_bets_are_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Black, 3_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (RouletteWorld.Red, 6_000), (18, 1_000)));
        await world.SetResultAsync(17);

        var open = await BoardAsync(backoffice, "SELECT game.roulette_admin_table($1)", RouletteWorld.GameId);
        Assert.Equal((round.Gn, 1), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["result"]);
        Assert.Equal(1L, (long)open["round"]!["players"]!);
        // Black, cancelled: on the board at 0, with nobody on it.
        Assert.Equal(
            "18:1000:1,155:6000:1,156:0:0",
            string.Join(',', open["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}:{(long)gate["players"]!}")));
        var bettor = Assert.Single(open["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 7_000L, 3_000L, 93_000L), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["cancelled"]!, (long)bettor["balance"]!));
        Assert.Equal("18:1000,155:6000", string.Join(',', bettor["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}")));
        Assert.Equal(17, (int)open["pending"]!["number"]!);
        Assert.Empty(open["history"]!.AsArray());

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(17, close.Result);
        var locked = await BoardAsync(backoffice, "SELECT game.roulette_admin_table($1)", RouletteWorld.GameId);
        Assert.Equal((17, true), ((int)locked["round"]!["result"]!, (bool)locked["round"]!["steered"]!));
        Assert.Null(locked["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(backoffice, "SELECT game.roulette_admin_table($1)", RouletteWorld.GameId);
        var paid = Assert.Single(settled["bettors"]!.AsArray())!;
        Assert.Equal(36_000L, (long)paid["returned"]!);
        Assert.Equal(29_000L, (long)paid["pnl"]!);
        var first = settled["history"]!.AsArray()[0]!;
        Assert.Equal((round.Gn, 17, true), ((long)first["gn"]!, (int)first["number"]!, (bool)first["steered"]!));
    }

    /// <summary>
    /// 🔴 Xèng's result does not reach the board until the bets are closed; a lever's result is marked; the payout and the lifetime net once settled. As the backoffice: the
    /// definer's grants are all it reads with (report.player_lifetime over every game's rounds included).
    /// </summary>
    [Fact]
    public async Task The_xeng_board_runs_as_the_backoffice_and_shows_a_rounds_result_only_once_its_bets_are_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c1", (XengGate.Big, 6_000), (XengGate.Bar, 1_000)));
        await world.SetResultAsync(9, XengSymbol.BarX100);

        var open = await BoardAsync(backoffice, "SELECT game.xeng_admin_table($1)", XengWorld.GameId);
        Assert.Equal((round.Gn, 1, 1L), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!, (long)open["round"]!["players"]!));
        Assert.Null(open["round"]!["score"]);
        Assert.Null(open["round"]!["cells"]);
        Assert.Equal("1:6000:1,8:1000:1", string.Join(',', open["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}:{(long)gate["players"]!}")));
        var bettor = Assert.Single(open["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 7_000L, 93_000L), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["balance"]!));
        Assert.Null(bettor["returned"]);
        Assert.Equal("1:6000,8:1000", string.Join(',', bettor["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}")));
        Assert.Equal((9, 11, 0), ((int)open["pending"]!["score"]!, (int)open["pending"]!["stopSymbol"]!, open["pending"]!["luckySymbols"]!.AsArray().Count));
        Assert.Empty(open["history"]!.AsArray());

        await world.CloseAsync(lease, round.Id, Ct);
        var locked = await BoardAsync(backoffice, "SELECT game.xeng_admin_table($1)", XengWorld.GameId);
        var cell = XengWorld.CellOf(XengSymbol.BarX100);
        Assert.Equal((9, $"[{cell}]", true), ((int)locked["round"]!["score"]!, locked["round"]!["cells"]!.ToJsonString(), (bool)locked["round"]!["steered"]!));
        Assert.Null(locked["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(backoffice, "SELECT game.xeng_admin_table($1)", XengWorld.GameId);
        var paid = Assert.Single(settled["bettors"]!.AsArray())!;
        // Tài 6,000 x 2 and BAR 1,000 x 100.
        Assert.Equal((112_000L, 105_000L, 205_000L), ((long)paid["returned"]!, (long)paid["pnl"]!, (long)paid["balance"]!));
        var first = settled["history"]!.AsArray()[0]!;
        Assert.Equal((round.Gn, 9, $"[{cell}]", true), ((long)first["gn"]!, (int)first["score"]!, first["cells"]!.ToJsonString(), (bool)first["steered"]!));
    }

    private static async Task<JsonNode> BoardAsync(NpgsqlDataSource backoffice, string sql, short gameId) =>
        JsonNode.Parse(await ScalarAsync<string>(backoffice, sql, gameId) ?? throw new InvalidOperationException($"{sql} returned NULL."))!;

    /// <summary>One value of <paramref name="sql"/> run as the backoffice, its $1 the game; NULL is null.</summary>
    private static async Task<T?> ScalarAsync<T>(NpgsqlDataSource source, string sql, short gameId)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteScalarAsync(Ct) is T value ? value : default;
    }
}
