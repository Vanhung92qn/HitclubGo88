using System.Globalization;
using Npgsql;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>Why a compaction was refused before it changed anything.</summary>
public enum CompactionRefusalKind
{
    /// <summary>Another compaction held the advisory lock COMPACT1: two runs met (the schedule and a manual one).</summary>
    LockHeld,

    /// <summary>The books did not reconcile before it: a compaction would have buried the evidence.</summary>
    BooksNotClean,
}

/// <summary>One attempt of the compaction as report.compaction_attempt (V514) keeps it: its verdict, why it was refused, and what to say.</summary>
public readonly record struct CompactionAttemptRecord(short Verdict, short? Refusal, string? Why);

/// <summary>
/// The attempts of the compaction as report.compaction_attempt (V514) writes them and the admin's page "Bảo trì" reads them
/// (docs/THIET-KE-VONG-DOI-DU-LIEU.md §14): every attempt ends with one row — refused, nothing due, planned, done, done partly, done
/// but not clean, failed — where the run table (ledger.compaction_run) has one only for an attempt that compacted anything.
/// </summary>
public static class CompactionAttempts
{
    /// <summary>Compacted what was due — or nothing was due (then no run).</summary>
    public const short Done = 1;

    /// <summary>Compacted, but the books did not reconcile after it.</summary>
    public const short DoneNotClean = 2;

    /// <summary>Refused before anything changed (<see cref="LockHeld"/>, <see cref="BooksNotClean"/>).</summary>
    public const short Refused = 3;

    /// <summary>Compacted, the books reconcile — but a kind of round stopped (the run ended partly, V557), or the card tables did.</summary>
    public const short DonePartly = 4;

    /// <summary>A dry run: what would be done.</summary>
    public const short Planned = 5;

    /// <summary>It threw.</summary>
    public const short Failed = 6;

    /// <summary>Refused: another compaction held COMPACT1.</summary>
    public const short LockHeld = 1;

    /// <summary>Refused: the books did not reconcile before it.</summary>
    public const short BooksNotClean = 2;

    /// <summary>The most a row says of an attempt (V514's CHECK): longer, it is cut and ends with "…".</summary>
    public const int MostWhy = 500;

    /// <summary>A verdict as the page reads it: done, done_not_clean, refused, done_partly, planned, failed.</summary>
    public static string WordOf(short verdict) => verdict switch
    {
        Done => "done",
        DoneNotClean => "done_not_clean",
        Refused => "refused",
        DonePartly => "done_partly",
        Planned => "planned",
        Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Not a verdict of report.compaction_attempt."),
    };

    /// <summary>A refusal as the page reads it: lock_held, books_not_clean — null when there is none.</summary>
    public static string? RefusalWordOf(short? refusal) => refusal switch
    {
        null => null,
        LockHeld => "lock_held",
        BooksNotClean => "books_not_clean",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "Not a refusal of report.compaction_attempt."),
    };

    /// <summary>
    /// What the row says of an attempt that ended with <paramref name="summary"/> — or threw <paramref name="failure"/> (its kind, and
    /// the database's code: never its message, which can hold anything).
    /// </summary>
    public static CompactionAttemptRecord Of(CompactionSummary? summary, Exception? failure)
    {
        if (failure is not null)
        {
            return new(Failed, null, Cut(failure is PostgresException postgres
                ? string.Create(CultureInfo.InvariantCulture, $"{nameof(PostgresException)} {postgres.SqlState}")
                : failure.GetType().Name));
        }

        if (summary is null)
        {
            return new(Failed, null, "ended without a verdict");
        }

        return summary.Verdict switch
        {
            CompactionVerdict.Done => new(Done, null, null),
            CompactionVerdict.Planned => new(Planned, null, null),
            CompactionVerdict.Refused => new(Refused, summary.RefusedFor == CompactionRefusalKind.LockHeld ? LockHeld : BooksNotClean, Cut(summary.Refusal)),
            CompactionVerdict.DoneNotClean => new(DoneNotClean, null, Cut(summary.After is { } after
                ? string.Create(CultureInfo.InvariantCulture, $"{after.BooksViolations} violations of the books after it: {string.Join("; ", after.FirstBooksViolations)}")
                : "the books were not clean after it")),
            CompactionVerdict.DonePartly => new(DonePartly, null, Cut(PartlyOf(summary))),
            _ => throw new ArgumentOutOfRangeException(nameof(summary), summary.Verdict, "Not a verdict of a compaction."),
        };
    }

    /// <summary>What stopped: each kind of round that did (V557) with what the database said, then the card tables' batch.</summary>
    private static string PartlyOf(CompactionSummary summary)
    {
        List<string> said =
        [
            .. summary.FailedKinds.Select(kind =>
                string.Create(CultureInfo.InvariantCulture, $"{kind.Game} rounds stopped after {kind.Batches} batches — {kind.Failed}")),
        ];
        if (summary.Tables?.Failed is { } stopped)
        {
            said.Add(string.Create(CultureInfo.InvariantCulture, $"card tables: a batch {stopped.Said} — {stopped.Why}{TablesOf(stopped.Tables)}"));
        }

        return said.Count > 0 ? string.Join("; ", said) : "the card tables stopped";
    }

    private static string TablesOf(IReadOnlyList<long> tables) => tables.Count == 0
        ? string.Empty
        : string.Create(CultureInfo.InvariantCulture, $" (tables {string.Join(", ", tables.Take(10))}{(tables.Count > 10 ? ", …" : string.Empty)})");

    private static string? Cut(string? text)
    {
        var words = text?.Trim();
        if (string.IsNullOrEmpty(words))
        {
            return null;
        }

        if (words.Length <= MostWhy)
        {
            return words;
        }

        // Never between the two halves of a surrogate pair: half a character is not UTF-8, and the row would not be written.
        var end = MostWhy - 1;
        if (char.IsHighSurrogate(words[end - 1]))
        {
            end--;
        }

        return string.Concat(words.AsSpan(0, end), "…");
    }
}
