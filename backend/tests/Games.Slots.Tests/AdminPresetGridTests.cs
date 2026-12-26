using Games.Slots.KimCuong.AnyTwo;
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

    private static SpinOutcome Spin(ISlotMachine machine, short[] grid)
    {
        Assert.True(machine.Accepts(grid));
        return machine.Evaluate(grid, Stake, [.. Enumerable.Range(0, machine.Lines.Count)]);
    }
}
