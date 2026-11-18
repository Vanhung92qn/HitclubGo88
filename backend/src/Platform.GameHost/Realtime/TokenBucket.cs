namespace Platform.GameHost.Realtime;

/// <summary>A token bucket on the session's clock. Each one is used by one loop alone: no locking.</summary>
internal sealed class TokenBucket(TimeProvider time, int burst, TimeSpan interval)
{
    private double _tokens = burst;
    private long _stamp = time.GetTimestamp();

    public bool TryTake()
    {
        Refill();
        if (_tokens < 1)
        {
            return false;
        }

        _tokens--;
        return true;
    }

    /// <summary>How long until <see cref="TryTake"/> would take one: zero when it would now.</summary>
    public TimeSpan UntilNext()
    {
        Refill();
        return _tokens >= 1 ? TimeSpan.Zero : (1 - _tokens) * interval;
    }

    private void Refill()
    {
        var now = time.GetTimestamp();
        _tokens = Math.Min(burst, _tokens + (time.GetElapsedTime(_stamp, now) / interval));
        _stamp = now;
    }
}
