using System.Security.Cryptography;

namespace Games.BatMon;

/// <summary>
/// Where every random choice of a round comes from: injected, so the rules hold no randomness of their own (CLAUDE.md §8).
/// </summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The board: four wheels of eight cells, one cell per gate on each wheel (docs/cong/go88/HOP-DONG-BAT-MON.md §1). A cell is the
/// client's id 0..31: wheel = id / 8, gate = id % 8 (T058/EightGateController.ts:697-702; T058/Utils8gate.ts:16-18). The gates are
/// the eight colours the client sends as <c>eid</c> 100..107 (gate = eid − 100; T058/DefineEightGate.ts:44-51).
/// </summary>
public static class Wheels
{
    /// <summary>How many wheels a round spins.</summary>
    public const int Count = 4;

    /// <summary>How many gates (colours), the cells of one wheel.</summary>
    public const int Gates = 8;

    /// <summary>All the cells of the board.</summary>
    public const int Cells = Count * Gates;

    public static bool IsWheel(int wheel) => wheel is >= 0 and < Count;

    public static bool IsGate(int gate) => gate is >= 0 and < Gates;

    public static bool IsCell(int cell) => cell is >= 0 and < Cells;

    /// <summary>The client's id of <paramref name="gate"/>'s cell on <paramref name="wheel"/>.</summary>
    public static int CellOf(int wheel, int gate)
    {
        if (!IsWheel(wheel) || !IsGate(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(wheel), $"No cell of wheel {wheel}, gate {gate}.");
        }

        return wheel * Gates + gate;
    }

    public static int WheelOf(int cell) => IsCell(cell) ? cell / Gates : throw new ArgumentOutOfRangeException(nameof(cell), cell, "Not a cell.");

    public static int GateOf(int cell) => IsCell(cell) ? cell % Gates : throw new ArgumentOutOfRangeException(nameof(cell), cell, "Not a cell.");

    /// <summary>
    /// Four gates, one per wheel in wheel order, read from <paramref name="cells"/> — the wire's form, where element i must be a cell of
    /// wheel i (<c>rs.d</c>, <c>bse</c>; docs/cong/go88/HOP-DONG-BAT-MON.md §1, §6.4).
    /// </summary>
    public static int[] GatesOfCells(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != Count)
        {
            throw new ArgumentException($"One cell per wheel, {Count} in all.", nameof(cells));
        }

        var gates = new int[Count];
        for (var wheel = 0; wheel < Count; wheel++)
        {
            if (!IsCell(cells[wheel]) || WheelOf(cells[wheel]) != wheel)
            {
                throw new ArgumentOutOfRangeException(nameof(cells), cells[wheel], $"Element {wheel} is not a cell of wheel {wheel}.");
            }

            gates[wheel] = GateOf(cells[wheel]);
        }

        return gates;
    }

    /// <summary>The cells of four gates, one per wheel: element i is the cell of <paramref name="gates"/>[i] on wheel i.</summary>
    public static int[] CellsOfGates(IReadOnlyList<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (gates.Count != Count)
        {
            throw new ArgumentException($"One gate per wheel, {Count} in all.", nameof(gates));
        }

        var cells = new int[Count];
        for (var wheel = 0; wheel < Count; wheel++)
        {
            cells[wheel] = CellOf(wheel, gates[wheel]);
        }

        return cells;
    }
}
