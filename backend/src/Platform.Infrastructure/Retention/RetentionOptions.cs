namespace Platform.Infrastructure.Retention;

/// <summary>Configuration section <c>Retention</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1, §12 step 9).</summary>
public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    /// <summary>
    /// The worker's daily pass. OFF unless configured: the lead runs the first pass by hand — a dry run, then a real one — and only then
    /// turns it on in production (deploy/compose.yml, DATA_RETENTION_SCHEDULE_ENABLED).
    /// </summary>
    public bool ScheduleEnabled { get; set; }

    /// <summary>When the daily pass starts, in the business time zone: a quiet hour, clear of the ledger's compaction at 04:30.</summary>
    public TimeOnly ScheduleLocalTime { get; set; } = new(5, 15);

    /// <summary>The rows one batch deletes at the most: one short transaction (the functions refuse more than 5,000).</summary>
    public int BatchSize { get; set; } = 5_000;

    /// <summary>A breath between two batches, for the games' own writes.</summary>
    public TimeSpan PauseBetweenBatches { get; set; } = TimeSpan.FromMilliseconds(150);

    public void Validate()
    {
        if (BatchSize is < 1 or > 5_000)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(BatchSize)} must be between 1 and 5,000 (was {BatchSize}).");
        }

        if (PauseBetweenBatches < TimeSpan.Zero || PauseBetweenBatches > TimeSpan.FromMinutes(1))
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(PauseBetweenBatches)} must be between 0 and a minute (was {PauseBetweenBatches}).");
        }
    }
}
