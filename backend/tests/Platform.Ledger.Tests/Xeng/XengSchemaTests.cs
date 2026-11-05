using Games.Xeng;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Xeng;

/// <summary>
/// What V250 declares must hold for Xeng's rounds whatever the code does (docs/THIET-KE-XENG.md §4.3), checked on real PostgreSQL
/// through the RUNTIME role (platform_app), as the hosts write: the game brought in closed, one live round, the result written by
/// the close alone and never after, bets only while the round is open, the client's gates, whole chips, a request known by its
/// command id once, positions and gate totals that only grow, and the admin's pending order one per game and of the ring's shape.
/// </summary>
public sealed class XengSchemaTests(PostgresFixture fixture)
{
    private const short GameId = XengWorld.GameId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertRefusedAsync(NpgsqlDataSource role, string sqlState, string statement)
    {
        await using var command = role.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    private static Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement) => AssertRefusedAsync(db.App, sqlState, statement);

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("xeng_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 65"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 65"));
        Assert.False(await db.ScalarAsync<bool>("SELECT singleton FROM ledger.account_kind WHERE code = 65"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        await AssertRefusedAsync(
            db,
            PostgresErrorCodes.UniqueViolation,
            $"INSERT INTO game.xeng_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at) SELECT {GameId}, 99, 1000, now(), now() + interval '1 s', now() + interval '2 s', now() + interval '3 s', now() + interval '4 s', now() + interval '5 s'");
    }

    [Theory]
    [InlineData("score = 9, cells = NULL")]          // a score without a stop
    [InlineData("score = NULL, cells = '{3}'")]      // a stop without a score
    [InlineData("score = 0, cells = '{3}'")]
    [InlineData("score = 14, cells = '{3}'")]
    [InlineData("score = 9, cells = '{}'")]
    [InlineData("score = 9, cells = '{11,4}'")]      // LUCKY picks two or three
    [InlineData("score = 9, cells = '{11,4,5,6,7}'")]
    [InlineData("score = 9, cells = '{25}'")]
    [InlineData("score = 9, cells = '{0}'")]
    [InlineData("score = 9, cells = '{{3}}'")]
    [InlineData("score = 9, cells = '{NULL}'")]
    [InlineData("score = 9, cells = '{11,NULL,4}'")]
    public async Task A_closed_round_has_a_score_and_a_stop_of_the_ring(string result)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var round = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.xeng_round SET status = 2, closed_at = now(), {result} WHERE id = {round.Id}");
    }

    [Fact]
    public async Task An_open_round_has_no_result_and_a_refunded_one_never_gets_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // Not a transition at all: an open round gets no result by itself; the close must write one; a freeze to void writes none.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET score = 5, cells = '{{3}}' WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.xeng_round SET status = 2, closed_at = now() WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xeng_round SET status = 5, closed_at = now(), score = 5, cells = '{{3}}' WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xeng_round SET status = 5, closed_at = now(), steered = true WHERE id = {round.Id}");

        // The checks themselves, the trigger out of the way: a result or a steered mark only on a closed or settled round.
        await AssertRefusedWithoutTriggersAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.xeng_round SET score = 5, cells = '{{3}}' WHERE id = {round.Id}");
        await AssertRefusedWithoutTriggersAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.xeng_round SET steered = true WHERE id = {round.Id}");
        await AssertRefusedWithoutTriggersAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.xeng_round SET status = 5, closed_at = now(), score = 5, cells = '{{3}}' WHERE id = {round.Id}");
    }

