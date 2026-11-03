using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Roulette;

/// <summary>
/// What V190 declares must hold for Roulette's rounds whatever the code does (docs/THIET-KE-ROULETTE.md §4.3), checked on real
/// PostgreSQL through the RUNTIME role (platform_app), as the hosts write: the game brought in closed, one live round, the result
/// written by the close alone and never after, bets and cancels only while the round is open, the client's gates, whole chips, and
/// a position that grows or is cancelled whole.
/// </summary>
public sealed class RouletteSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 427;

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
        Assert.Equal("roulette_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 60"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 60"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        await AssertRefusedAsync(
            db,
            PostgresErrorCodes.UniqueViolation,
            $"INSERT INTO game.roulette_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, settles_at, ends_at) SELECT {GameId}, 99, 1000, now(), now() + interval '1 s', now() + interval '2 s', now() + interval '3 s', now() + interval '4 s'");
    }

    [Fact]
    public async Task An_open_round_has_no_result_a_closed_one_has_one_of_the_wheel()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // Not a transition at all: an open round gets no result by itself.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.roulette_round SET result = 5 WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.roulette_round SET status = 2, closed_at = now() WHERE id = {round.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.roulette_round SET status = 2, closed_at = now(), result = 37 WHERE id = {round.Id}");
    }

    [Fact]
    public async Task The_result_never_changes_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var close = await world.CloseAsync(lease, round.Id, Ct);
        var other = (close.Result!.Value + 1) % 37;

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.roulette_round SET result = {other} WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.roulette_round SET status = 3, settled_at = now(), result = {other} WHERE id = {round.Id}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.roulette_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '1 s' WHERE id = {round.Id}");
    }

    [Fact]
    public async Task The_number_and_the_schedule_to_the_settlement_never_change()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        // The runtime role is not even granted these columns; the owner meets the trigger.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.roulette_round SET status = 2, closed_at = now(), result = 1, closes_at = closes_at + interval '1 s' WHERE id = {round.Id}");
        foreach (var change in new[] { "closes_at = closes_at + interval '1 s'", "gn = 77", "settles_at = settles_at + interval '1 s'" })
        {
            await using var command = db.Admin.CreateCommand($"UPDATE game.roulette_round SET status = 2, closed_at = now(), result = 1, {change} WHERE id = {round.Id}");
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal("GAM02", error.SqlState);
        }
    }

    [Fact]
    public async Task Bets_cancels_gate_totals_and_positions_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 1_000)));
        await world.CloseAsync(lease, round.Id, Ct);

        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.roulette_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 2, 1, 1000)");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.roulette_cancel (request_id, round_id, player_id, login_id, command_id, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 'c', 1000)");
        await AssertRefusedAsync(db, "GAM03", $"UPDATE game.roulette_round_gate SET stake = 0 WHERE round_id = {round.Id}");
        await AssertRefusedAsync(db, "GAM03", $"UPDATE game.roulette_round_player SET stake = 0, cancelled = 1000 WHERE round_id = {round.Id}");
    }

    [Theory]
    [InlineData(38, 1000)]
    [InlineData(101, 1000)]
    [InlineData(114, 1000)]
    [InlineData(161, 1000)]
    [InlineData(1, 1500)]
    [InlineData(1, 999)]
    public async Task A_gate_the_client_does_not_have_or_an_amount_that_is_not_whole_chips_is_refused(int gate, int amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 1_000)));

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"INSERT INTO game.roulette_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 2, {gate}, {amount})");
    }

    [Fact]
    public async Task A_position_grows_or_is_cancelled_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 5_000)));
        var row = $"WHERE round_id = {round.Id} AND player_id = {player.Id}";

        // Part of it, more than it held, or none: nothing a cancel does.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_round_player SET stake = 1000, cancelled = 4000 {row}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_round_player SET stake = 0, cancelled = 9000 {row}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_round_player SET stake = 0 {row}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_round_player SET cancelled = 1000 {row}");
    }

    [Fact]
    public async Task A_bet_changes_only_by_being_cancelled_and_only_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (1, 5_000)));
        var cancel = await db.ScalarAsync<long>($"SELECT id FROM game.roulette_cancel WHERE round_id = {round.Id}");

        // Un-cancelling a bet would make the money settle twice.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_bet SET cancelled_by = NULL WHERE round_id = {round.Id} AND idx = 1");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.roulette_bet SET cancelled_by = NULL WHERE round_id = {round.Id} AND idx = 2");
        await using var other = db.App.CreateCommand($"SELECT count(*) FROM game.roulette_bet WHERE round_id = {round.Id} AND cancelled_by = {cancel}");
        Assert.Equal(1L, await other.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task The_runtime_role_cannot_delete_rounds_bets_or_cancels()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var table in new[] { "roulette_round", "roulette_bet", "roulette_cancel", "roulette_round_player", "roulette_round_gate" })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.{table}");
        }
    }

    [Fact]
    public async Task A_pending_set_result_is_one_per_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        await world.SetResultAsync(5);

        await using var second = db.Admin.CreateCommand($"INSERT INTO game.roulette_result_override (game_id, number, created_by) VALUES ({GameId}, 6, 'admin:tester')");
        var error = await Assert.ThrowsAsync<PostgresException>(() => second.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }
}
