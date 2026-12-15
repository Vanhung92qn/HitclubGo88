using System.Globalization;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The worker's reconcile-catch-up (step M5c; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 6, docs/VAN-HANH.md): the operator's way
/// out when the round checks' windows reach back further than a run every 5 minutes reads in its 2 minutes a statement — a worker stopped
/// for hours or days, or its runs failing that long — so that every such run fails and none moves them (LedgerReconciler.Window.cs). One
/// run of the same reconciler, the same checks and the same windows, given <see cref="LedgerReconciler.CatchUpLimit"/> for the whole run
/// and for each statement; then kept in report.reconcile_run as the periodic job keeps its runs (<see cref="ReconcileRunStore"/>): a run
/// that completed moves the windows, one that could not run is kept as that and moves nothing.
/// </summary>
/// <remarks>
/// It races nothing: its transaction is read-only, its row is a row of its own, and a run sees no row committed after its snapshot — it
/// opens its windows at an older run, wider, never narrower. Its row carries one notice more (<see cref="RunByNotice"/>), so that the
/// admin's pages tell it from the job's runs. Its exit codes are <see cref="OneShotReconciliation"/>'s, and <see cref="KeptNotKnown"/>.
/// </remarks>
public static class CatchUpReconciliation
{
    /// <summary>The worker's command: its table reads Platform.Worker's ReconcileCatchUpCommand.Name, which tools/test_worker_commands.py holds to this one.</summary>
    public const string Name = "reconcile-catch-up";

    /// <summary>
    /// The run ended — its line says clean or not — but whether report.reconcile_run kept it is NOT known: writing its row failed, and a
    /// write may fail after the server committed it (CLAUDE.md rule 10). Not "not kept": the windows may have moved, or not. Look for its
    /// row (the newest, its notice naming this command), or run it again: a second row is harmless. Before
    /// <see cref="OneShotReconciliation.NotClean"/>: what to do first is to find out about the row.
    /// </summary>
    public const int KeptNotKnown = 3;

    /// <summary>
    /// The notice its row carries beside the run's own: by what, allowed how long. Without a word of the window notice's (the portal
    /// lead counts runs by it after a deploy) and without "slot" (the slot page shows the notices that say it).
    /// </summary>
    public static string RunByNotice(TimeSpan limit) => string.Create(
        CultureInfo.InvariantCulture,
        $"run by the worker's {Name}, an operator's one run: it, and each of its statements, allowed {limit:c} (a run every 5 minutes allows each statement {LedgerReconciler.StatementTimeout:c})");

    /// <summary>
    /// Runs <paramref name="reconciler"/> once — given its own <see cref="LedgerReconciler.StatementLimit"/> for the whole run, as for each
    /// statement — says what it found as <see cref="OneShotReconciliation"/> does, then keeps it in <paramref name="runs"/>. Never throws.
    /// </summary>
    /// <param name="timeProvider">What the whole run's limit is counted by. Its statements' own limit is the server's and the connection's.</param>
    /// <param name="cancellationToken">The command's own; the run is given up at its limit besides. The row is written under this one alone.</param>
    public static async Task<int> RunAsync(
        LedgerReconciler reconciler, ReconcileRunStore runs, TimeProvider timeProvider, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reconciler);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        ReconciliationReport report;
        // The whole run's limit, which keeps the windows' invariant (LedgerReconciler.CatchUpLimit): each statement's alone would not —
        // some 235 statements, each allowed as long.
        using (var limit = new CancellationTokenSource(reconciler.StatementLimit, timeProvider))
        using (var given = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token))
        {
            try
            {
                report = await reconciler.RunAsync(given.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await output.WriteLineAsync(OneShotReconciliation.CouldNotRunLine(ex)).ConfigureAwait(false);
                // Kept as the periodic job keeps its: the kind alone. A failed row moves no window, kept or not.
                try
                {
                    await runs.WriteFailedAsync(ex.GetType().Name, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception notKept)
                {
                    await errors.WriteLineAsync(
                        $"Reconciliation catch-up: whether report.reconcile_run kept the run that could not run is not known ({DatabaseErrors.Describe(notKept)}); it moves no window either way")
                        .ConfigureAwait(false);
                }

                return OneShotReconciliation.CouldNotRun;
            }
        }

        report = report with { Notices = [.. report.Notices, new ReconciliationNotice(null, RunByNotice(reconciler.StatementLimit))] };
        var verdict = await OneShotReconciliation.SayAsync(report, output, errors).ConfigureAwait(false);
        try
        {
            await runs.WriteAsync(report, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await output.WriteLineAsync(
                $"Reconciliation catch-up: whether report.reconcile_run kept this run is NOT known ({DatabaseErrors.Describe(ex)}): the round checks' windows may not have moved — look for its row, or run it again")
                .ConfigureAwait(false);
            return KeptNotKnown;
        }

        return verdict;
    }
}
