using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Where the windows of the round checks open (step M5b, option C; LedgerReconciler.Window.cs): at the earlier of now and the last run that
/// completed — failed IS NULL, clean or not — less their two hours, at every run; with no run completed and kept, nowhere: every round is
/// read. On one database, a round of each window three hours old with a break in it: a crowd round with a pool's bet without its chunk
/// (<see cref="ReconciliationCheck.CrowdShownAsItBet"/>, read by when it opened) and an MD5 round settled with its book rewritten since
/// (<see cref="ReconciliationCheck.Md5BookIsItsBets"/>, read by when it ended; its fund's entries dated back with it). A run reads them
/// back when no run completed in the meantime — and says so in a notice, naming the last run that completed, when one is kept.
/// </summary>
public sealed class ReconciliationWindowTests(PostgresFixture fixture)
{
    /// <summary>The runs report.reconcile_run holds when the run under test starts.</summary>
    public enum Runs
    {
        /// <summary>None: a new database, or none in the 7 days the rows are kept.</summary>
        None,

        /// <summary>One run completed (clean) four hours ago: the worker was stopped since.</summary>
        CompletedHoursAgo,

        /// <summary>That one, and one completed five minutes ago: runs as they go.</summary>
        CompletedThenCompletedNow,

        /// <summary>That one, and one that FAILED five minutes ago: it read nothing, and does not narrow the windows.</summary>
        CompletedThenFailedNow,

        /// <summary>That one, and one that completed with a violation five minutes ago: it read its windows whole.</summary>
        CompletedThenDirtyNow,
    }

    private const string WindowNotice = "windows of the round checks";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Runs.None, true)]
    [InlineData(Runs.CompletedHoursAgo, true)]
    [InlineData(Runs.CompletedThenCompletedNow, false)]
    [InlineData(Runs.CompletedThenFailedNow, true)]
    [InlineData(Runs.CompletedThenDirtyNow, false)]
    public async Task The_windows_reach_back_to_the_last_run_that_completed_and_read_every_round_when_none_is_kept(Runs runs, bool readBack)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (md5, settled, crowd) = await AgedBreaksAsync(db);

        long? hoursAgo = runs == Runs.None ? null : await ReconcileRunRows.CompletedAsync(db, "4 hours");
        switch (runs)
        {
            case Runs.CompletedThenCompletedNow:
                await ReconcileRunRows.CompletedAsync(db, "5 minutes");
                break;
            case Runs.CompletedThenFailedNow:
                await ReconcileRunRows.FailedAsync(db, "5 minutes");
                break;
            case Runs.CompletedThenDirtyNow:
                await ReconcileRunRows.CompletedAsync(db, "5 minutes", clean: false);
                break;
        }

        var report = await md5.ReconcileAsync(Ct);

        Assert.Equal((readBack, readBack), Reported(report, crowd, settled));
        var notices = report.Notices.Where(n => n.Detail.Contains(WindowNotice, StringComparison.Ordinal)).ToList();
        if (!readBack || hoursAgo is null)
        {
            Assert.Empty(notices); // none kept: no run to name
        }
        else
        {
            var wide = Assert.Single(notices);
            Assert.Equal(hoursAgo, wide.Subject);
            Assert.StartsWith($"the windows of the round checks open 2 hours before run {hoursAgo}, the last that completed", wide.Detail, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A round of each window with a break in it, both seen by a run while they are recent, then three hours old: a crowd round with a
    /// pool's bet without its chunk, and an MD5 round settled with its book rewritten since, its fund's entries dated back with it.
    /// </summary>
    internal static async Task<(TaiXiuMd5World Md5, long Md5Round, long CrowdRound)> AgedBreaksAsync(TestDatabase db)
    {
        var (md5, settled) = await SettledMd5RoundAsync(db);
        var (crowdWorld, crowd, _, players) = await CrowdReconciliationTests.RoundWithPoolsAsync(db);
        await CrowdReconciliationTests.BetAsync(crowdWorld, crowd.Id, players.Xiu, Side.Xiu, Guid.NewGuid(), 30_000); // no chunk

        // Both seen while they are recent, whatever the runs: what the cases read back is there to be read.
        Assert.Equal((true, true), Reported(await md5.ReconcileAsync(Ct), crowd.Id, settled));

        await md5.CorruptAsync(
            $"""
            UPDATE game.round
               SET opens_at = opens_at - interval '3 hours', closes_at = closes_at - interval '3 hours',
                   closed_at = closed_at - interval '3 hours', settled_at = settled_at - interval '3 hours'
             WHERE id = {settled};
            UPDATE ledger.entry SET created_at = created_at - interval '3 hours'
             WHERE account_id IN (SELECT account_id FROM game.house_fund)
               AND transaction_id IN (SELECT id FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.GameRound} AND reference_id = {settled});
            UPDATE game.round SET opens_at = opens_at - interval '3 hours', closes_at = closes_at - interval '3 hours' WHERE id = {crowd.Id};
            """,
            Ct);
        return (md5, settled, crowd.Id);
    }

    /// <summary>Whether the run reports the crowd round's break and the MD5 round's.</summary>
    internal static (bool Crowd, bool Md5) Reported(ReconciliationReport report, long crowd, long md5) =>
        (report.Violations.Any(v => v.Check == ReconciliationCheck.CrowdShownAsItBet && v.Subject == crowd),
         report.Violations.Any(v => v.Check == ReconciliationCheck.Md5BookIsItsBets && v.Subject == md5));

    /// <summary>An MD5 round with a bet, settled, and its book rewritten since (as a bug would, past V603's triggers).</summary>
    private static async Task<(TaiXiuMd5World World, long Round)> SettledMd5RoundAsync(TestDatabase db)
    {
        var world = new TaiXiuMd5World(db);
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var round = (await world.OpenAsync(lease, Ct)).Id;
        Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct)).Taken);
        await world.CloseAsync(lease, round, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));
        await world.CorruptAsync($"UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {round}", Ct);
        return (world, round);
    }
}
