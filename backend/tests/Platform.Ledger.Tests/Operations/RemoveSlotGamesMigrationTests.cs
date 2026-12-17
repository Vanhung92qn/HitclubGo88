using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// V732 (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2C) on a database that already holds rows of the sixteen slot games it takes out of
/// this line, as production does: a template the fixture clones holds none, so a migration that only passes there proves nothing
/// (CLAUDE.md §4). The ten cc30 slots and Sunwin's six Simms slot versions lose their switches, the rows that point at them and their
/// lease rows; Mini Poker (199), Kim Cương AnyTwo (2202), Thần Tài WildPops (2204) and every other game keep theirs; the reconciliation
/// is clean after it (GameHasItsSwitch); an X2 gamble of theirs that still plays stops it.
/// </summary>
public sealed class RemoveSlotGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>V731, the newest migration before V732.</summary>
    private const string BeforeV732 = "20261221020000_RemoveChanCoUpBlackjack";

    /// <summary>V732: the end these tests were written for.</summary>
    private const string V732 = "20261221030000_RemoveSlotGames";

    /// <summary>The sixteen games V732 takes away.</summary>
    private static readonly short[] Removed = [202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433];

    /// <summary>Every game with a switch, in order.</summary>
    private const string Switches = "SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.game_switch";

    /// <summary>Every game with a lease, in order.</summary>
    private const string Leases = "SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.lease";

    /// <summary>
    /// The tables whose foreign key points at game.game_switch, in order: V732 deletes the rows of the sixteen from crowd_settings and
    /// maintenance_window; the others are keyed by games of their own (the card tables, Chắn's, Cờ Úp's and Poker's levers and bots, Tài
    /// Xỉu's crowd pools, the house-banked games' funds), where a row of one of the sixteen would stop V732 on its foreign key, nothing
    /// changed.
    /// </summary>
    private const string PointingAtSwitches =
        """
        SELECT string_agg(c.conrelid::regclass::text, ',' ORDER BY c.conrelid::regclass::text)
          FROM pg_constraint AS c
         WHERE c.contype = 'f' AND c.confrelid = 'game.game_switch'::regclass
        """;

    /// <summary>The rows V732 deletes or leaves, counted by table and game: "table:game=count", in order.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'window:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM game.maintenance_window GROUP BY game_id
            UNION ALL SELECT 'crowd:' || game_id || '=' || count(*) FROM game.crowd_settings GROUP BY game_id) AS lines
        """;

    /// <summary>
    /// The rows that point at a switch: a window of Na Tra (421) that ran and ended, one of Thần Tài Classic (204) still to come, one of
    /// Thần Tài WildPops (2204), one of Tài Xỉu (100) and one of the whole site, which stay; Avenger's crowd settings, a copy of Tài
    /// Xỉu's, which go. And the lease rows of four of the sixteen and of 2204: theirs go, 2204's stays.
    /// </summary>
    private const string Seeded =
        """
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name, began_at, closed_switch, ended_at)
        VALUES (gen_random_uuid(), 421, now() - interval '2 hours', now() - interval '1 hour', 1, 'admin', now() - interval '2 hours', true,
                now() - interval '1 hour');
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 204, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 2204, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 218, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        INSERT INTO game.lease (game_id) VALUES (204), (218), (333), (421), (2204) ON CONFLICT (game_id) DO NOTHING;
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V732_takes_the_sixteen_games_switches_leases_and_the_rows_pointing_at_them_and_leaves_the_rest()
    {
        string? switchesBefore = null;
        string? leasesBefore = null;
        string? switchesAfter = null;
        string? leasesAfter = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV732,
            async db =>
            {
                Assert.Equal(
                    "game.card_game,game.chan_hand_order,game.chan_settings,game.coup_arrangement_order,game.coup_bias,game.coup_bot_settings,"
                    + "game.coup_void_order,game.crowd_pool,game.crowd_settings,game.house_fund,game.maintenance_window,game.poker_bot_settings,"
                    + "game.poker_deal_bias,game.poker_hole_order",
                    await ScalarAsync<string>(db.Admin, PointingAtSwitches));

                await ExecuteAsync(db.Admin, Seeded);
                Assert.Equal(
                    "crowd:100=1 crowd:218=1 window:100=1 window:204=1 window:2204=1 window:421=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, Rows));
                switchesBefore = await ScalarAsync<string>(db.Admin, Switches);
                leasesBefore = await ScalarAsync<string>(db.Admin, Leases);
                Assert.All(Removed, gid => Assert.Contains(gid.ToString(System.Globalization.CultureInfo.InvariantCulture), switchesBefore.Split(',')));
                Assert.All(["199", "2202", "2204"], gid => Assert.Contains(gid, switchesBefore.Split(',')));
                Assert.All(["204", "218", "333", "421", "2204"], gid => Assert.Contains(gid, leasesBefore.Split(',')));
            },
            async db =>
            {
                switchesAfter = await ScalarAsync<string>(db.Admin, Switches);
                leasesAfter = await ScalarAsync<string>(db.Admin, Leases);
                Assert.Equal(
                    "crowd:100=1 window:100=1 window:2204=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, Rows));
            },
            V732,
            atLatest: async db => report = await ReconcileAsync(db));

        // The reconciliation first: a lease left without its switch is its GameHasItsSwitch violation.
        AssertReconciledClean(report);
        Assert.Equal(Without(switchesBefore!), switchesAfter);
        Assert.Equal(Without(leasesBefore!), leasesAfter);
        Assert.Contains("2204", leasesAfter!.Split(','));
    }

    /// <summary>
    /// Refused, with what stops it named, while an X2 gamble of Thần Tài Classic (204) or Hải Tặc (217) still plays (its credit in its
    /// escrow until the sweep pays it). The migration is one transaction: nothing of it stays.
    /// </summary>
    [Theory]
    [InlineData(204)]
    [InlineData(217)]
    public async Task V732_stops_on_an_x2_gamble_of_theirs_that_still_plays(short game)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughAsync(
            BeforeV732,
            owner => ExecuteAsync(owner, Gamble(game, status: 2)),
            _ => throw new InvalidOperationException("V732 went through"),
            V732));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Contains("still plays", postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>A gamble of theirs that ended, and one of Thần Tài WildPops (2204) that plays, do not stop it; both rows stay.</summary>
    [Fact]
    public async Task V732_goes_past_an_ended_gamble_of_theirs_and_a_playing_one_of_a_game_that_stays()
    {
        await fixture.MigrateThroughAsync(
            BeforeV732,
            async owner =>
            {
                await ExecuteAsync(owner, Gamble(204, status: 3));
                await ExecuteAsync(owner, Gamble(2204, status: 2));
            },
            async owner =>
            {
                Assert.Equal("204:3,2204:2", await ScalarAsync<string>(owner, "SELECT string_agg(game_id || ':' || status, ',' ORDER BY game_id) FROM game.slot_gamble"));
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.game_switch WHERE game_id IN ({string.Join(',', Removed)})"));
            },
            V732);
    }

    /// <summary>
    /// A gamble row of <paramref name="game"/>: 2 playing, 3 collected. A gamble is a player's: with the triggers off, so that the row
    /// needs no player of its own.
    /// </summary>
    private static string Gamble(short game, short status) =>
        $"""
        BEGIN;
        SET LOCAL session_replication_role = replica;
        INSERT INTO game.slot_gamble (id, game_id, player_id, spin_id, base, credit, step, status, collected_by, ended_at)
        VALUES ({game}, {game}, -1, {game}, 15000, 15000, 1, {status}, {(status == 3 ? "1" : "NULL")}, {(status == 2 ? "NULL" : "now()")});
        COMMIT;
        """;

    /// <summary>A list of games less the sixteen.</summary>
    private static string Without(string games) =>
        string.Join(',', games.Split(',').Where(gid => !Removed.Contains(short.Parse(gid, System.Globalization.CultureInfo.InvariantCulture))));

    /// <summary>A reconciliation of the whole database, as the worker runs it. Run at the end of the stream (the fixture's atLatest).</summary>
    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);

    /// <summary>The reconciliation ran at the end of the stream, over a ledger it saw, and found nothing.</summary>
    private static void AssertReconciledClean(ReconciliationReport? report)
    {
        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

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
