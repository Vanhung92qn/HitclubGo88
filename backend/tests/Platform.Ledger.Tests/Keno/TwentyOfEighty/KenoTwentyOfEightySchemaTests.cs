using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// What V690 declares must hold for Keno 2415's rounds whatever the code does (docs/cong/go88/HOP-DONG-KENO.md), checked on real PostgreSQL
/// through the RUNTIME role (platform_app), as the hosts write: the game brought in closed with its own escrow kind, one live round a table,
/// twenty different balls of 1..80 written by the close alone and never after, bets and positions only while the round is open, a bet of
/// one of the nineteen gates for whole K at a rate above 1, taken once under its request, never changed. Rounds are opened by SQL here, so
/// the tests stand apart from the store's code.
/// </summary>
public sealed class KenoTwentyOfEightySchemaTests(PostgresFixture fixture)
{
    private const short GameId = 2415;

    private const string Twenty = "ARRAY[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20]::smallint[]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_own_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("keno_twenty_of_eighty_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 76"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 76"));
        Assert.False(await db.ScalarAsync<bool>("SELECT singleton FROM ledger.account_kind WHERE code = 76"));
    }

    [Fact]
    public async Task One_round_of_a_table_is_live_at_a_time_and_a_table_numbers_its_rounds_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, table: 1, counter: 1);

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(table: 1, counter: 2));
        // Another table of the game plays beside it; a table the client does not have is no table.
        await OpenAsync(db, table: 2, counter: 1);
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(table: 3, counter: 1));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(table: 20, counter: 0));
    }

    [Fact]
    public async Task A_number_once_used_is_never_used_again_by_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, table: 1, counter: 7);
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 5, closed_at = now() WHERE id = {round}");
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 4, voided_at = now() WHERE id = {round}");

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(table: 1, counter: 7));
        await OpenAsync(db, table: 1, counter: 8);
    }

    [Fact]
    public async Task An_open_round_has_no_balls_and_a_closed_one_twenty_different_of_the_eighty()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, table: 1, counter: 1);

        string Close(string balls) => $"UPDATE game.keno_twenty_of_eighty_round SET status = 2, closed_at = now(), balls = {balls} WHERE id = {round}";

        // Not a transition: an open round gets no balls by itself.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_twenty_of_eighty_round SET balls = {Twenty} WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.keno_twenty_of_eighty_round SET status = 2, closed_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("ARRAY[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]::smallint[]"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("ARRAY[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21]::smallint[]"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("ARRAY[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,19]::smallint[]"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("ARRAY[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,81]::smallint[]"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("ARRAY[0,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20]::smallint[]"));
        // Frozen to be refunded, it never had balls: only the close writes them (the trigger answers before the CHECK would).
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_twenty_of_eighty_round SET status = 5, closed_at = now(), balls = {Twenty} WHERE id = {round}");

        await ExecuteAsync(db, Close("ARRAY[80,1,79,2,78,3,77,4,76,5,75,6,74,7,73,8,72,9,71,10]::smallint[]"));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.keno_twenty_of_eighty_round WHERE id = {round}"));
    }

    [Fact]
    public async Task The_balls_table_number_and_schedule_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, table: 1, counter: 1);
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 2, closed_at = now(), balls = {Twenty} WHERE id = {round}");
        const string other = "ARRAY[61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80]::smallint[]";

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_twenty_of_eighty_round SET balls = {other} WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_twenty_of_eighty_round SET status = 3, settled_at = now(), balls = {other} WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_twenty_of_eighty_round SET status = 3, settled_at = now(), steered = true WHERE id = {round}");
        // The schedule, table and number are not even the runtime role's to write.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.keno_twenty_of_eighty_round SET settles_at = settles_at + interval '1 s' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.keno_twenty_of_eighty_round SET counter = 2 WHERE id = {round}");
        // Settled once, it moves no more.
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_twenty_of_eighty_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_twenty_of_eighty_round SET status = 4, settled_at = NULL, voided_at = now() WHERE id = {round}");
    }

    /// <summary>The second guard behind the store's own check: once the round is closed, the database takes no bet or position for it.</summary>
    [Fact]
    public async Task Bets_and_positions_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var late = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, table: 1, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.keno_twenty_of_eighty_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");
        await ExecuteAsync(db, BetSql(round, player));
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 2, closed_at = now(), balls = {Twenty} WHERE id = {round}");

        await AssertRefusedAsync(db, "GAM03", BetSql(round, player));
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.keno_twenty_of_eighty_round_player (round_id, player_id, stake) VALUES ({round}, {late.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.keno_twenty_of_eighty_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        // The result only once the round is settled, with the stake as it was; then never again.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.keno_twenty_of_eighty_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET status = 3, settled_at = now() WHERE id = {round}");
        await ExecuteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round_player SET returned = 3840 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.keno_twenty_of_eighty_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
    }

    [Fact]
    public async Task A_bet_is_one_gate_for_whole_k_at_a_rate_above_one_taken_once_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, table: 1, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.keno_twenty_of_eighty_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, betType: 0));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, betType: 20));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 999));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 1_500));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 50_001_000));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, rate: 100));

        const string request = "'00000000-0000-0000-0000-000000002415'";
        await ExecuteAsync(db, BetSql(round, player, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, BetSql(round, player, betType: 2, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.keno_twenty_of_eighty_bet SET amount = 2000 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.keno_twenty_of_eighty_round WHERE id = {round}");
        // A bet without its player's position in the round is none.
        var stranger = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await AssertRefusedAsync(db, PostgresErrorCodes.ForeignKeyViolation, BetSql(round, stranger));
    }

    [Fact]
    public async Task One_set_result_waits_per_table_and_it_is_twenty_different_balls()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        string Set(short table, string balls) =>
            $"INSERT INTO game.keno_twenty_of_eighty_result_override (game_id, table_id, balls, created_by) VALUES ({GameId}, {table}, {balls}, 'admin:owner')";

        await using (var command = db.Admin.CreateCommand(Set(1, Twenty)))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await using var again = db.Admin.CreateCommand(Set(1, Twenty));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => again.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var wrong = db.Admin.CreateCommand(Set(2, "ARRAY[1,2,3]::smallint[]"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => wrong.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    private static string OpenSql(short table, long counter) =>
        $"""
        INSERT INTO game.keno_twenty_of_eighty_round (game_id, table_id, counter, opens_at, closes_at, settles_at, ends_at)
        VALUES ({GameId}, {table}, {counter}, now(), now() + interval '40 s', now() + interval '43 s', now() + interval '73 s')
        RETURNING id
        """;

    private static string BetSql(long round, TestPlayer player, int betType = 1, long amount = 1_000, int rate = 192, string request = "gen_random_uuid()") =>
        $"""
        INSERT INTO game.keno_twenty_of_eighty_bet (request_id, round_id, player_id, login_id, bet_type, amount, rate)
        VALUES ({request}, {round}, {player.Id}, {player.LoginId}, {betType}, {amount}, {rate})
        """;

    private static async Task<long> OpenAsync(TestDatabase db, short table, long counter)
    {
        await using var command = db.App.CreateCommand(OpenSql(table, counter));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(TestDatabase db, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }
}
