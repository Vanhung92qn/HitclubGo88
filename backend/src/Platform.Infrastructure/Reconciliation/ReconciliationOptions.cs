namespace Platform.Infrastructure.Reconciliation;

/// <summary>Settings of the reconciliation job, bound from the <c>Reconciliation</c> configuration section.</summary>
public sealed class ReconciliationOptions
{
    public const string SectionName = "Reconciliation";

    /// <summary>Pause between two runs. The first run starts with the worker.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>A pending outbox message older than this is a violation: the relay is stuck or a consumer keeps failing.</summary>
    public TimeSpan OutboxLagThreshold { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Throws when a setting is out of range; called at construction, so a host fails at startup.</summary>
    public void Validate()
    {
        if (Interval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(Interval)} must be positive (was {Interval}).");
        }

        if (OutboxLagThreshold <= TimeSpan.Zero)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{nameof(OutboxLagThreshold)} must be positive (was {OutboxLagThreshold}).");
        }
    }
}
