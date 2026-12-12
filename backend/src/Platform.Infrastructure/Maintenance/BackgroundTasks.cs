using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Retention;

namespace Platform.Infrastructure.Maintenance;

/// <summary>A task of the page "Tác vụ nền" (V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20): report.background_task.task.</summary>
public enum BackgroundTask : short
{
    /// <summary>The ledger compaction (<see cref="LedgerCompactor"/>, 04:30 business time).</summary>
    Compaction = 1,

    /// <summary>The data retention (<see cref="DataRetention"/>, 05:15 business time).</summary>
    Retention = 2,
}

/// <summary>What an order asks of its task: report.background_order.action.</summary>
public enum BackgroundAction : short
{
    /// <summary>Run once and change nothing: say what a run would do.</summary>
    DryRun = 1,

    /// <summary>Run once now, whatever the schedule (a paused task too).</summary>
    Run = 2,

    /// <summary>Pause the schedule: the worker skips its scheduled turns. Never stops a run under way.</summary>
    Pause = 3,

    /// <summary>Resume the schedule.</summary>
    Resume = 4,
}

/// <summary>What became of an order: report.background_order.status.</summary>
public enum BackgroundOrderStatus : short
{
    /// <summary>A dry run or a run waiting for a worker.</summary>
    Waiting = 0,

    /// <summary>Claimed by a worker, running.</summary>
    Running = 1,

    /// <summary>A run ran to its end (what its task said: the outcome — refused or busy too), or a pause or resume applied.</summary>
    Done = 2,

    /// <summary>A run threw: the kind of its error.</summary>
    Failed = 3,

    /// <summary>No worker ran it within <see cref="BackgroundTasks.WaitLimit"/>: the admin asked for a run then, not hours later.</summary>
    Expired = 4,

    /// <summary>Its worker went away mid-run (no session holds the task's lock, and the worker that claimed it is not running it).</summary>
    Lost = 5,

    /// <summary>A dry run or a run that found one of its task and action waiting: merged into it, run once.</summary>
    Merged = 6,

    /// <summary>A pause of a paused task, a resume of one not paused.</summary>
    Unchanged = 7,
}

/// <summary>
/// The page "Tác vụ nền" (V560): the names of its tasks, actions and statuses as the page and its URLs say them, the lock each task holds,
/// and how long an order may wait, when its worker is lost, and how long the orders are kept.
/// </summary>
public static class BackgroundTasks
{
    /// <summary>An order no worker took within this expires: the admin asked for a run then, not hours later.</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A running order claimed longer ago than this, whose task's lock no session holds and whose worker is not running it, is lost. A
    /// worker claims an order, then its task takes the lock: the margin covers that.
    /// </summary>
    public static readonly TimeSpan LostAfter = TimeSpan.FromMinutes(2);

    /// <summary>The orders are kept this long (the page shows them), then the worker deletes them.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    /// <summary>Every task, in the page's order.</summary>
    public static IReadOnlyList<BackgroundTask> All { get; } = [BackgroundTask.Compaction, BackgroundTask.Retention];

    /// <summary>A task as its URL and the page say it: compaction, retention.</summary>
    public static string NameOf(BackgroundTask task) => task switch
    {
        BackgroundTask.Compaction => "compaction",
        BackgroundTask.Retention => "retention",
        _ => throw new ArgumentOutOfRangeException(nameof(task), task, "Not a background task."),
    };

    public static bool TryParseTask(string? name, out BackgroundTask task)
    {
        foreach (var known in All)
        {
            if (string.Equals(NameOf(known), name, StringComparison.Ordinal))
            {
                task = known;
                return true;
            }
        }

        task = default;
        return false;
    }

    /// <summary>An action as its URL and the page say it: dry-run, run, pause, resume.</summary>
    public static string NameOf(BackgroundAction action) => action switch
    {
        BackgroundAction.DryRun => "dry-run",
        BackgroundAction.Run => "run",
        BackgroundAction.Pause => "pause",
        BackgroundAction.Resume => "resume",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Not a background action."),
    };

    public static bool TryParseAction(string? name, out BackgroundAction action)
    {
        foreach (var known in (ReadOnlySpan<BackgroundAction>)[BackgroundAction.DryRun, BackgroundAction.Run, BackgroundAction.Pause, BackgroundAction.Resume])
        {
            if (string.Equals(NameOf(known), name, StringComparison.Ordinal))
            {
                action = known;
                return true;
            }
        }

        action = default;
        return false;
    }

    /// <summary>A status as the page reads it.</summary>
    public static string NameOf(BackgroundOrderStatus status) => status switch
    {
        BackgroundOrderStatus.Waiting => "waiting",
        BackgroundOrderStatus.Running => "running",
        BackgroundOrderStatus.Done => "done",
        BackgroundOrderStatus.Failed => "failed",
        BackgroundOrderStatus.Expired => "expired",
        BackgroundOrderStatus.Lost => "lost",
        BackgroundOrderStatus.Merged => "merged",
        BackgroundOrderStatus.Unchanged => "unchanged",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not a background order's status."),
    };

