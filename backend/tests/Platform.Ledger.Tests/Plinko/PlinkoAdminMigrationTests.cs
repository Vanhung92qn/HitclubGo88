using Npgsql;
using NpgsqlTypes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Plinko;

/// <summary>
/// V891 and V892 on a database that already holds orders, not on the empty template (CLAUDE.md §4: a migration tried over a template
/// with no rows proves nothing — its constraints touch nothing and cannot fail). An order of every status is written on V890's schema;
/// after the two each is still there, each reads as "for any level" and "no pop", and the new rules hold: an ordered pop must name the
/// level whose pool pays and must put every ball in the middle bin (V891), and any order may name only a bin the board has (V892).
/// </summary>
public sealed class PlinkoAdminMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228090000_Plinko";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_orders_already_written_come_through_as_any_level_and_no_pop_and_the_new_rules_hold()
    {
        long waiting = 0, applied = 0, cancelled = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                var player = await PlayerAsync(owner);

                // One of each status: the partial unique index lets only one wait at a time, so the other two are settled first.
                applied = await OrderAsync(owner, player, [0, 0, 0], status: 2, spin: 1);
                cancelled = await OrderAsync(owner, player, [1, 2, 3], status: 3, spin: null);
                waiting = await OrderAsync(owner, player, [4, 5, 6], status: 1, spin: null);
                Assert.Equal(3L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.plinko_force"));
            },
            async owner =>
            {
                // Every row still here, and the columns V891 adds read as the rows were written: any level, no pop.
                Assert.Equal(3L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.plinko_force WHERE NOT pop AND stake IS NULL"));
                Assert.Equal(
                    "1|2|3",
                    await ScalarAsync<string>(
                        owner,
                        $"SELECT string_agg(status::text, '|' ORDER BY status) FROM game.plinko_force WHERE id IN ({waiting}, {applied}, {cancelled})"));
                Assert.Equal(
                    "4,5,6",
                    await ScalarAsync<string>(owner, $"SELECT array_to_string(steps, ',') FROM game.plinko_force WHERE id = {waiting}"));

                var player = await ScalarAsync<long>(owner, "SELECT min(id) FROM identity.player");

                // Only one order may wait per player (uq_plinko_force_waiting): the one seeded above is cancelled, so the
                // probes below meet the constraints V891 adds and not that index.
                Assert.Equal(1, await ExecuteAsync(owner, $"UPDATE game.plinko_force SET status = 3 WHERE id = {waiting}"));

                // A pop that names no level is refused: one pool pays per level, so an order to pop says which.
                var unnamed = await Assert.ThrowsAsync<PostgresException>(
                    () => InsertAsync(owner, player, [0, 0], pop: true, stake: null));
                Assert.Equal("ck_plinko_force_pop_names_its_pool", unnamed.ConstraintName);

                // A pop whose balls are not all in the middle bin is refused: those balls would not fill the Spin Bonus bar.
                var astray = await Assert.ThrowsAsync<PostgresException>(
                    () => InsertAsync(owner, player, [0, 1], pop: true, stake: 1_000));
                Assert.Equal("ck_plinko_force_pop", astray.ConstraintName);

                var zero = await Assert.ThrowsAsync<PostgresException>(
                    () => InsertAsync(owner, player, [0, 0], pop: false, stake: 0));
                Assert.Equal("ck_plinko_force_stake", zero.ConstraintName);

                // A bin the board does not have is refused (V892): the rules would throw on it inside the player's own spin.
                var offBoard = await Assert.ThrowsAsync<PostgresException>(
                    () => InsertAsync(owner, player, [0, 8], pop: false, stake: null));
                Assert.Equal("ck_plinko_force_bins", offBoard.ConstraintName);

                // The order this all serves: a pop of a named level, every ball in the middle.
                Assert.Equal(1, await InsertAsync(owner, player, [0, 0], pop: true, stake: 1_000));
            });
    }

    private static async Task<long> PlayerAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (1, 1, 'plinkomig01', 'plinkomigshow1', repeat('h', 20), 'pkmgra23', '1')
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct).ConfigureAwait(false))!;
    }

    private static async Task<long> OrderAsync(NpgsqlDataSource owner, long player, short[] steps, short status, long? spin)
    {
        await using var command = owner.CreateCommand(
            $"""
            INSERT INTO game.plinko_force (game_id, player_id, steps, status, created_by, applied_spin_id, applied_at)
            VALUES (608, $1, $2, {status}, 'admin:test', {(spin is null ? "NULL" : spin.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))},
                    {(spin is null ? "NULL" : "clock_timestamp()")})
            RETURNING id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = steps });
        return (long)(await command.ExecuteScalarAsync(Ct).ConfigureAwait(false))!;
    }

    /// <summary>One order written as the admin host writes it, on the schema V891 left.</summary>
    private static async Task<int> InsertAsync(NpgsqlDataSource owner, long player, short[] steps, bool pop, long? stake)
    {
        await using var command = owner.CreateCommand(
            """
            INSERT INTO game.plinko_force (game_id, player_id, steps, pop, stake, created_by)
            VALUES (608, $1, $2, $3, $4, 'admin:test')
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = steps });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pop });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)stake ?? DBNull.Value });
        return await command.ExecuteNonQueryAsync(Ct).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return await command.ExecuteNonQueryAsync(Ct).ConfigureAwait(false);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct).ConfigureAwait(false))!;
    }
}
