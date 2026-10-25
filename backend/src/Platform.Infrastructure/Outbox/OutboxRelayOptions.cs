namespace Platform.Infrastructure.Outbox;

/// <summary>Settings of <see cref="OutboxRelay"/>, bound from the <c>Outbox</c> configuration section.</summary>
public sealed class OutboxRelayOptions
{
    public const string SectionName = "Outbox";

    /// <summary>
    /// Upper bound of <see cref="HandlerTimeout"/>. A claim transaction lasts under two handler timeouts, which must
    /// stay below the runtime role's 30 s idle-in-transaction and statement timeouts.
    /// </summary>
    public static readonly TimeSpan MaxHandlerTimeout = TimeSpan.FromSeconds(12);

    /// <summary>Messages claimed (row-locked) per database transaction.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>
    /// Longest the relay waits without a NOTIFY before looking anyway. It bounds how late a message is delivered when
    /// its notification was missed, when its retry comes due, and while the listener connection is down.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Delay before the first retry of a failed message; it doubles with every further failure.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound of the retry delay. A failing message is retried at this pace forever, never dropped.</summary>
    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Longest one handler call may take; also the time after which a batch stops starting new calls. The claim
    /// transaction sits idle while a handler runs, and the runtime role's <c>idle_in_transaction_session_timeout</c>
    /// (30 s) would kill it: the whole batch would roll back and the same slow message would be retried at once,
    /// forever, without backoff. An overrunning call is cancelled, no longer awaited, and its message recorded as
    /// failed — with backoff like any other failure.
    /// </summary>
    public TimeSpan HandlerTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Delay before the next delivery after the <paramref name="failedAttempts"/>-th failure (1 = first failure):
    /// <see cref="RetryBaseDelay"/> × 2^(failedAttempts − 1), capped at <see cref="RetryMaxDelay"/>.
    /// </summary>
    public TimeSpan RetryDelay(int failedAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempts, 1);

        // Integer-only and overflow-free: base << n exceeds the cap exactly when base > cap >> n.
        var exponent = Math.Min(failedAttempts - 1, 62);
        return RetryBaseDelay.Ticks > RetryMaxDelay.Ticks >> exponent
            ? RetryMaxDelay
            : TimeSpan.FromTicks(RetryBaseDelay.Ticks << exponent);
    }

    /// <summary>Throws when a setting is out of range; the relay calls it at construction, so a host fails at startup.</summary>
    public void Validate()
    {
        if (BatchSize is < 1 or > 1000)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(BatchSize)} must be between 1 and 1000 (was {BatchSize}).");
        }

        // Npgsql reads a wait timeout of 0 ms as "wait forever": a sub-millisecond interval would silently disable polling.
        if (PollInterval < TimeSpan.FromMilliseconds(10))
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(PollInterval)} must be at least 10 ms (was {PollInterval}).");
        }

        if (RetryBaseDelay <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(RetryBaseDelay)} must be positive (was {RetryBaseDelay}).");
        }

        if (RetryMaxDelay < RetryBaseDelay)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{nameof(RetryMaxDelay)} ({RetryMaxDelay}) must not be shorter than {nameof(RetryBaseDelay)} ({RetryBaseDelay}).");
        }

        if (HandlerTimeout <= TimeSpan.Zero || HandlerTimeout > MaxHandlerTimeout)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{nameof(HandlerTimeout)} must be positive and at most {MaxHandlerTimeout} (was {HandlerTimeout}).");
        }
    }
}
