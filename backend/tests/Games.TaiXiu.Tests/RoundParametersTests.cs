namespace Games.TaiXiu.Tests;

/// <summary>What a round may be configured with: the client divides its durations by 1000 and shakes for 6 s.</summary>
public sealed class RoundParametersTests
{
    [Fact]
    public void The_owner_decision_of_2026_10_09_is_valid()
    {
        var parameters = new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

        Assert.Equal(TimeSpan.FromSeconds(50), parameters.Betting);
        Assert.Equal(TimeSpan.FromSeconds(15), parameters.Paying);
        Assert.Equal(200, parameters.RakeBasisPoints);
        Assert.Equal(1_000, parameters.MinimumStake);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1_000)]
    [InlineData(50_500)]   // half a second: the countdown would show 50.5
    public void Betting_must_last_a_positive_whole_number_of_seconds(int milliseconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundParameters(TimeSpan.FromMilliseconds(milliseconds), TimeSpan.FromSeconds(15), 200, 1_000));

    [Theory]
    [InlineData(6_000)]    // no longer than the shake: the client would count a negative wait
    [InlineData(5_000)]
    [InlineData(15_500)]
    public void Paying_must_outlast_the_shake_in_whole_seconds(int milliseconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromMilliseconds(milliseconds), 200, 1_000));

    [Fact]
    public void Seven_seconds_is_the_shortest_paying_phase() =>
        Assert.Equal(TimeSpan.FromSeconds(7), new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(7), 200, 1_000).Paying);

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public void The_rake_is_zero_to_ten_thousand_basis_points(int basisPoints) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), basisPoints, 1_000));

    [Fact]
    public void The_minimum_stake_is_at_least_one() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 0));
}
