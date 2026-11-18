namespace Games.Volta.Tests;

/// <summary>
/// The owner's fixed rate (Q-V1, 2026-11-18): 1.98 to 1, the stake included, on the winning gate; nothing on the other. The page shows and
/// sends back <c>"1.98"</c> — the same number as what is paid.
/// </summary>
public sealed class VoltaPaytableTests
{
    [Fact]
    public void The_winning_gate_returns_one_ninety_eight_and_the_other_nothing()
    {
        Assert.Equal(19_800, VoltaPaytable.ReturnBp(VoltaGate.Home, VoltaGate.Home));
        Assert.Equal(19_800, VoltaPaytable.ReturnBp(VoltaGate.Away, VoltaGate.Away));
        Assert.Equal(0, VoltaPaytable.ReturnBp(VoltaGate.Home, VoltaGate.Away));
        Assert.Equal(0, VoltaPaytable.ReturnBp(VoltaGate.Away, VoltaGate.Home));
    }

    [Fact]
    public void The_page_is_shown_the_rate_that_is_paid() => Assert.Equal("1.98", VoltaPaytable.DisplayOdds);

    [Theory]
    [InlineData(20_000, "2")]
    [InlineData(19_500, "1.95")]
    [InlineData(10_001, "1.0001")]
    [InlineData(0, "0")]
    public void Basis_points_are_written_as_the_decimal_the_page_multiplies_by(int bp, string shown) =>
        Assert.Equal(shown, VoltaPaytable.Display(bp));

    [Theory]
    [InlineData(1_000L, 1_980L)]
    [InlineData(50_000L, 99_000L)]
    [InlineData(50_000_000L, 99_000_000L)]
    [InlineData(1L, 1L)]
    [InlineData(0L, 0L)]
    public void A_winning_stake_returns_its_floor_of_one_ninety_eight(long stake, long winning) =>
        Assert.Equal(winning, VoltaPaytable.WinningOf(stake));
}
