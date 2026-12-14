using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Retention;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What the admin's page "Bảo trì" warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15; <see cref="MaintenanceVerdict.OfPage"/>):
/// each threshold at its edge — the host report at 26 h, a compaction stuck after 1 h or not run for 26 h, the reconciliation dirty,
/// failed or quiet past what a deploy during the longest run leaves (25 minutes), a retention table failed or not passed for 26 h,
/// the database growing past 500 MB a day — the most urgent first. And the compaction by its attempts (V514, §14): what the newest one
/// that tells of it ended with, done partly twice in a row, no real one for 26 h, a run not finished that died (no session holds the
/// lock) after 2 minutes.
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
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromMinutes(59), null, null) }));
        var stuck = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromMinutes(61), null, null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStuckKind), (stuck.Level, stuck.Kind));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = new MaintenanceCompaction(Now - TimeSpan.FromHours(26), Now - TimeSpan.FromHours(25), null) }));
        var stale = Assert.Single(MaintenanceVerdict.OfPage(Calm() with
        {
            Compaction = new MaintenanceCompaction(Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1), Now - TimeSpan.FromHours(25), null),
        }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStaleKind, MaintenanceVerdict.StaleByRuns), (stale.Level, stale.Kind, stale.Subject));
        var never = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Compaction = null }));
        Assert.Equal((MaintenanceVerdict.CompactionStaleKind, (double?)null), (never.Kind, never.Amount));
    }

    /// <summary>
    /// Once there are attempts, the compaction is as old as its newest real attempt that ran: a night with nothing to compact opens no run
    /// but writes one, so an old run says nothing — and 26 h without one is urgent.
    /// </summary>
    [Fact]
    public void A_compaction_is_stale_after_twenty_six_hours_without_an_attempt_that_ran_whatever_its_newest_run()
    {
        var oldRun = new MaintenanceCompaction(Now - TimeSpan.FromDays(3), Now - TimeSpan.FromDays(3) + TimeSpan.FromMinutes(2), null);
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = oldRun, TellingAttempts = [Attempt(16, CompactionAttempts.Done)] }));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Compaction = oldRun, TellingAttempts = [Attempt(26, CompactionAttempts.Done)] }));
        var stale = Assert.Single(MaintenanceVerdict.OfPage(Calm() with
        {
            Compaction = oldRun,
            TellingAttempts = [new MaintenanceAttempt(Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1), CompactionAttempts.Done, null, null, false)],
        }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStaleKind, 26.0, MaintenanceVerdict.StaleByAttempts),
            (stale.Level, stale.Kind, stale.Amount, stale.Subject));
        // A run of today does not make up for an attempt missing since: the attempts judge, once there are any.
        Assert.Equal(MaintenanceVerdict.CompactionStaleKind, Assert.Single(MaintenanceVerdict.OfPage(Calm() with
        {
            TellingAttempts = [Attempt(30, CompactionAttempts.Done)],
        })).Kind);
    }

    /// <summary>
    /// What the newest attempt that tells of the compaction ended with: done but not clean, refused because the books did not reconcile,
    /// failed — urgent, saying what it said; done partly — urgent at once when a kind of round stopped in it (V557: it threw before, urgent),
    /// a warning when the card tables alone did, urgent when the one before it was done partly too; done — nothing. An older one says
    /// nothing more.
    /// </summary>
    [Fact]
    public void The_newest_attempt_that_tells_says_what_is_wrong_and_done_partly_twice_is_urgent()
    {
        MaintenanceAlert Only(params MaintenanceAttempt[] telling) => Assert.Single(MaintenanceVerdict.OfPage(Calm() with { TellingAttempts = telling }));

        var notClean = Only(Attempt(2, CompactionAttempts.DoneNotClean, why: "1 violations of the books after it: x"));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionNotCleanKind, "1 violations of the books after it: x"), (notClean.Level, notClean.Kind, notClean.Subject));
        var books = Only(Attempt(2, CompactionAttempts.Refused, CompactionAttempts.BooksNotClean, "the books do not reconcile (3 violations)"));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionRefusedKind), (books.Level, books.Kind));
        var failed = Only(Attempt(2, CompactionAttempts.Failed, why: "PostgresException 57014"));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionFailedKind, "PostgresException 57014"), (failed.Level, failed.Kind, failed.Subject));

        var once = Only(Attempt(2, CompactionAttempts.DonePartly, why: "card tables"), Attempt(26, CompactionAttempts.Done));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.CompactionPartlyKind, 1.0), (once.Level, once.Kind, once.Amount));
        var twice = Only(Attempt(2, CompactionAttempts.DonePartly, why: "card tables"), Attempt(25, CompactionAttempts.DonePartly, why: "card tables"));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionPartlyKind, 2.0), (twice.Level, twice.Kind, twice.Amount));
        var alone = Only(Attempt(2, CompactionAttempts.DonePartly, why: "card tables"));
        Assert.Equal(AlertLevel.Warning, alone.Level);
        const string Stopped = "trenduoi rounds stopped after 0 batches — LDG08 x";
        var kinds = Only(Attempt(2, CompactionAttempts.DonePartly, why: Stopped, kindsStopped: true), Attempt(26, CompactionAttempts.Done));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionPartlyKind, Stopped, 1.0), (kinds.Level, kinds.Kind, kinds.Subject, kinds.Amount));
        Assert.Equal(AlertLevel.Urgent, Only(Attempt(2, CompactionAttempts.DonePartly, why: Stopped, kindsStopped: true)).Level);

        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { TellingAttempts = [Attempt(2, CompactionAttempts.Done), Attempt(25, CompactionAttempts.Failed, why: "x")] }));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { TellingAttempts = [Attempt(2, CompactionAttempts.Done), Attempt(25, CompactionAttempts.DonePartly, why: "x")] }));
        // Refused for the lock is never judged — the page does not hand one over; were it there, it would still say nothing.
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { TellingAttempts = [Attempt(2, CompactionAttempts.Refused, CompactionAttempts.LockHeld, "held")] }));
    }

    /// <summary>
    /// A run not finished: when no session holds the lock COMPACT1, it stopped mid-way — urgent once 2 minutes old (a run takes the lock
    /// before it opens its row; the margin is for the page's two reads); when one does, it runs, stuck after an hour; not known (no page
    /// read it), stuck after an hour as step 15 said. A finished run says nothing whoever holds the lock.
    /// </summary>
    [Fact]
    public void A_run_not_finished_died_when_no_session_holds_the_lock_and_is_stuck_after_an_hour_when_one_does()
    {
        MaintenanceFacts Run(TimeSpan age, bool? lockHeld, bool finished = false, bool ended = false) => Calm() with
        {
            Compaction = new MaintenanceCompaction(
                Now - age, finished ? Now - age + TimeSpan.FromSeconds(30) : null, ended ? Now - age + TimeSpan.FromSeconds(30) : null),
            CompactionLockHeld = lockHeld,
        };

        var died = Assert.Single(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1), lockHeld: false)));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionDiedKind, 2.0), (died.Level, died.Kind, died.Amount));
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(2), lockHeld: false)));
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(59), lockHeld: true)));
        var stuck = Assert.Single(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(61), lockHeld: true)));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.CompactionStuckKind), (stuck.Level, stuck.Kind));
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(30), lockHeld: null)));
        Assert.Equal(MaintenanceVerdict.CompactionStuckKind, Assert.Single(MaintenanceVerdict.OfPage(Run(TimeSpan.FromMinutes(61), lockHeld: null))).Kind);
        Assert.Equal(MaintenanceVerdict.CompactionDiedKind, Assert.Single(MaintenanceVerdict.OfPage(Run(TimeSpan.FromHours(3), lockHeld: false))).Kind);
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromHours(3), lockHeld: false, finished: true)));
        // Ended partly, or found abandoned (V557): over, not dead — its attempt says what went wrong.
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromHours(3), lockHeld: false, ended: true)));
        Assert.Empty(MaintenanceVerdict.OfPage(Run(TimeSpan.FromHours(3), lockHeld: true, ended: true)));
        Assert.Equal(2.0, MaintenanceVerdict.Thresholds.CompactionDeadAfterMinutes);
    }

    [Fact]
    public void A_reconciliation_that_failed_or_is_not_clean_or_is_quiet_past_its_threshold_is_urgent()
    {
        var failed = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(1), false, 0, "timeout") }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileFailedKind, "timeout"), (failed.Level, failed.Kind, failed.Subject));
        var dirty = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - TimeSpan.FromMinutes(1), false, 3, null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileDirtyKind, 3.0), (dirty.Level, dirty.Kind, dirty.Amount));
        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - MaintenanceVerdict.ReconcileStale, true, 0, null) }));
        var quiet = Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - MaintenanceVerdict.ReconcileStale - TimeSpan.FromSeconds(1), true, 0, null) }));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.ReconcileStaleKind), (quiet.Level, quiet.Kind));
        Assert.Equal(MaintenanceVerdict.ReconcileStaleKind, Assert.Single(MaintenanceVerdict.OfPage(Calm() with { Reconcile = null })).Kind);
    }

    /// <summary>
    /// A deploy during the longest run is not a quiet reconciliation: the last run kept, the pause after it, a run of 449 s (the longest
    /// seen, 2026-12-14) the old worker's stop cuts short at its very end, a minute of downtime, the new worker's first-run delay, then a
    /// whole run of 449 s — and only then a run kept. The job's own defaults. At 15 minutes this was an urgent alert (~23 minutes).
    /// </summary>
    [Fact]
    public void A_deploy_during_the_longest_run_is_not_a_quiet_reconciliation()
    {
        var job = new ReconciliationOptions();
        var longest = TimeSpan.FromSeconds(449);
        var gap = job.Interval + longest + TimeSpan.FromMinutes(1) + job.FirstRunDelay + longest;

        Assert.Empty(MaintenanceVerdict.OfPage(Calm() with { Reconcile = new MaintenanceReconcile(Now - gap, true, 0, null) }));
        Assert.Equal(TimeSpan.FromMinutes(25), MaintenanceVerdict.ReconcileStale);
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

    /// <summary>
    /// The page "Tác vụ nền" (V560, §20): the oldest order of a task waiting past 15 minutes, the newest found lost within 24 h — a warning
    /// each, named by its task; a paused schedule, a warning that replaces that task's staleness — and only that task's, and only its
    /// staleness: a paused compaction that failed still says so.
    /// </summary>
    [Fact]
    public void An_order_waiting_or_lost_and_a_paused_schedule_are_warnings_and_a_pause_tells_its_task_s_staleness_instead()
    {
        MaintenanceOrderAt At(string task, TimeSpan ago) => new(task, Now - ago);
        IReadOnlyList<MaintenanceAlert> Of(MaintenanceOrders orders, MaintenanceFacts? facts = null) =>
            MaintenanceVerdict.OfPage((facts ?? Calm()) with { Orders = orders });

        Assert.Empty(Of(new([At("compaction", TimeSpan.FromMinutes(15))], [], [])));
        var waiting = Assert.Single(Of(new([At("retention", TimeSpan.FromMinutes(3)), At("retention", TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(6))], [], [])));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.OrderWaitingKind, "retention", 15.1), (waiting.Level, waiting.Kind, waiting.Subject, waiting.Amount));
        Assert.Equal(["compaction", "retention"], Of(new([At("compaction", TimeSpan.FromHours(1)), At("retention", TimeSpan.FromHours(2))], [], [])).Select(a => a.Subject));

        Assert.Empty(Of(new([], [At("compaction", TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1))], [])));
        var lost = Assert.Single(Of(new([], [At("compaction", TimeSpan.FromHours(20)), At("compaction", TimeSpan.FromHours(3))], [])));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.OrderLostKind, "compaction", 3.0), (lost.Level, lost.Kind, lost.Subject, lost.Amount));

        // Nothing run for days: the compaction's staleness is its pause's to tell, the retention's stays — every table of it.
        var stale = Calm() with { Compaction = null, Retention = [] };
        var compactionPaused = Of(new([], [], [At("compaction", TimeSpan.FromHours(50))]), stale);
        Assert.DoesNotContain(compactionPaused, a => a.Kind == MaintenanceVerdict.CompactionStaleKind);
        Assert.Equal(DataRetention.Families.Length, compactionPaused.Count(a => a.Kind == MaintenanceVerdict.RetentionStaleKind));
        var paused = Assert.Single(compactionPaused, a => a.Kind == MaintenanceVerdict.TaskPausedKind);
        Assert.Equal((AlertLevel.Warning, "compaction", 50.0), (paused.Level, paused.Subject, paused.Amount));
        var retentionPaused = Of(new([], [], [At("retention", TimeSpan.FromMinutes(30))]), stale);
        Assert.DoesNotContain(retentionPaused, a => a.Kind == MaintenanceVerdict.RetentionStaleKind);
        Assert.Equal(
            [(AlertLevel.Urgent, MaintenanceVerdict.CompactionStaleKind), (AlertLevel.Warning, MaintenanceVerdict.TaskPausedKind)],
            retentionPaused.Select(a => (a.Level, a.Kind)));
        // A pause hides the staleness alone: what the newest attempt said is still told.
        var failed = Of(new([], [], [At("compaction", TimeSpan.FromHours(5))]), Calm() with { TellingAttempts = [Attempt(2, CompactionAttempts.Failed, why: "PostgresException 57014")] });
        Assert.Equal([MaintenanceVerdict.CompactionFailedKind, MaintenanceVerdict.TaskPausedKind], failed.Select(a => a.Kind));

        Assert.Equal((15.0, 24.0), (MaintenanceVerdict.Thresholds.OrderWaitingMinutes, MaintenanceVerdict.Thresholds.OrderLostHours));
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

    /// <summary>An attempt that ended <paramref name="hoursAgo"/> hours before <see cref="Now"/>.</summary>
    private static MaintenanceAttempt Attempt(double hoursAgo, short verdict, short? refusal = null, string? why = null, bool kindsStopped = false) =>
        new(Now - TimeSpan.FromHours(hoursAgo), verdict, refusal, why, kindsStopped);

    private static MaintenanceFacts Calm() => new(
        Now,
        new MaintenanceHost(Now - TimeSpan.FromHours(1), CalmDisk, CalmDocker),
        new MaintenanceCompaction(Now - TimeSpan.FromHours(16), Now - TimeSpan.FromHours(16) + TimeSpan.FromMinutes(1), null),
        new MaintenanceReconcile(Now - TimeSpan.FromMinutes(2), true, 0, null),
        [.. DataRetention.Families.Select(f => new MaintenanceRetention(f.Name, Now - TimeSpan.FromHours(16), null))],
        12_000_000);
}
