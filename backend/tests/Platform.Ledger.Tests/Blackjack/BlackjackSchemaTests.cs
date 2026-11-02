using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Blackjack;

/// <summary>What V160 declares must hold whatever the code does (docs/THIET-KE-BLACKJACK.md §5), through the RUNTIME role on real PostgreSQL.</summary>
public sealed class BlackjackSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 13;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_rooms_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("blackjack_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 27"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 27"));
        Assert.Equal(12L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_room WHERE game_id = {GameId}"));
        Assert.Equal(1_000_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.blackjack_room WHERE game_id = {GameId} AND room = 11"));
    }

    [Fact]
    public async Task Every_new_table_has_a_primary_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var without = await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
             WHERE n.nspname = 'game' AND c.relkind = 'r' AND c.relname LIKE 'blackjack%'
               AND NOT EXISTS (SELECT 1 FROM pg_constraint AS p WHERE p.conrelid = c.oid AND p.contype = 'p')
            """);
        Assert.Equal(0L, without);
        Assert.Equal(7L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace WHERE n.nspname = 'game' AND c.relkind = 'r' AND c.relname LIKE 'blackjack%'"));
    }

    [Fact]
    public async Task A_round_is_inserted_betting_and_moves_only_by_its_own_steps()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, $"INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at) VALUES ({GameId}, 0, 1, 100, now(), now())");

        var skip = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(db.App, "UPDATE game.blackjack_round SET status = 4, closed_at = now(), turn_seat = 0, turn_hand = 0, dealer_cards = '{1,2}' WHERE gn = 1"));
        Assert.Contains("cannot go from status", skip.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_one_round_of_a_room_is_live()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, $"INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at) VALUES ({GameId}, 0, 1, 100, now(), now())");

        var second = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(db.App, $"INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at) VALUES ({GameId}, 0, 2, 100, now(), now())"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        await ExecuteAsync(db.App, $"INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at) VALUES ({GameId}, 1, 2, 500, now(), now())");
    }

    [Fact]
    public async Task A_dealers_cards_are_only_added_to_and_only_by_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, $"INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at) VALUES ({GameId}, 0, 1, 100, now(), now())");
        await ExecuteAsync(db.App, "UPDATE game.blackjack_round SET status = 2, closed_at = now() WHERE gn = 1");
        await ExecuteAsync(db.App, "UPDATE game.blackjack_round SET status = 3, dealer_cards = '{1,2}' WHERE gn = 1");

        var changed = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "UPDATE game.blackjack_round SET dealer_cards = '{3,2}' WHERE gn = 1"));
        Assert.Contains("only ever added", changed.MessageText, StringComparison.Ordinal);
        var drawn = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "UPDATE game.blackjack_round SET dealer_cards = '{1,2,3}' WHERE gn = 1"));
        Assert.Contains("in its settlement", drawn.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_seat_is_one_players_and_a_player_has_one_seat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var first = await world.Players.PlayerAsync(1_000, Ct);
        var second = await world.Players.PlayerAsync(1_000, Ct);
        await ExecuteAsync(db.App, $"INSERT INTO game.blackjack_seat (game_id, room, seat, player_id, display_name) VALUES ({GameId}, 0, 0, {first.Id}, 'a')");

        var samePlace = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(db.App, $"INSERT INTO game.blackjack_seat (game_id, room, seat, player_id, display_name) VALUES ({GameId}, 0, 0, {second.Id}, 'b')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, samePlace.SqlState);
        var samePlayer = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(db.App, $"INSERT INTO game.blackjack_seat (game_id, room, seat, player_id, display_name) VALUES ({GameId}, 1, 0, {first.Id}, 'a')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, samePlayer.SqlState);
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_what_was_dealt_or_delete_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var delete = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "DELETE FROM game.blackjack_round"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, delete.SqlState);
        var gn = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "UPDATE game.blackjack_round SET stake = 1"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, gn.SqlState);
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
