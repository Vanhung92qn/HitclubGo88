using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// The worker's <c>ledger-compact --by &lt;name&gt; [--dry-run]</c> (docs/THIET-KE-P7B.md §8): one
/// <see cref="LedgerCompactor"/> run, its outcome in ONE JSON line on the output, what a person must read on the error
/// stream. Exit codes a script branches on: <see cref="Done"/>, <see cref="DoneNotClean"/>, <see cref="DonePartly"/>,
/// <see cref="Refused"/>, <see cref="CouldNotRun"/>.
/// </summary>
public static class CompactionCommand
{
    public const string Name = "ledger-compact";

    /// <summary>Done (or planned, for a dry run); the books reconcile after it.</summary>
    public const int Done = 0;

    /// <summary>Done, and the reconciliation after it found violations of the books: look at once.</summary>
    public const int DoneNotClean = 1;

    /// <summary>
    /// Done, the books reconcile — but partly: a kind of round stopped at a batch (named, with what the database said; the run ended
    /// partly, not finished — V557), or the closed card tables stopped at a batch (refused, or no clean answer to its COMMIT: its tables
    /// are named), or were not asked at all (their indexes not ready): look at them.
    /// </summary>
    public const int DonePartly = 2;

    /// <summary>Nothing was changed: another compaction runs, or the books did not reconcile before it.</summary>
    public const int Refused = 3;

    /// <summary>Arguments it refuses, or the database could not be asked to the end: batches committed before stay, whole.</summary>
    public const int CouldNotRun = 4;

    public const string Usage = $"usage: {Name} --by <name> [--dry-run]   (who asks: 1 to 100 characters, kept with the run)";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> RunAsync(LedgerCompactor compactor, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(compactor);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (!TryRead(arguments, out var by, out var dryRun))
        {
            await errors.WriteLineAsync(Usage).ConfigureAwait(false);
            return CouldNotRun;
        }

        CompactionSummary summary;
        try
        {
            summary = await compactor.RunAsync(by, dryRun, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync(
                $"{Name} could not run to its end: {DatabaseErrors.Describe(ex)}. Batches committed before it stay committed, whole; run it again to go on.")
                .ConfigureAwait(false);
            return CouldNotRun;
        }

        await output.WriteLineAsync(LineOf(summary, by, dryRun).ToJsonString(Compact)).ConfigureAwait(false);
        if (!summary.AttemptRecorded)
        {
            // The command has no log: what the worker's log says of a row not written is said here (its outcome and exit code stand).
            await errors.WriteLineAsync(
                $"{Name}: its row of report.compaction_attempt could not be written — the page Bảo trì does not see this attempt; the outcome above stands")
                .ConfigureAwait(false);
        }

        switch (summary.Verdict)
        {
            case CompactionVerdict.Refused:
                await errors.WriteLineAsync($"{Name}: refused, nothing was changed — {summary.Refusal}").ConfigureAwait(false);
                foreach (var violation in summary.Before?.FirstBooksViolations ?? [])
                {
                    await errors.WriteLineAsync($"  {violation}").ConfigureAwait(false);
                }

                return Refused;
            case CompactionVerdict.DoneNotClean:
                await errors.WriteLineAsync($"{Name}: done, but the books do NOT reconcile after it ({summary.After?.BooksViolations} violations):").ConfigureAwait(false);
                foreach (var violation in summary.After?.FirstBooksViolations ?? [])
                {
                    await errors.WriteLineAsync($"  {violation}").ConfigureAwait(false);
                }

                return DoneNotClean;
            case CompactionVerdict.DonePartly:
                foreach (var kind in summary.FailedKinds)
                {
                    await errors.WriteLineAsync(
                        $"{Name}: done PARTLY — the {kind.Game} rounds stopped after {kind.Batches} batches, and no more of them: {kind.Failed}. Run {summary.RunId} ended partly, not finished; run it again to go on")
                        .ConfigureAwait(false);
                }

                if (summary.Tables?.Failed is { } tables)
                {
                    await TellTablesAsync(tables, errors).ConfigureAwait(false);
                }

                return DonePartly;
            default:
                return Done;
        }
    }

    /// <summary>What the error stream says of the card tables that stopped.</summary>
    private static async Task TellTablesAsync(CardTablesFailure failed, TextWriter errors)
    {
        if (failed.Kind == CardTablesFailureKind.NotReady)
        {
            await errors.WriteLineAsync($"{Name}: done, but no closed card table was compacted: {failed.Why}").ConfigureAwait(false);
        }
        else if (failed.Tables.Count == 0)
        {
            await errors.WriteLineAsync($"{Name}: done, but the closed card tables could not be read, and none was compacted: {failed.Why}")
                .ConfigureAwait(false);
        }
        else
        {
            await errors.WriteLineAsync(
                $"{Name}: done, but a batch of {failed.Tables.Count} closed card tables {failed.Said}, and no more of them: {failed.Why}")
                .ConfigureAwait(false);
            await errors.WriteLineAsync($"  its tables: {string.Join(", ", failed.Tables)}").ConfigureAwait(false);
        }
    }

    private static bool TryRead(string[] arguments, out string by, out bool dryRun)
    {
        by = "";
        dryRun = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--by" when i + 1 < arguments.Length && by.Length == 0:
                    by = arguments[++i].Trim();
                    break;
                case "--dry-run" when !dryRun:
                    dryRun = true;
                    break;
                default:
                    return false;
            }
        }

