using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// What V750 declares must hold for Bát Môn's rounds whatever the code does (docs/cong/go88/HOP-DONG-BAT-MON.md §8), checked on real
/// PostgreSQL through the RUNTIME role (platform_app), as the hosts write: the game brought in closed with its own escrow kind and its pool,
/// one live round, a result and X2 cells of one cell per wheel written by the close alone and never after, the jackpot's pattern only on a
/// round whose ask popped, bets and positions only while the round is open, a bet of one gate taken once under its request. Rounds are
/// opened by SQL here, so the tests stand apart from the store's code.
/// </summary>
public sealed class BatMonSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 5001;

    // Wheel 0 on gate 1, wheel 1 on gate 2, wheel 2 on gate 3, wheel 3 on gate 4.
    private const string Result = "ARRAY[1,10,19,28]::smallint[]";

    private const string Bonus = "ARRAY[7,8,16,31]::smallint[]";

    // The jackpot's pattern on gate 3.
    private const string Pattern = "ARRAY[3,11,19,27]::smallint[]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_its_own_escrow_kind_and_its_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("bat_mon_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 77"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 77"));
        Assert.Equal(
            "50000000/50000000/100/",
            await db.ScalarAsync<string>($"SELECT amount || '/' || seed || '/' || contribution_bps || '/' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    [Fact]
    public async Task One_round_is_live_at_a_time_and_a_number_once_used_is_never_used_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 2));
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 5, closed_at = now() WHERE id = {round}");
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 4, voided_at = now() WHERE id = {round}");

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 1));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 0));
        await OpenAsync(db, counter: 2);
    }

    [Fact]
    public async Task An_open_round_has_no_draw_and_the_close_writes_one_cell_of_each_wheel_for_the_result_and_the_X2()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        string Close(string result, string bonus) =>
            $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {result}, bonus = {bonus} WHERE id = {round}";

        // Not a transition: an open round gets no draw by itself; a close without both is none.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.batmon_round SET bonus = {Bonus} WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {Result} WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.batmon_round SET status = 2, closed_at = now(), bonus = {Bonus} WHERE id = {round}");
        foreach (var wrong in new[]
                 {
                     "ARRAY[1,10,19]::smallint[]", "ARRAY[1,10,19,28,30]::smallint[]", "ARRAY[10,1,19,28]::smallint[]",
                     "ARRAY[1,10,19,NULL]::smallint[]", "ARRAY[-1,10,19,28]::smallint[]", "ARRAY[1,10,19,32]::smallint[]",
                     "'[0:3]={1,10,19,28}'::smallint[]", "ARRAY[[1,10],[19,28]]::smallint[]",
                 })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(wrong, Bonus));
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(Result, wrong));
        }

        // Frozen to be refunded, it never had a draw: only the close writes one (the trigger answers before the CHECK would).
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 5, closed_at = now(), result = {Result}, bonus = {Bonus} WHERE id = {round}");

        await ExecuteAsync(db, Close(Result, Bonus));
        Assert.Equal("{1,10,19,28}/{7,8,16,31}", await db.ScalarAsync<string>($"SELECT result::text || '/' || bonus::text FROM game.batmon_round WHERE id = {round}"));
    }

    [Fact]
    public async Task The_draw_number_and_schedule_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {Result}, bonus = {Bonus} WHERE id = {round}");
        const string other = "ARRAY[0,8,16,25]::smallint[]";

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.batmon_round SET bonus = {other} WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 3, settled_at = now(), result = {other} WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 3, settled_at = now(), bonus = {other} WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 3, settled_at = now(), steered = true WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '5 s' WHERE id = {round}");
        // The schedule's start and the number are not even the runtime role's to write.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.batmon_round SET settles_at = settles_at + interval '1 s' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.batmon_round SET counter = 2 WHERE id = {round}");
        // Settled once, it moves no more.
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.batmon_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.batmon_round SET status = 4, settled_at = NULL, voided_at = now() WHERE id = {round}");
    }

    /// <summary>
    /// 🔴 The pattern pays every bet on its gate five times or more: the runtime role lays it only on a round whose ask popped in the close's
    /// own transaction, and a popped ask's round closes on nothing else; a lever's mark never goes with it.
    /// </summary>
    [Fact]
    public async Task The_jackpot_pattern_closes_a_round_exactly_when_its_ask_popped()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        string Close(string result, bool jackpot, string more = "") =>
            $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {result}, bonus = {Bonus}, jackpot = {jackpot}{more} WHERE id = {round}";

        // No ask: the pattern is refused marked or not, and no round is marked popping.
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(Pattern, jackpot: false));
        await AssertRefusedAsync(db, "GAM02", Close(Pattern, jackpot: true));
        await AssertRefusedAsync(db, "GAM02", Close(Result, jackpot: true));
        // An ask still waiting is no pop.
        var ask = await AskAsync(db, round);
        await AssertRefusedAsync(db, "GAM02", Close(Pattern, jackpot: true));

        await AdminAsync(db, $"UPDATE game.jackpot_pop SET status = 2, decided_at = now(), amount = 50000000, results = {Pattern} WHERE id = {ask}");
        // Popped: the round cannot close on anything else, nor as steered, nor rest more than a minute longer.
        await AssertRefusedAsync(db, "GAM02", Close(Result, jackpot: false));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(Result, jackpot: true));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(Pattern, jackpot: true, ", steered = true"));
        await AssertRefusedAsync(db, "GAM02", Close(Pattern, jackpot: true, ", ends_at = ends_at + interval '61 s'"));
        await ExecuteAsync(db, Close(Pattern, jackpot: true, ", ends_at = ends_at + interval '5 s'"));
        Assert.Equal(48.0, await db.ScalarAsync<double>($"SELECT extract(epoch FROM ends_at - opens_at)::float8 FROM game.batmon_round WHERE id = {round}"));
    }

    [Fact]
    public async Task A_round_that_does_not_pop_keeps_its_end()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);

        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {Result}, bonus = {Bonus}, ends_at = ends_at + interval '5 s' WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.batmon_round SET status = 5, closed_at = now(), ends_at = ends_at + interval '5 s' WHERE id = {round}");
    }

    /// <summary>The second guard behind the store's own check: once the round is closed, the database takes no bet or position for it.</summary>
    [Fact]
    public async Task Bets_and_positions_are_written_only_while_the_round_is_open_and_a_return_once_at_most_nine_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var late = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.batmon_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");
        await ExecuteAsync(db, BetSql(round, player));
        await ExecuteAsync(db, $"UPDATE game.batmon_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.batmon_round_player SET stake = stake WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 2, closed_at = now(), result = {Result}, bonus = {Bonus} WHERE id = {round}");

        await AssertRefusedAsync(db, "GAM03", BetSql(round, player));
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.batmon_round_player (round_id, player_id, stake) VALUES ({round}, {late.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.batmon_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        // The return only once the round is settled, with the stake as it was, at most nine times it; then never again.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.batmon_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.batmon_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.batmon_round_player SET returned = 18001 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.batmon_round_player SET returned = 18000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.batmon_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
    }

    [Fact]
    public async Task A_bet_is_one_gate_of_1000_to_100000000_coins_each_gate_once_a_request_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.batmon_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, gate: -1));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, gate: 8));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 999));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 100_000_001));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.batmon_round_player SET stake = 800000001 WHERE round_id = {round}");

        const string request = "'00000000-0000-0000-0000-000000005001'";
        await ExecuteAsync(db, BetSql(round, player, gate: 0, request: request));
        await ExecuteAsync(db, BetSql(round, player, gate: 7, amount: 100_000_000, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, BetSql(round, player, gate: 7, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.batmon_bet SET amount = 2000 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.batmon_bet WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.batmon_round WHERE id = {round}");
        // A bet without its player's position in the round is none.
        var stranger = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await AssertRefusedAsync(db, PostgresErrorCodes.ForeignKeyViolation, BetSql(round, stranger));
    }

    [Fact]
    public async Task One_set_result_waits_per_game_and_it_is_four_cells_never_the_jackpot_pattern()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        static string Set(string result) =>
            $"INSERT INTO game.batmon_result_override (game_id, result, created_by) VALUES ({GameId}, {result}, 'admin:owner')";

        await using var pattern = db.Admin.CreateCommand(Set(Pattern));
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => pattern.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var wrong = db.Admin.CreateCommand(Set("ARRAY[1,2,3,4]::smallint[]"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => wrong.ExecuteNonQueryAsync(Ct))).SqlState);

        await AdminAsync(db, Set(Result));
        await using var again = db.Admin.CreateCommand(Set(Result));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => again.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    private static string OpenSql(long counter) =>
        $"""
        INSERT INTO game.batmon_round (game_id, counter, opens_at, closes_at, settles_at, ends_at)
        VALUES ({GameId}, {counter}, now(), now() + interval '22 s', now() + interval '25 s', now() + interval '43 s')
        RETURNING id
        """;

    private static string BetSql(long round, TestPlayer player, int gate = 1, long amount = 1_000, string request = "gen_random_uuid()") =>
        $"""
        INSERT INTO game.batmon_bet (request_id, round_id, player_id, login_id, gate, amount)
        VALUES ({request}, {round}, {player.Id}, {player.LoginId}, {gate}, {amount})
        """;

    private static async Task<long> OpenAsync(TestDatabase db, long counter)
    {
        await using var command = db.App.CreateCommand(OpenSql(counter));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<long> AskAsync(TestDatabase db, long round)
    {
        await using var command = db.Admin.CreateCommand(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES ({GameId}, {round}, 1, 3, now(), 'admin:owner', 1) RETURNING id");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(TestDatabase db, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AdminAsync(TestDatabase db, string statement)
    {
        await using var command = db.Admin.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }
}
