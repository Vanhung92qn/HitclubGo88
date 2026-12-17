using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// V774 (Phiếu B M3-b): a pop by the game's rule (origin 2) is Tài Xỉu's (100) alone — on a database that already holds pops, as production
/// does: a template the fixture clones holds none, so a migration that passes only there proves nothing (CLAUDE.md §4). Pops of 100, 2012
/// and 601 in every status — an operator's and Tài Xỉu's rule's — are written before it and are all there, unchanged, after; the CHECK is
/// valid; a pop by the rule of any other game is refused, the owner's included, while Tài Xỉu's rule and every game's ask still write.
/// And a database already holding a pop by another game's rule stops the migration: nothing goes on over a row the CHECK forbids.
/// </summary>
public sealed class JackpotPopRuleGameMigrationTests(PostgresFixture fixture)
{
    /// <summary>Before V774: the newest migration before it by its stamp (Tam Hoa's admin, V792).</summary>
    private const string BeforeV774 = "20261223120000_TamHoaAdmin";

    private const string CheckViolation = "23514";

    private const string Check = "ck_jackpot_pop_rule_game";

    /// <summary>Every pop, every column V774 could touch, one line a pop in id order: what it must leave as it was.</summary>
    private const string Rows =
        """
        SELECT string_agg(concat_ws(' ', p.id, p.game_id, p.round_id, p.gn, p.gate, p.status, p.origin, p.asked_by, p.decided_at IS NULL,
                                    p.reason, p.amount, p.results), E'\n' ORDER BY p.id)
          FROM game.jackpot_pop AS p
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pops_written_before_it_stay_and_only_tai_xiu_pops_by_its_rule()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV774,
            async owner =>
            {
                await SeedAsync(owner);
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal(7L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.jackpot_pop"));

                // Another game's pop by the rule: refused, the owner's too (a CHECK holds every role).
                foreach (var game in new short[] { 2012, 601 })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, Pop(game, 9_000 + game, status: 2, origin: 2)));
                    Assert.Equal((CheckViolation, Check), (refused.SqlState, refused.ConstraintName));
                }

                Assert.Equal("true", await ScalarAsync<string>(
                    owner,
                    $"SELECT coalesce((SELECT convalidated::text FROM pg_constraint WHERE conrelid = 'game.jackpot_pop'::regclass AND conname = '{Check}'), 'missing')"));

                // Tài Xỉu's rule, and every game's ask: written as ever.
                await ExecuteAsync(owner, Pop(100, 9_100, status: 2, origin: 2));
                await ExecuteAsync(owner, Pop(2012, 9_101, status: 2, origin: 1));
                await ExecuteAsync(owner, Pop(601, 9_102, status: 3, origin: 1));
                Assert.Equal(10L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.jackpot_pop"));
            });
    }

    [Fact]
    public async Task A_database_holding_a_pop_by_the_rule_of_another_game_stops_the_migration()
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            BeforeV774,
            async owner =>
            {
                await SeedAsync(owner);
                await ExecuteAsync(owner, Pop(2012, 2_009, status: 2, origin: 2));
            },
            _ => Task.CompletedTask));

        Assert.Equal((CheckViolation, Check), (refused.SqlState, refused.ConstraintName));
    }

    /// <summary>
    /// Seven pops, as the portals hold them (the lead's count of 2026-12-18 had go88's two by the rule, both 100): Tài Xỉu's popped,
    /// cancelled and asked by an operator, and popped by its rule; 2012's popped and asked; 601's cancelled. Their pools first, as the
    /// owner (a pool the migrations hold already is kept).
    /// </summary>
    private static async Task SeedAsync(NpgsqlDataSource owner)
    {
        await ExecuteAsync(
            owner,
            "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES (100, 1, 1, 0, now()), (2012, 1, 1, 0, now()), (601, 1, 1, 0, now()) ON CONFLICT (game_id) DO NOTHING");
        foreach (var pop in new[]
                 {
                     Pop(100, 3_601, status: 2, origin: 1),
                     Pop(100, 3_602, status: 3, origin: 1),
                     Pop(100, 3_603, status: 1, origin: 1),
                     Pop(100, 3_612, status: 2, origin: 2),
                     Pop(2012, 2_001, status: 2, origin: 1),
                     Pop(2012, 2_002, status: 1, origin: 1),
                     Pop(601, 6_001, status: 3, origin: 1),
                 })
        {
            await ExecuteAsync(owner, pop);
        }
    }

    /// <summary>A pop of <paramref name="game"/> on <paramref name="round"/>, whole for its status (V031's CHECKs), by its origin.</summary>
    private static string Pop(short game, long round, short status, short origin) =>
        $"""
        INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, reason, amount, results, origin)
        VALUES ({game}, {round}, {round}, 1, now(), '{(origin == 2 ? "rule" : "the tests")}', {status},
                {(status == 1 ? "NULL" : "now()")}, {(status == 3 ? "'cancelled'" : "NULL")}, {(status == 2 ? "7280102686" : "NULL")},
                {(status == 2 ? "ARRAY[1,1,1]::smallint[]" : "NULL")}, {origin})
        """;

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
