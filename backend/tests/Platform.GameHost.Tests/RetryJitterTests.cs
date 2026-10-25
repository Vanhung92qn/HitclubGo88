using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>Retry pauses spread between half and one and a half of their nominal length (docs/THIET-KE-P4.md §4.3).</summary>
public sealed class RetryJitterTests
{
    [Theory]
    [InlineData(0.0, 500)]
    [InlineData(0.5, 1000)]
    [InlineData(0.75, 1250)]
    public void A_pause_is_its_nominal_length_times_a_half_plus_the_draw(double draw, int milliseconds) =>
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), new RetryJitter(() => draw).Spread(TimeSpan.FromSeconds(1)));

    [Fact]
    public void Without_jitter_a_pause_is_exactly_its_nominal_length() =>
        Assert.Equal(TimeSpan.FromSeconds(8), RetryJitter.None.Spread(TimeSpan.FromSeconds(8)));

    [Fact]
    public void Random_pauses_stay_between_half_and_one_and_a_half_and_reach_both_ends()
    {
        var jitter = RetryJitter.Random();

        var pauses = Enumerable.Range(0, 10_000).Select(_ => jitter.Spread(TimeSpan.FromSeconds(1)).TotalSeconds).ToList();

        Assert.All(pauses, pause => Assert.InRange(pause, 0.5, 1.5));
        // Spread for real: none of 10,000 uniform draws within 5 % of an end has a chance of about 1e-223.
        Assert.InRange(pauses.Min(), 0.5, 0.55);
        Assert.InRange(pauses.Max(), 1.45, 1.5);
    }
}
