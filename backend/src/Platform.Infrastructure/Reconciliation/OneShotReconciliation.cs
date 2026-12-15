using System.Globalization;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// One reconciliation for a command line — the worker's <c>reconcile</c>, which deploy/scripts/load.sh runs once a load run
/// has ended (docs/THIET-KE-P5.md §7, V5–V7 and V16): <see cref="LedgerReconciler"/> once, its outcome in ONE line on the
/// output, in the words of the reconciler's own log lines, every violation on the error stream, and an exit code a script
/// branches on. A run that could not happen is never a clean one: it has its own code. It keeps no row in report.reconcile_run, as
/// before step M5c: the load tooling's and the drills' runs move none of the windows the rows open (LedgerReconciler.Window.cs), and
/// show on no admin page. The operator's catch-up, which keeps its row, is <see cref="CatchUpReconciliation"/>.
/// </summary>
public static class OneShotReconciliation
{
    /// <summary>No violation.</summary>
    public const int Clean = 0;

    /// <summary>At least one violation; each is on the error stream.</summary>
    public const int NotClean = 1;

    /// <summary>The checks could not run: the database out of reach, a timeout, settings out of range.</summary>
    public const int CouldNotRun = 2;

    /// <summary>Runs the reconciler once and says what it found. Never throws: what it meets is the third exit code.</summary>
    public static async Task<int> RunAsync(LedgerReconciler reconciler, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reconciler);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        ReconciliationReport report;
        try
        {
            report = await reconciler.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await output.WriteLineAsync(CouldNotRunLine(ex)).ConfigureAwait(false);
            return CouldNotRun;
        }

        return await SayAsync(report, output, errors).ConfigureAwait(false);
    }

    /// <summary>What a run that ended says: its notices and violations on the error stream, its one line; <see cref="Clean"/> or <see cref="NotClean"/>.</summary>
    internal static async Task<int> SayAsync(ReconciliationReport report, TextWriter output, TextWriter errors)
    {
        // What the run says beside its verdict (a game left closed by its switch): on the error stream, whatever the verdict.
        foreach (var notice in report.Notices)
        {
            await errors.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"Reconciliation notice (subject {notice.Subject}): {notice.Detail}")).ConfigureAwait(false);
        }

        var examined = string.Create(
            CultureInfo.InvariantCulture,
            $"{report.AccountsExamined} accounts, {report.TransactionsExamined} transactions, {report.EntriesExamined} entries; outbox {report.Outbox.PendingCount} pending, oldest {report.Outbox.OldestPendingAge}");
        if (report.IsClean)
        {
            await output.WriteLineAsync($"Reconciliation clean: examined {examined}").ConfigureAwait(false);
            return Clean;
        }

        foreach (var violation in report.Violations)
        {
            await errors.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"Reconciliation violation of {violation.Check} (subject {violation.Subject}): {violation.Detail}")).ConfigureAwait(false);
        }

        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Reconciliation NOT clean: {report.Violations.Count} violations after examining {examined}")).ConfigureAwait(false);
        return NotClean;
    }

    /// <summary>The one line of a run that could not happen: why, without a stack trace and without a connection string.</summary>
    public static string CouldNotRunLine(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return $"Reconciliation could not run, so the ledger is NOT known to be consistent: {DatabaseErrors.Describe(exception)}";
    }
}
