namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>Configuration section <c>Compaction</c> (docs/THIET-KE-P7B.md §8).</summary>
public sealed class CompactionOptions
{
    public const string SectionName = "Compaction";

    /// <summary>
    /// The worker's daily run. OFF unless configured: production turns it on by hand (deploy/compose.yml,
    /// LEDGER_COMPACTION_SCHEDULE_ENABLED) once the drill on a copy has passed.
    /// </summary>
    public bool ScheduleEnabled { get; set; }

    /// <summary>When the daily run starts, in the business time zone: a quiet hour.</summary>
    public TimeOnly ScheduleLocalTime { get; set; } = new(4, 30);

    /// <summary>
    /// A batch takes rounds, in the order they ended, until their ledger transactions would pass this many (one round at
    /// least): what one database transaction deletes, kept well under the runtime role's 30 s statement timeout.
    /// </summary>
    public int TransactionsPerBatch { get; set; } = 20_000;

    /// <summary>A breath between two batches, for the games' own writes.</summary>
    public TimeSpan PauseBetweenBatches { get; set; } = TimeSpan.FromMilliseconds(200);

    public void Validate()
    {
        if (TransactionsPerBatch is < 1 or > 200_000)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(TransactionsPerBatch)} must be between 1 and 200,000 (was {TransactionsPerBatch}).");
        }

        if (PauseBetweenBatches < TimeSpan.Zero || PauseBetweenBatches > TimeSpan.FromMinutes(1))
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(PauseBetweenBatches)} must be between 0 and a minute (was {PauseBetweenBatches}).");
        }
    }
}
