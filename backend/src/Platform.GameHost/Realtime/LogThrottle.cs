namespace Platform.GameHost.Realtime;

/// <summary>
/// At most one line per <paramref name="window"/>; the lines held back meanwhile are counted into the next one written.
/// For lines a storm repeats — every refused socket opening during a database outage — whose count lives in the meters.
/// </summary>
internal sealed class LogThrottle(TimeProvider time, TimeSpan window)
{
    private readonly Lock _lock = new();
    private long _nextAt;
    private bool _started;
    private long _heldBack;

    /// <summary>True: write the line now, saying how many were held back since the last one.</summary>
    public bool TryWrite(out long heldBack)
    {
        var now = time.GetTimestamp();
        lock (_lock)
        {
            if (_started && now < _nextAt)
            {
                _heldBack++;
                heldBack = 0;
                return false;
            }

            _started = true;
            _nextAt = now + (long)(window.TotalSeconds * time.TimestampFrequency);
            heldBack = _heldBack;
            _heldBack = 0;
            return true;
        }
    }
}

/// <summary>
/// The throttles of the admission's lines (<see cref="RealtimeEndpoints"/>): one line per kind per window — a reconnect storm
/// on a slow database writes one line every 10 s, with the count of those held back (P4 entry condition 6). Every refusal
/// is still counted, in the meters.
/// </summary>
internal sealed class AdmissionLog(TimeProvider time)
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    public LogThrottle Unavailable { get; } = new(time, Window);

    public LogThrottle Failed { get; } = new(time, Window);

    public LogThrottle Full { get; } = new(time, Window);
}
