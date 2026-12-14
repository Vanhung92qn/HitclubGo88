namespace Platform.Infrastructure.Reconciliation;

/// <summary>Settings of the reconciliation job, bound from the <c>Reconciliation</c> configuration section.</summary>
public sealed class ReconciliationOptions
{
    public const string SectionName = "Reconciliation";

    /// <summary>
    /// Pause between two runs: from the END of one to the start of the next, however long the run took — a run longer than
    /// this is followed by the full pause, not by the next run at once.
    /// </summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long after the worker starts the first run begins. A deploy's probe reads every game's status from the database
    /// right after the rollout (deploy/scripts/game-probe.sh); a run, started with the worker, ran beside it and the probe's
    /// first reads timed out (2026-12-14). Zero runs it at once.
    /// </summary>
    public TimeSpan FirstRunDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>A pending outbox message older than this is a violation: the relay is stuck or a consumer keeps failing.</summary>
    public TimeSpan OutboxLagThreshold { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Throws when a setting is out of range; called at construction, so a host fails at startup.</summary>
    public void Validate()
    {
        if (Interval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(Interval)} must be positive (was {Interval}).");
        }

        if (FirstRunDelay < TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(FirstRunDelay)} must not be negative (was {FirstRunDelay}).");
        }

        if (OutboxLagThreshold <= TimeSpan.Zero)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{nameof(OutboxLagThreshold)} must be positive (was {OutboxLagThreshold}).");
        }
    }
}
