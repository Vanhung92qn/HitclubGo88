namespace Games.Aviator.Tests;

public sealed class BetAdmissionTests
{
    [Theory]
    [InlineData(1, 1_000, null, BetVerdict.Accepted)]
    [InlineData(2, 100_000_000, 9_999, BetVerdict.Accepted)]
    [InlineData(1, 1_234_567, 101, BetVerdict.Accepted)] // "All in": a whole balance, no chip.
    [InlineData(0, 1_000, null, BetVerdict.BadPanel)]
    [InlineData(3, 1_000, null, BetVerdict.BadPanel)]
    [InlineData(1, 999, null, BetVerdict.BadStake)]
    [InlineData(1, 100_000_001, null, BetVerdict.BadStake)]
    [InlineData(1, 1_000, 100, BetVerdict.BadRate)]
    [InlineData(1, 1_000, 10_000, BetVerdict.BadRate)]
    public void A_bet_is_checked(long panel, long stake, int? rate, BetVerdict verdict) =>
        Assert.Equal(verdict, BetAdmission.Check(panel, stake, rate));

    [Theory]
    [InlineData(0, true, null)]
    [InlineData(1.01, true, 101)]
    [InlineData(2.35, true, 235)]
    [InlineData(4.1, true, 410)]
    [InlineData(99.99, true, 9_999)]
    [InlineData(1.005, false, null)]
    [InlineData(-1, false, null)]
    [InlineData(100.01, false, null)]
    [InlineData(double.NaN, false, null)]
    [InlineData(double.PositiveInfinity, false, null)]
    public void A_rate_from_the_wire_is_whole_hundredths_or_refused(double wire, bool read, int? rate)
    {
        Assert.Equal(read, BetAdmission.TryReadAutoRate(wire, TestCurves.Hundred, out var got));
        Assert.Equal(rate, got);
    }

    /// <summary>
    /// The wire's bound is the version's cap: ×100.00 reads under Classic's ×2,000 as it does under a cap of ×100, and is refused at the
    /// check all the same — a client chooses at most 99.99 (BBC:25-30), whichever version.
    /// </summary>
    [Theory]
    [InlineData(100.01, TestCurves.Hundred, false, null)]
    [InlineData(100.01, TestCurves.Classic, true, 10_001)]
    [InlineData(2_000.01, TestCurves.Classic, false, null)]
    public void The_wires_bound_is_the_versions_cap(double wire, int cap, bool read, int? rate)
    {
        Assert.Equal(read, BetAdmission.TryReadAutoRate(wire, cap, out var got));
        Assert.Equal(rate, got);
        Assert.False(got is { } some && BetAdmission.IsAutoRate(some));
    }

    [Fact]
    public void Every_rate_the_client_can_send_reads_back_exactly()
    {
        for (var left = 1; left <= 99; left++)
        {
            for (var right = 0; right <= 99; right++)
            {
                // As the client builds it: Number(left + "." + two digits).
                var wire = double.Parse($"{left}.{right:00}", System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(BetAdmission.TryReadAutoRate(wire, TestCurves.Hundred, out var rate), $"{wire}");
                Assert.Equal((left * 100) + right, rate);
            }
        }
    }
}