        return by.Length is >= 1 and <= 100;
    }

    private static JsonObject LineOf(CompactionSummary summary, string by, bool dryRun) => new()
    {
        ["outcome"] = summary.Verdict switch
        {
            CompactionVerdict.Done => "done",
            CompactionVerdict.DoneNotClean => "done, NOT clean",
            CompactionVerdict.DonePartly when summary.FailedKinds.Count > 0 => "done PARTLY",
            CompactionVerdict.DonePartly => "done, card tables FAILED",
            CompactionVerdict.Refused => "refused",
            _ => "planned",
        },
        ["by"] = by,
        ["dry_run"] = dryRun,
        ["refusal"] = summary.Refusal,
        ["orphan_escrows_swept"] = summary.OrphanEscrowsSwept,
        ["abandoned"] = new JsonArray([.. summary.Abandoned.Select(run => (JsonNode)run)]),
        ["supplemented"] = new JsonArray([.. summary.Supplemented.Select(day => (JsonNode)new JsonObject
        {
            ["day"] = day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["rows"] = day.Rows,
        })]),
        ["rolled_up"] = new JsonArray([.. summary.RolledUp.Select(day => (JsonNode)new JsonObject
        {
            ["day"] = day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["rows"] = day.Rows,
            ["table_stack_rows"] = day.TableStackRows,
        })]),
        ["cutoff"] = summary.Cutoff is { } cutoff ? Instant(cutoff) : null,
        ["run"] = summary.RunId,
        ["compacted_until"] = summary.CompactedUntil is { } until ? Instant(until) : null,
        ["compacted"] = new JsonArray([.. summary.Compacted.Select(kind => (JsonNode)new JsonObject
        {
            ["game"] = kind.Game,
            ["reference_kind"] = kind.ReferenceKind,
            ["batches"] = kind.Batches,
            ["rounds"] = kind.Rounds,
            ["transactions"] = kind.Transactions,
            ["entries"] = kind.Entries,
            ["rows_deleted"] = new JsonObject([.. kind.RowsDeleted.OrderBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => KeyValuePair.Create(r.Key, (JsonNode?)r.Value))]),
            ["slowest_batch_seconds"] = Math.Round(kind.SlowestBatch.TotalSeconds, 2),
            ["failed"] = kind.Failed,
        })]),
        ["card_tables"] = summary.Tables is not { } tables ? null : new JsonObject
        {
            ["batches"] = tables.Batches,
            ["tables"] = tables.Tables,
            ["rounds"] = tables.Rounds,
            ["transactions"] = tables.Transactions,
            ["entries"] = tables.Entries,
            ["rows_deleted"] = new JsonObject([.. tables.RowsDeleted.OrderBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => KeyValuePair.Create(r.Key, (JsonNode?)r.Value))]),
            ["slowest_batch_seconds"] = Math.Round(tables.SlowestBatch.TotalSeconds, 2),
            ["failed"] = tables.Failed is not { } failed ? null : new JsonObject
            {
                ["kind"] = failed.Kind switch
                {
                    CardTablesFailureKind.Refused => "refused",
                    CardTablesFailureKind.Unknown => "unknown",
                    CardTablesFailureKind.Unread => "compacted, not read back",
                    _ => "not ready",
                },
                ["why"] = failed.Why,
                ["tables"] = new JsonArray([.. failed.Tables.Select(t => (JsonNode)t)]),
            },
        },
        ["reconciliation_before"] = Reconciliation(summary.Before),
        ["reconciliation_after"] = Reconciliation(summary.After),
        ["seconds"] = Math.Round(summary.Elapsed.TotalSeconds, 1),
    };

    private static JsonObject? Reconciliation(CompactionReconciliation? reconciliation) => reconciliation is null
        ? null
        : new JsonObject
        {
            ["violations"] = reconciliation.Violations,
            ["books_violations"] = reconciliation.BooksViolations,
            ["seconds"] = Math.Round(reconciliation.Took.TotalSeconds, 1),
            ["first_books_violations"] = new JsonArray([.. reconciliation.FirstBooksViolations.Select(v => (JsonNode)v)]),
        };

    private static string Instant(DateTimeOffset at) =>
        at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
