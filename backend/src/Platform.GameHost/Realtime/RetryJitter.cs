namespace Platform.GameHost.Realtime;

/// <summary>
/// Spreads retries: each pause is drawn uniformly between half and one and a half of its nominal length, so sockets that
/// failed together — 5,000 of them when the database restarts — do not come back together (P4 entry condition 1b,
/// docs/THIET-KE-P4.md §4.3). No money decision depends on it: System.Random is right here.
/// </summary>
/// <param name="unitInterval">A draw in [0, 1).</param>
internal sealed class RetryJitter(Func<double> unitInterval)
{
    /// <summary>Every pause exactly nominal: for tests that pin the schedule itself.</summary>
    public static readonly RetryJitter None = new(() => 0.5);

    public static RetryJitter Random() => new(System.Random.Shared.NextDouble);

    public TimeSpan Spread(TimeSpan nominal) => nominal * (0.5 + unitInterval());
}