    /// <summary>The session advisory lock a task's run holds (one run at a time): COMPACT1, RETAIN01.</summary>
    public static long LockKeyOf(BackgroundTask task) => task switch
    {
        BackgroundTask.Compaction => LedgerCompactor.LockKey,
        BackgroundTask.Retention => DataRetention.LockKey,
        _ => throw new ArgumentOutOfRangeException(nameof(task), task, "Not a background task."),
    };

    /// <summary>Who an order's run is written as (report.compaction_attempt, report.retention_run, ledger.compaction_run): the admin's name.</summary>
    public static string ByOf(string adminName) => "admin:" + adminName;
}

/// <summary>
/// What an order's run came to, as report.background_order keeps it (V560: a small JSON, at most 4 KB) — the task's own summary, cut down
/// to what the page shows; and the kind of an error a run threw (never its message: it can hold anything — the rule of V514).
/// </summary>
public static class BackgroundOutcomes
{
    /// <summary>
    /// The longest outcome written, in UTF-8 bytes of its text: V560's CHECK holds the stored jsonb to 4096 bytes, and a jsonb document is
    /// larger than its text by its entries' headers. Longer, the lists go and the headline stays.
    /// </summary>
    public const int MostBytes = 2500;

    /// <summary>The most a list entry's words say (a kind of round that stopped, a table that failed).</summary>
    public const int MostWords = 160;

    /// <summary>A compaction's summary as an order's outcome: its verdict as report.compaction_attempt words it, what it did (or would do: a dry run), how long.</summary>
    public static JsonObject Of(CompactionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var record = CompactionAttempts.Of(summary, null);
        var outcome = new JsonObject
        {
            ["verdict"] = CompactionAttempts.WordOf(record.Verdict),
            ["refusal"] = CompactionAttempts.RefusalWordOf(record.Refusal),
            ["why"] = Cut(record.Why, MostWords * 2),
            ["days"] = summary.RolledUp.Count,
            ["rounds"] = summary.Compacted.Sum(kind => kind.Rounds) + (summary.Tables?.Rounds ?? 0),
            ["tables"] = summary.Tables?.Tables ?? 0,
            ["transactions"] = summary.Compacted.Sum(kind => kind.Transactions) + (summary.Tables?.Transactions ?? 0),
            ["cutoff"] = summary.Cutoff is { } cutoff ? Instant(cutoff) : null,
            ["run"] = summary.RunId,
            ["compactedUntil"] = summary.CompactedUntil is { } until ? Instant(until) : null,
            ["violationsBefore"] = summary.Before?.BooksViolations,
            ["violationsAfter"] = summary.After?.BooksViolations,
            ["seconds"] = Math.Round(summary.Elapsed.TotalSeconds, 1),
            ["kinds"] = new JsonArray([.. summary.Compacted
                .Where(kind => kind.Rounds > 0 || kind.Failed is not null)
                .Select(kind => (JsonNode)new JsonObject
                {
                    ["game"] = kind.Game,
                    ["rounds"] = kind.Rounds,
                    ["failed"] = Cut(kind.Failed, MostWords),
                })]),
        };
        return Bounded(outcome, "kinds");
    }

    /// <summary>A retention pass as an order's outcome: its verdict, each table's rows (or, a dry run, the rows it would delete), how long.</summary>
    public static JsonObject Of(RetentionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var outcome = new JsonObject
        {
            ["verdict"] = summary.Verdict switch
            {
                RetentionVerdict.Done => "done",
                RetentionVerdict.Busy => "busy",
                _ => "failed",
            },
            ["rows"] = summary.Families.Sum(family => family.Rows),
            ["seconds"] = Math.Round(summary.Elapsed.TotalSeconds, 1),
            ["families"] = new JsonArray([.. summary.Families.Select(family => (JsonNode)new JsonObject
            {
                ["family"] = family.Family,
                ["rows"] = family.Rows,
                ["batches"] = family.Batches,
                ["failed"] = Cut(family.Failed, MostWords),
            })]),
        };
        return Bounded(outcome, "families");
    }

    /// <summary>The kind of an error a run threw — and the database's code — never its message (it can hold anything).</summary>
    public static string ErrorOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            PostgresException postgres => string.Create(CultureInfo.InvariantCulture, $"{nameof(PostgresException)} {postgres.SqlState}"),
            _ => exception.GetType().Name,
        };
    }

    /// <summary>
    /// The outcome cut to <see cref="MostBytes"/>: its list goes first (a run whose every kind stopped with a long message), then its
    /// words; past that, its verdict alone.
    /// </summary>
    private static JsonObject Bounded(JsonObject outcome, string list)
    {
        if (Fits(outcome))
        {
            return outcome;
        }

        outcome[list] = null;
        outcome["listDropped"] = true;
        if (!Fits(outcome) && outcome["why"] is { } why)
        {
            outcome["why"] = Cut(why.GetValue<string>(), MostWords);
        }

        return Fits(outcome)
            ? outcome
            : new JsonObject { ["verdict"] = outcome["verdict"]?.GetValue<string>(), ["listDropped"] = true };
    }

    private static bool Fits(JsonObject outcome) => Encoding.UTF8.GetByteCount(outcome.ToJsonString()) <= MostBytes;

    private static string? Cut(string? words, int most) =>
        words is null ? null : words.Length <= most ? words : string.Concat(words.AsSpan(0, most - 1), "…");

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