    private static async Task AssertRefusedWithoutTriggersAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using var command = new NpgsqlCommand(statement, connection, transaction);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    [Fact]
    public async Task The_result_and_the_end_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var close = await world.CloseAsync(lease, round.Id, Ct);
        var otherScore = (close.Result!.Score % 13) + 1;
        var otherCell = close.Result.Stop == 3 ? 8 : 3;
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET score = {otherScore} WHERE id = {round.Id}");
        foreach (var change in new[]
                 {
                     $"score = {otherScore}",
                     $"cells = '{{{otherCell}}}'",
                     "steered = NOT steered",
                     "ends_at = ends_at + interval '1 s'",
                     "settles_at = settles_at - interval '1 s'",
                     "closed_at = closed_at + interval '1 ms'",
                 })
        {
            await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xeng_round SET status = 3, settled_at = now(), {change} WHERE id = {round.Id}");
        }
    }

    [Fact]
    public async Task The_number_and_the_schedule_to_the_reveal_never_change()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // The runtime role is not even granted these columns; the owner meets the trigger.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.xeng_round SET status = 2, closed_at = now(), score = 1, cells = '{{3}}', reveals_at = reveals_at + interval '1 s' WHERE id = {round.Id}");
        foreach (var change in new[]
                 {
                     "closes_at = closes_at + interval '1 s'",
                     "reveals_at = reveals_at + interval '1 s'",
                     "betting_at = betting_at - interval '1 s'",
                     "gn = 77",
                     "min_stake = 2000",
                 })
        {
            await AssertRefusedAsync(db.Admin, "GAM02", $"UPDATE game.xeng_round SET status = 2, closed_at = now(), score = 1, cells = '{{3}}', {change} WHERE id = {round.Id}");
        }
    }

    [Fact]
    public async Task A_round_moves_only_forward()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // Open to settled or to voided skips the freeze; nothing moves a frozen round back.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET status = 3, closed_at = now(), settled_at = now(), score = 1, cells = '{{3}}' WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET status = 4, closed_at = now(), voided_at = now() WHERE id = {round.Id}");
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET status = 1, closed_at = NULL WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xeng_round SET status = 2, score = 1, cells = '{{3}}' WHERE id = {round.Id}");
    }

    [Fact]
    public async Task Bets_gate_totals_and_positions_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var late = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));
        await world.CloseAsync(lease, round.Id, Ct);

        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 'c-2', 2, 1000)");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xeng_round_gate (round_id, gate, stake) VALUES ({round.Id}, 3, 1000)");
        await AssertRefusedAsync(db, "GAM03", $"UPDATE game.xeng_round_gate SET stake = stake + 1000 WHERE round_id = {round.Id}");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xeng_round_player (round_id, player_id, stake) VALUES ({round.Id}, {late.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xeng_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}");
    }

    [Theory]
    [InlineData(0, 1000, 3)]
    [InlineData(11, 1000, 3)]
    [InlineData(1, 1500, 3)]
    [InlineData(1, 999, 3)]
    [InlineData(1, 0, 3)]
    [InlineData(1, 1000, 0)]
    [InlineData(1, 1000, BetRequest.CommandIdMaxLength + 1)]
    public async Task A_gate_the_client_does_not_have_an_amount_that_is_not_whole_chips_or_a_command_id_out_of_shape_is_refused(int gate, int amount, int commandLength)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, '{new string('c', commandLength)}', {gate}, {amount})");
    }

    [Theory]
    [InlineData("c:1")]
    [InlineData("c 1")]
    [InlineData("c|1")]
    [InlineData("c=1")]
    [InlineData("cà")]
    public async Task A_command_id_of_other_characters_than_the_clients_is_refused(string commandId)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, '{commandId}', 2, 1000)");
    }

    [Fact]
    public async Task A_request_puts_one_row_on_a_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));
        var requestId = await db.ScalarAsync<Guid>($"SELECT request_id FROM game.xeng_bet WHERE round_id = {round.Id}");

        // The same command id on the same gate again; the same request id on the same gate under another command id.
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 'c-1', 1, 1000)");
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES ('{requestId}', {round.Id}, {player.Id}, {player.LoginId}, 'c-2', 1, 1000)");
    }

    [Fact]
    public async Task Positions_and_gate_totals_only_grow_and_a_result_is_written_once_by_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 5_000)));
        var row = $"WHERE round_id = {round.Id} AND player_id = {player.Id}";

        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xeng_round_player SET stake = 4000 {row}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xeng_round_player SET returned = 0 {row}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xeng_round_gate SET stake = 4000 WHERE round_id = {round.Id}");

        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(9, [3]), Ct);
        Assert.Equal(10_000, await db.ScalarAsync<long>($"SELECT returned FROM game.xeng_round_player {row}"));
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xeng_round_player SET returned = 0 {row}");
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_or_delete_rounds_bets_or_positions()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, "UPDATE game.xeng_bet SET amount = 1000");
        foreach (var table in new[] { "xeng_round", "xeng_bet", "xeng_round_player", "xeng_round_gate", "xeng_result_override" })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.{table}");
        }

        // A pending order is the admin's to write, not the game host's.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"INSERT INTO game.xeng_result_override (game_id, score, created_by) VALUES ({GameId}, 5, 'admin:tester')");
    }

    [Fact]
    public async Task A_pending_set_result_is_one_per_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        await world.SetResultAsync(5, null);

        await AssertRefusedAsync(db.Admin, PostgresErrorCodes.UniqueViolation, $"INSERT INTO game.xeng_result_override (game_id, score, created_by) VALUES ({GameId}, 6, 'admin:tester')");
    }

    [Theory]
    [InlineData("NULL", "NULL", "{}")]          // nothing set
    [InlineData("14", "NULL", "{}")]
    [InlineData("0", "NULL", "{}")]
    [InlineData("NULL", "20", "{}")]
    [InlineData("NULL", "9", "{1,2}")]          // picks with a stop that is not LUCKY
    [InlineData("9", "NULL", "{3,5}")]          // picks with no stop at all: NULL = 19 is unknown, which a CHECK lets through
    [InlineData("NULL", "19", "{1}")]           // LUCKY picks two or three
    [InlineData("NULL", "19", "{1,3,5,7}")]
    [InlineData("NULL", "19", "{1,18}")]        // never JACKPOT nor LUCKY
    [InlineData("NULL", "19", "{1,19}")]
    [InlineData("NULL", "19", "{1,1}")]         // never a picture twice
    [InlineData("NULL", "19", "{1,3,3}")]
    [InlineData("NULL", "19", "{5,3,5}")]
    [InlineData("NULL", "19", "{1,NULL}")]
    [InlineData("NULL", "19", "{1,3,NULL}")]
    [InlineData("NULL", "19", "[0:1]={1,3}")]
    public async Task A_set_result_has_the_shape_of_a_round(string score, string stop, string picks)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await AssertRefusedAsync(db.Admin, PostgresErrorCodes.CheckViolation, $"INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, lucky_symbols, created_by) VALUES ({GameId}, {score}, {stop}, '{picks}', 'admin:tester')");
    }
}
