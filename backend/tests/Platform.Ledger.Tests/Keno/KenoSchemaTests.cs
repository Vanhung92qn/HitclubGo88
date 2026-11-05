using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// What V240 declares must hold for Keno's rounds whatever the code does (docs/THIET-KE-KENO.md §4.3), checked on real PostgreSQL through
/// the RUNTIME role (platform_app), as the hosts write: the game brought in closed, one live round, ten balls written by the close alone and
/// never after, bets and tickets only while the round is open, a ticket of two to eight different balls rising that is never changed.
/// </summary>
public sealed class KenoSchemaTests(PostgresFixture fixture)
{
    private const short GameId = KenoWorld.GameId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("keno_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 64"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 64"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        await AssertRefusedAsync(
            db,
            PostgresErrorCodes.UniqueViolation,
            $"INSERT INTO game.keno_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at) SELECT {GameId}, 99, 1000, now(), now() + interval '1 s', now() + interval '2 s', now() + interval '3 s', now() + interval '4 s', now() + interval '5 s'");
    }

    [Fact]
    public async Task An_open_round_has_no_balls_and_a_closed_one_ten_different_of_the_forty()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var round = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        // Not a transition at all: an open round gets no balls by itself.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_round SET balls = ARRAY[1,2,3,4,5,6,7,8,9,10]::smallint[] WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.keno_round SET status = 2, closed_at = now() WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.keno_round SET status = 2, closed_at = now(), balls = ARRAY[1,2,3,4,5,6,7,8,9,41]::smallint[] WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.keno_round SET status = 2, closed_at = now(), balls = ARRAY[1,2,3,4,5,6,7,8,9,9]::smallint[] WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.keno_round SET status = 2, closed_at = now(), balls = ARRAY[1,2,3,4,5,6,7,8,9]::smallint[] WHERE id = {round.Id}");
        // Frozen to be refunded, it never had balls: only the close writes them (the trigger answers before the CHECK would).
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_round SET status = 5, closed_at = now(), balls = ARRAY[1,2,3,4,5,6,7,8,9,10]::smallint[] WHERE id = {round.Id}");
    }

    [Fact]
    public async Task The_balls_and_the_schedule_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var close = await world.CloseAsync(lease, round.Id, Ct);
        var other = Enumerable.Range(1, 40).Except(close.Balls!.Order).Take(10).ToArray();

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.keno_round SET balls = ARRAY[{string.Join(',', other)}]::smallint[] WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_round SET status = 3, settled_at = now(), balls = ARRAY[{string.Join(',', other)}]::smallint[] WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '1 s' WHERE id = {round.Id}");
        // The schedule up to the settlement is not even the runtime role's to write.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.keno_round SET reveals_at = reveals_at + interval '1 s' WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.keno_round SET status = 3, settled_at = now(), steered = true WHERE id = {round.Id}");
    }

    /// <summary>The second guard behind the order's own check: once the round is closed, the database takes no ticket, bet or gate total for it.</summary>
    [Fact]
    public async Task Tickets_bets_and_gate_totals_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        await world.CloseAsync(lease, round.Id, Ct);

        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.keno_ticket (request_id, round_id, player_id, login_id, ticket_index, numbers, amount, command_id) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 2, ARRAY[3,4]::smallint[], 10000, 'late')");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.keno_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 1, 1, 1000)");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.keno_round_gate (round_id, gate, stake) VALUES ({round.Id}, 1, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.keno_round_player SET stake = stake + 1000 WHERE round_id = {round.Id} AND player_id = {player.Id}");
    }

    [Fact]
    public async Task A_ticket_is_two_to_eight_different_balls_rising_and_the_runtime_role_never_changes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));

        string Insert(int index, string numbers, long amount = 10_000) =>
            $"INSERT INTO game.keno_ticket (request_id, round_id, player_id, login_id, ticket_index, numbers, amount, command_id) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, {index}, ARRAY[{numbers}]::smallint[], {amount}, 'c')";

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "5,1"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "1,1"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "7"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "1,2,3,4,5,6,7,8,9"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "39,41"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "1,2", 9_000));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(2, "1,2", 10_500));
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, Insert(1, "3,4"));
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.keno_ticket SET amount = 20000 WHERE round_id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.keno_ticket WHERE round_id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.keno_round WHERE id = {round.Id}");
    }

    [Fact]
    public async Task A_pending_set_result_is_one_per_game_of_ten_different_balls()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await KenoWorld.CreateAsync(db, Ct);

        await db.ScalarAsync<long>($"INSERT INTO game.keno_result_override (game_id, balls, created_by) VALUES ({GameId}, ARRAY[1,2,3,4,5,6,7,8,9,10]::smallint[], 'admin:tester') RETURNING id");

        await using var second = db.Admin.CreateCommand(
            $"INSERT INTO game.keno_result_override (game_id, balls, created_by) VALUES ({GameId}, ARRAY[11,12,13,14,15,16,17,18,19,20]::smallint[], 'admin:tester')");
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => second.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var short9 = db.Admin.CreateCommand(
            $"UPDATE game.keno_result_override SET balls = ARRAY[1,2,3,4,5,6,7,8,9]::smallint[] WHERE game_id = {GameId}");
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => short9.ExecuteNonQueryAsync(Ct))).SqlState);
    }
}
