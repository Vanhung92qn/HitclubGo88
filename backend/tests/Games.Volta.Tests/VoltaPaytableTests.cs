namespace Games.Volta.Tests;

/// <summary>
/// The fixed-rate paytable both versions share (Q-V1, 2026-11-18): the version's rate, the stake included, on the winning gate; nothing on
/// the other. The rate a page shows is written from the same basis points that are paid.
/// </summary>
public sealed class VoltaPaytableTests
{
    [Theory]
    [InlineData(19_800)]
    [InlineData(19_600)]
    public void The_winning_gate_returns_the_rate_and_the_other_nothing(int winBp)
    {
        Assert.Equal(winBp, VoltaPaytable.ReturnBp(VoltaGate.Home, VoltaGate.Home, winBp));
        Assert.Equal(winBp, VoltaPaytable.ReturnBp(VoltaGate.Away, VoltaGate.Away, winBp));
        Assert.Equal(0, VoltaPaytable.ReturnBp(VoltaGate.Home, VoltaGate.Away, winBp));
        Assert.Equal(0, VoltaPaytable.ReturnBp(VoltaGate.Away, VoltaGate.Home, winBp));
    }

    [Theory]
    [InlineData(19_800, "1.98")]
    [InlineData(19_600, "1.96")]
    [InlineData(20_000, "2")]
    [InlineData(19_500, "1.95")]
    [InlineData(10_001, "1.0001")]
    [InlineData(0, "0")]
    public void Basis_points_are_written_as_the_decimal_the_page_multiplies_by(int bp, string shown) =>
        Assert.Equal(shown, VoltaPaytable.Display(bp));

    [Theory]
    [InlineData(1_000L, 19_800, 1_980L)]
    [InlineData(50_000L, 19_800, 99_000L)]
    [InlineData(50_000_000L, 19_800, 99_000_000L)]
    [InlineData(1_000L, 19_600, 1_960L)]
    [InlineData(50_000L, 19_600, 98_000L)]
    [InlineData(1L, 19_800, 1L)]
    [InlineData(1L, 19_600, 1L)]
    [InlineData(0L, 19_800, 0L)]
    public void A_winning_stake_returns_its_floor_of_the_rate(long stake, int winBp, long winning) =>
        Assert.Equal(winning, VoltaPaytable.WinningOf(stake, winBp));
}
