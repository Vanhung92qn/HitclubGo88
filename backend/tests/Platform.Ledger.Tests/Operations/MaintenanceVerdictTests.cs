using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.Retention;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What the admin's page "Bảo trì" warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15; <see cref="MaintenanceVerdict.OfPage"/>):
/// each threshold at its edge — the host report at 26 h, a compaction stuck after 1 h or not run for 26 h, the reconciliation dirty,
/// failed or quiet for 15 minutes, a retention table failed or not passed for 26 h, the database growing past 500 MB a day — the most
/// urgent first.
/// </summary>
public sealed class MaintenanceVerdictTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 21, 0, 0, TimeSpan.Zero);

    private static readonly HostDisk CalmDisk = new(92487929856, 73748566016, 18722586624);
    private static readonly HostDocker CalmDocker = new(10410000000, 168600000, 6040000000, 39970000000, 32600000000);

    [Fact]
    public void A_night_whose_runs_are_all_on_time_warns_of_nothing()
    {
        Assert.Empty(MaintenanceVerdict.OfPage(Calm()));
    }

    [Fact]
    public void The_host_report_is_stale_past_twenty_six_hours_and_missing_altogether_is_urgent_too()
    {
        Assert.DoesNotContain(MaintenanceVerdict.OfPage(Calm() with { Host = new MaintenanceHost(Now - TimeSpan.FromHours(26), CalmDisk, CalmDocker) }),
            a => a.Kind == MaintenanceVerdict.StaleReportKind);
        var stale = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Host = new MaintenanceHost(Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1), CalmDisk, CalmDocker) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.StaleReportKind, 26.0), (stale.Level, stale.Kind, stale.Amount));
        var none = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Host = null }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.NoReportKind), (none.Level, none.Kind));
        // A stale report still says what its numbers said.
        var full = MaintenanceVerdict.OfPage(Calm() with { Host = new MaintenanceHost(Now - TimeSpan.FromDays(3), new HostDisk(1_000, 900, 100), null) });
        Assert.Equal([MaintenanceVerdict.StaleReportKind, MaintenanceVerdict.DiskKind, MaintenanceVerdict.UnmeasuredKind], full.Select(a => a.Kind));
        Assert.Equal(HostReports.DockerGroup, full[2].Subject);
        // A report whose labelled containers could not be listed says so on the page too.
        var notListed = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Host = new MaintenanceHost(Now - TimeSpan.FromHours(1), CalmDisk, CalmDocker, ContainersListed: false) }));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.UnmeasuredKind, HostReports.ContainersGroup), (notListed.Level, notListed.Kind, notListed.Subject));
    }

    [Fact]
    public void A_compaction_is_stuck_after_an_hour_unfinished_and_stale_after_twenty_six_hours_without_a_run()
    {
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromMinutes(59), null) }));
        var stuck = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromMinutes(61), null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStuckKind), (stuck.Level, stuck.Kind));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromHours(26), Now - TimeSpan.FromHours(25)) }));
        var stale = Assert.Single(MaintenanceVerdict.OfPage(Calm() with
        {
            Compaction = new MaintenanceCompaction(Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1), Now - TimeSpan.FromHours(25)),
        }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStaleKind), (stale.Level, stale.Kind));
        Assert.Equal(MaintenanceVerdict.CompactionStaleKind, Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Compaction = null })).Kind);
    }

    [Fact]
    public void A_reconciliation_that_failed_or_is_not_clean_or_is_quiet_for_fifteen_minutes_is_urgent()
    {
        var failed = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(1), false, 0, "timeout") }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileFailedKind, "timeout"), (failed.Level, failed.Kind, failed.Subject));
        var dirty = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(1), false, 3, null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileDirtyKind, 3.0), (dirty.Level, dirty.Kind, dirty.Amount));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(15), true, 0, null) }));
        var quiet = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1), true, 0, null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileStaleKind), (quiet.Level, quiet.Kind));
        Assert.Equal(MaintenanceVerdict.ReconcileStaleKind, Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = null })).Kind);
    }

    [Fact]
    public void A_retention_table_failed_or_not_passed_for_twenty_six_hours_is_a_warning_named_by_its_table()
    {
        var families = DataRetention.Families.Select(f => f.Name).ToList();
        MaintenanceFacts With(MaintenanceRetention changed) =>
            Calm() with { Retention = [.. families.Select(f => f == changed.Family ? changed : new MaintenanceRetention(f, Now - TimeSpan.FromHours(16), null))] };

        var failed = Assert.Single(MaintenanceVerdict.OfPage(With(new MaintenanceRetention("live_round", Now - TimeSpan.FromHours(16), "timeout"))));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.RetentionFailedKind, "live_round"), (failed.Level, failed.Kind, failed.Subject));
        Assert.Empty(MaintenanceVerdict.OfPage(With(new MaintenanceRetention("chat_message", Now - TimeSpan.FromHours(26), null))));
        var stale = Assert.Single(MaintenanceVerdict.OfPage(With(new MaintenanceRetention("chat_message", Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1), null))));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.RetentionStaleKind, "chat_message"), (stale.Level, stale.Kind, stale.Subject));
        var never = MaintenanceVerdict.OfPage(Calm() with { Retention = [] });
        Assert.Equal(families, never.Select(a => a.Subject));
        Assert.All(never, a => Assert.Equal(MaintenanceVerdict.RetentionStaleKind, a.Kind));
    }

    [Fact]
    public void The_database_growing_past_half_a_gigabyte_a_day_is_a_warning_told_over_a_day_at_least()
    {
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { DbGrowthPerDay = 500_000_000 }));
        var growth = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { DbGrowthPerDay = 500_000_001 }));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.DbGrowthKind), (growth.Level, growth.Kind));

        // The newest report against the newest one at least 20 h older — about the last day: 0.6 GB in it, whatever came before; one night's
        // surge is not averaged away over two weeks (the review of step 15).
        Assert.Equal(600_000_000, MaintenanceVerdict.GrowthPerDay([(Now, 7_000_000_000), (Now.AddDays(-1), 6_400_000_000), (Now.AddDays(-2), 5_000_000_000)]));
        Assert.Equal(6_000_000_000, MaintenanceVerdict.GrowthPerDay([(Now, 12_000_000_000), (Now.AddDays(-1), 6_000_000_000), (Now.AddDays(-13), 6_000_000_000)]));
        // Two reports of one night say nothing of a day.
        Assert.Null(MaintenanceVerdict.GrowthPerDay([(Now, 7_000_000_000), (Now.AddHours(-19), 5_000_000_000)]));
        Assert.Null(MaintenanceVerdict.GrowthPerDay([(Now, 7_000_000_000)]));
        Assert.Equal(-100_000_000, MaintenanceVerdict.GrowthPerDay([(Now, 5_000_000_000), (Now.AddDays(-1), 5_100_000_000)]));
    }

    [Fact]
    public void The_most_urgent_come_first_whatever_they_are_about()
    {
        // Told in the order host, compaction, reconciliation, retention, growth: the disk's warning comes before the reconciliation's
        // urgent alert there, and after it here.
        var alerts = MaintenanceVerdict.OfPage(Calm() with
        {
            Host = new MaintenanceHost(Now - TimeSpan.FromHours(1), new HostDisk(1_000, 750, 250), new HostDocker(0, 0, 0, 0, 0)),
            Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(1), false, 1, null),
            DbGrowthPerDay = 900_000_000,
        });

        Assert.Equal(
            [(AlertLevel.Urgent, MaintenanceVerdict.ReconcileDirtyKind), (AlertLevel.Warning, MaintenanceVerdict.DiskKind), (AlertLevel.Warning, MaintenanceVerdict.DbGrowthKind)],
            alerts.Select(a => (a.Level, a.Kind)));
    }

    private static MaintenanceFacts Calm() => new(
        Now,
        new MaintenanceHost(Now - TimeSpan.FromHours(1), CalmDisk, CalmDocker),
        new MaintenanceCompaction(Now - TimeSpan.FromHours(16), Now - TimeSpan.FromHours(16) + TimeSpan.FromMinutes(1)),
        new MaintenanceReconcile(Now - TimeSpan.FromMinutes(2), true, 0, null),
        [.. DataRetention.Families.Select(f => new MaintenanceRetention(f.Name, Now - TimeSpan.FromHours(16), null))],
        12_000_000);
}
