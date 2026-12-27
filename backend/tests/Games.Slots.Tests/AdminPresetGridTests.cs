using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.MeoTaiLoc;
using Games.Slots.ThanTai.WildPops;

namespace Games.Slots.Tests;

/// <summary>The grids the admin's Mini Slot page offers for an order (MiniSlot.tsx GRID_PRESETS) pay what their buttons say, every line played.</summary>
public sealed class AdminPresetGridTests
{
    private const long Stake = 100;

    [Theory]
    [InlineData(new short[] { 2, 3, 1, 2, 3, 1, 2, 3, 1 }, 0)]
    [InlineData(new short[] { 3, 2, 3, 1, 1, 1, 3, 2, 3 }, 85)]
    [InlineData(new short[] { 3, 1, 3, 2, 2, 2, 3, 1, 3 }, 40)]
    [InlineData(new short[] { 2, 1, 2, 3, 3, 3, 2, 1, 2 }, 20)]
    public void Kim_Cuongs_presets_pay_their_names(short[] grid, int times)
    {
        var machine = SlotMachines.Of(SlotMachines.KimCuongAnyTwoGid)!;
        Assert.IsType<KimCuongAnyTwoMachine>(machine);
        var outcome = Spin(machine, grid);
        Assert.Equal((times * Stake, false), (outcome.Won, outcome.Jackpot));
    }

    [Theory]
    [InlineData(new short[] { 7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8 }, 0, 0, 0)]
    [InlineData(new short[] { 7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8 }, 150, 0, 0)]
    [InlineData(new short[] { 7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9 }, 0, 3, 0)]
    [InlineData(new short[] { 7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10 }, 0, 0, 3)]
    public void Than_Tais_presets_pay_their_names(short[] grid, int times, int freeSpins, int bonusSymbols)
    {
        var machine = SlotMachines.Of(SlotMachines.ThanTaiWildPopsGid)!;
        Assert.IsType<ThanTaiWildPopsMachine>(machine);
        var outcome = Spin(machine, grid);
        Assert.Equal((times * Stake, false), (outcome.Won, outcome.Jackpot));
        Assert.Equal((freeSpins, bonusSymbols), (outcome.FreeSpins, outcome.BonusSymbols));
    }

    /// <summary>
    /// Mèo Tài Lộc's presets are the OPENING grid alone (MiniSlot.tsx GRID_PRESETS.meotailoc): the page lays thirty cells and the
    /// machine finishes the tumble when the spin comes. What a button promises is what its FIRST tier pays, which is the laid
    /// grid's own and nothing drawn; the spin may well pay more below it, which is the game.
    /// </summary>
    [Theory]
    // Không trúng.
    [InlineData(new short[]
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4,
    }, (short)-1, 0, 0, 0, false, false)]
    // 8 J (×0,5 tổng cược).
    [InlineData(new short[]
    {
        10, 10, 10, 10, 10, 10, 10, 10, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7,
    }, (short)10, 8, 1_500, 0, false, false)]
    // 8 Ngọc lục bảo (×20 tổng cược).
    [InlineData(new short[]
    {
        2, 2, 2, 2, 2, 2, 2, 2, 3, 4, 5, 6, 7, 8, 9, 10, 3, 4, 5, 6, 7, 8, 9, 10, 3, 4, 5, 6, 7, 8,
    }, (short)2, 8, 60_000, 0, false, false)]
    // 12 Ngọc lục bảo (×100 tổng cược).
    [InlineData(new short[]
    {
        2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 4, 5, 6, 7, 8, 9, 10, 3, 4, 5, 6, 7, 8, 9, 10, 3, 4,
    }, (short)2, 12, 300_000, 0, false, false)]
    // 4 Scatter (10 lượt miễn phí, ×6 tổng cược).
    [InlineData(new short[]
    {
        1, 1, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9,
    }, (short)-1, 0, 0, 18_000, true, false)]
    // 4 Jackpot (nổ hũ).
    [InlineData(new short[]
    {
        0, 0, 0, 0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9,
    }, (short)-1, 0, 0, 0, false, true)]
    public void Meo_Tai_Locs_presets_open_on_what_their_names_say(
        short[] opening, short symbol, int count, long amount, long scatterPay, bool freeSpins, bool pops)
    {
        var machine = (MeoTaiLocMachine)SlotMachines.Of(SlotMachines.MeoTaiLocGid)!;
        Assert.True(machine.AcceptsOrder(opening));

        var symbols = machine.Complete(new SeededRandom(2026_12_27), opening, free: false);
        Assert.True(machine.Accepts(symbols));
        Assert.Equal(opening, symbols.Take(MeoTaiLocGrid.Cells));
        var read = machine.Read(symbols, Stake);
        if (symbol >= 0)
        {
            // A paying preset: its first tier is the laid grid's own. What tumbles in below it is drawn, so nothing else is asserted.
            Assert.Equal(new MeoTaiLocWin(symbol, count, amount), read.Tiers[0].Single());
            return;
        }

        // A preset that reaches eight of nothing: the laid grid IS the whole spin, so the Scatters and Jackpots on it are the spin's.
        Assert.Empty(read.Tiers);
        Assert.Equal(MeoTaiLocTumble.Length(0), symbols.Count);
        Assert.Equal((scatterPay, freeSpins, pops), (read.ScatterPay, read.AwardsFreeSpins, read.Pops));
        Assert.Equal(scatterPay, read.Won);
    }

    private static SpinOutcome Spin(ISlotMachine machine, short[] grid)
    {
        Assert.True(machine.Accepts(grid));
        return machine.Evaluate(grid, Stake, [.. Enumerable.Range(0, machine.Lines.Count)]);
    }
}
