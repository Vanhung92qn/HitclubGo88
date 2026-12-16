using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The migrations that take games out of this line (docs/KE-HOACH-DON-SUNWIN.md step 2), on a database that already holds their rows, as
/// production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4).
/// V730: Sun Rồng (501), Kỳ Lân (508) and Xèng (404) lose their switches, the rows that point at them and their lease rows; every other
/// game keeps its own; the reconciliation is clean after it (GameHasItsSwitch); a live round or a crowd pool of theirs stops it.
/// </summary>
public sealed class RetiredGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>V721, the newest migration before V730.</summary>
    private const string BeforeV730 = "20261220101000_XiDachAutoDrawTo21";

    /// <summary>V730: the end these tests were written for.</summary>
    private const string V730 = "20261221010000_RemoveSunRongQilinXeng";

    /// <summary>Every game with a switch, then every game with a lease, each list in order.</summary>
    private const string SwitchesAndLeases =
        """
        SELECT (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.game_switch) || ' / '
               || (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.lease)
        """;

    /// <summary>The rows V730 deletes or leaves, counted by table and game: "table:game=count", in order.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'window:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM game.maintenance_window GROUP BY game_id
            UNION ALL SELECT 'crowd:' || game_id || '=' || count(*) FROM game.crowd_settings GROUP BY game_id
            UNION ALL SELECT 'sunrong:' || game_id || '=' || count(*) FROM game.sunrong_round GROUP BY game_id
            UNION ALL SELECT 'qilin:' || game_id || '=' || count(*) FROM game.qilin_round GROUP BY game_id
            UNION ALL SELECT 'xeng:' || game_id || '=' || count(*) FROM game.xeng_round GROUP BY game_id) AS lines
        """;

    /// <summary>A round of each of the three, voided an hour ago: its money is done, so V730 may go and leaves the round where it is.</summary>
    private const string EndedRounds =
        """
        INSERT INTO game.sunrong_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, closed_at, voided_at)
        SELECT 501, 1, 4, 1000, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds',
               t + interval '1 second', t + interval '2 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.qilin_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, closed_at, voided_at,
                                      start_position)
        SELECT 508, 1, 4, 1000, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds',
               t + interval '1 second', t + interval '2 seconds', 1
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.xeng_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                     voided_at)
        SELECT 404, 1, 4, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds', t + interval '4 seconds',
               t + interval '5 seconds', t + interval '2 seconds', t + interval '3 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        """;

    /// <summary>
    /// The rows that point at a switch: a window of 501 that ran and ended, one of 508 still to come, one of Tài Xỉu (100) and one of the
    /// whole site, which stay; Xèng's crowd settings, a copy of Tài Xỉu's, which stay.
    /// </summary>
    private const string RowsPointingAtSwitches =
        """
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name, began_at, closed_switch, ended_at)
        VALUES (gen_random_uuid(), 501, now() - interval '2 hours', now() - interval '1 hour', 1, 'admin', now() - interval '2 hours', true,
                now() - interval '1 hour');
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 508, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 404, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V730_takes_the_three_games_switches_leases_and_the_rows_pointing_at_them_and_leaves_the_rest()
    {
        string? switchesBefore = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV730,
            async db =>
            {
                await ExecuteAsync(db.Admin, EndedRounds);
                await ExecuteAsync(db.Admin, RowsPointingAtSwitches);
                Assert.Equal(
                    "crowd:100=1 crowd:404=1 qilin:508=1 sunrong:501=1 window:100=1 window:501=1 window:508=1 window:site=1 xeng:404=1",
                    await ScalarAsync<string>(db.Admin, Rows));
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Contains(",404,", switchesBefore, StringComparison.Ordinal);
                Assert.Contains(",501,", switchesBefore, StringComparison.Ordinal);
                Assert.Contains(",508,", switchesBefore, StringComparison.Ordinal);
            },
            async db =>
            {
                Assert.Equal(
                    switchesBefore!.Replace(",404,", ",", StringComparison.Ordinal)
                        .Replace(",501,", ",", StringComparison.Ordinal)
                        .Replace(",508,", ",", StringComparison.Ordinal),
                    await ScalarAsync<string>(db.Admin, SwitchesAndLeases));
                Assert.Equal(
                    "crowd:100=1 qilin:508=1 sunrong:501=1 window:100=1 window:site=1 xeng:404=1",
                    await ScalarAsync<string>(db.Admin, Rows));

                var report = await new LedgerReconciler(
                        db.App,
                        new OutboxMonitor(db.App),
                        Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                        new RecordingLogger<LedgerReconciler>())
                    .RunAsync(Ct);
                Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
            },
            V730);
    }

    /// <summary>
    /// Refused, with what stops it named: a round of one of the three not yet settled or voided (open, closed or frozen to void: its stakes
    /// in its escrow), or a crowd pool of theirs (a crowd player whose coins are the game's). The migration is one transaction: nothing of it
    /// stays.
    /// </summary>
    [Theory]
    [InlineData("sunrong-open", "still live")]
    [InlineData("qilin-open", "still live")]
    [InlineData("xeng-frozen", "still live")]
    [InlineData("crowd-pool", "a crowd pool")]
    public async Task V730_stops_on_a_live_round_or_a_crowd_pool_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughAsync(
            BeforeV730,
            owner => ExecuteAsync(owner, Seed(what)),
            _ => throw new InvalidOperationException("V730 went through"),
            V730));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    private static string Seed(string what) => what switch
    {
        "sunrong-open" =>
            """
            INSERT INTO game.sunrong_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at)
            VALUES (501, 1, 1, 1000, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds')
            """,
        "qilin-open" =>
            """
            INSERT INTO game.qilin_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position)
            VALUES (508, 1, 1, 1000, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds', 1)
            """,
        "xeng-frozen" =>
            """
            INSERT INTO game.xeng_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at)
            VALUES (404, 1, 5, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds',
                    now() + interval '4 seconds', now() + interval '5 seconds', now() + interval '1 second')
            """,
        // A crowd pool is a crowd player's (trg_crowd_pool_is_crowd): with the triggers off, so that the row needs no player of its own.
        "crowd-pool" =>
            """
            BEGIN;
            SET LOCAL session_replication_role = replica;
            INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (508, 1, -1);
            COMMIT;
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
    };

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
