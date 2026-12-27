namespace Platform.Infrastructure.Reconciliation;

/// <summary>Settings of the reconciliation job, bound from the <c>Reconciliation</c> configuration section.</summary>
public sealed class ReconciliationOptions
{
    public const string SectionName = "Reconciliation";

    /// <summary>
    /// Pause between two runs: from the END of one to the start of the next, however long the run took — a run longer than
    /// this is followed by the full pause, not by the next run at once. Half an hour since 2026-12-27, five minutes before: a run
    /// reads the whole ledger, and a portal's database does not fit its container's memory, so each run read it from the disk
    /// again — 4.3 TB in ten days on each portal, and a run grown from 7 s to 46 s in a week. What it costs: a violation is told
    /// up to half an hour after it happened.
    /// </summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long after the worker starts the first run begins. A deploy's probe reads every game's status from the database
    /// right after the rollout (deploy/scripts/game-probe.sh); a run, started with the worker, ran beside it and the probe's
    /// first reads timed out (2026-12-14). Six minutes since 2026-12-27, two before: the old gamehost now plays its rounds out
    /// before it stops, so the probe comes two to four minutes after the worker, on top of a run begun at two. Zero runs it at once.
    /// </summary>
    public TimeSpan FirstRunDelay { get; set; } = TimeSpan.FromMinutes(6);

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
