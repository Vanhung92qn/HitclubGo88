using System.Collections.Frozen;

namespace Platform.Protocol.BauCua.Mini;

/// <summary>
/// Bầu Cua Mini's six cells and the family's six gates, which are NOT in the same order
/// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §5). A cell is what the client sends as a bet's <c>type</c> and reads in every
/// <c>"&lt;cell&gt;:&lt;coins&gt;"</c> string and in <c>dr</c>: 1..6, in the order the bundle's own art is numbered —
/// 1 Bầu, 2 Cua, 3 Tôm, 4 Cá, 5 Gà, 6 Nai. Three sources of the bundle agree on it:
/// <list type="bullet">
/// <item><c>Config5998.SYMBOL.symbolIDArray</c> with <c>CellLayerController5998</c>'s <c>"Cell" + (symbolID + 1)</c>
/// (CELL:97-98) over the sprites <c>sym_ruou, sym_cua, sym_tom, sym_ca, sym_ga, sym_huou</c>;</item>
/// <item><c>HistoryPopupController5998.getCubeFromCode</c> (HIS:250-268) and <c>StaticPopupController5998</c>'s
/// <c>IconFrames[type - 1]</c> over the same sprites in that order;</item>
/// <item><c>ResultLayerController5998.showDiceResult</c>'s <c>listDiceFrame[t - 1]</c> over
/// <c>Cube_Bottle, Cube_Crab, Cube_Shrimp, Cube_Fish, Cube_Chicken, Cube_Deer</c>.</item>
/// </list>
/// The <c>TYPES</c> constant of <c>BauCuaInfoManager5998.js</c> names a fourth order; nothing in either bundle reads it.
/// A gate is the family's <c>Games.BauCua.Animal</c> (0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm): what the rounds, the bets, the
/// gate totals and the paytable are written in. Everything that crosses this wire is translated here and nowhere else.
/// </summary>
public static class BauCuaMiniGates
{
    /// <summary>Cell 1: Bầu — the family's gate 1.</summary>
    public const int Gourd = 1;

    /// <summary>Cell 2: Cua — the family's gate 4.</summary>
    public const int Crab = 2;

    /// <summary>Cell 3: Tôm — the family's gate 5.</summary>
    public const int Shrimp = 3;

    /// <summary>Cell 4: Cá — the family's gate 3.</summary>
    public const int Fish = 4;

    /// <summary>Cell 5: Gà — the family's gate 2.</summary>
    public const int Rooster = 5;

    /// <summary>Cell 6: Nai — the family's gate 0.</summary>
    public const int Deer = 6;

    /// <summary>The family's gate of each cell, by cell: index 0 is unused, so a cell indexes it straight.</summary>
    private static readonly int[] GateOfCell = [-1, 1, 4, 5, 3, 2, 0];

    /// <summary>The cell of each family gate, by gate.</summary>
    private static readonly int[] CellOfGate = [Deer, Gourd, Rooster, Fish, Crab, Shrimp];

    /// <summary>The name <c>history/getUserHistory</c> gives each cell (HIS:250-268), by cell; index 0 unused.</summary>
    private static readonly string[] NameOfCell = ["", "BAU", "CUA", "TOM", "CA", "GA", "NAI"];

    /// <summary>How many dice a round shows (Panel_Info.png, the rules board the client draws).</summary>
    public const int DiceInARound = 3;

    /// <summary>Every cell the client may bet, ascending.</summary>
    public static IReadOnlyList<int> Cells { get; } = [Gourd, Crab, Shrimp, Fish, Rooster, Deer];

    /// <summary>The cell a name stands for, for a reader of the history's words.</summary>
    public static FrozenDictionary<string, int> CellOfName { get; } =
        Cells.ToFrozenDictionary(cell => NameOfCell[cell], cell => cell, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="cell"/> is one of the six the client may send.</summary>
    public static bool IsCell(int cell) => cell is >= Gourd and <= Deer;

    /// <summary>The family's gate (<c>Games.BauCua.Animal</c>) of a cell the client sent.</summary>
    public static int GateOf(int cell) =>
        IsCell(cell) ? GateOfCell[cell] : throw new ArgumentOutOfRangeException(nameof(cell), cell, "A Bau Cua Mini cell is 1 to 6.");

    /// <summary>The cell of a family gate, for a frame going down.</summary>
    public static int CellOf(int gate) =>
        gate is >= 0 and < BauCuaMiniWire.Gates
            ? CellOfGate[gate]
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Bau Cua gate is 0 to 5.");

    /// <summary>The word <c>history/getUserHistory</c> gives a family gate: "BAU", "CUA", "TOM", "CA", "GA", "NAI".</summary>
    public static string NameOfGate(int gate) => NameOfCell[CellOf(gate)];

    /// <summary>
    /// Six of something in the CLIENT's order — cell 1 first, cell 6 last —, each read from <paramref name="ofGate"/> at the
    /// family gate of that cell. Every <c>"&lt;cell&gt;:&lt;…&gt;"</c> string of the wire (BauCuaMiniFrames.TableBets,
    /// PlayerBets) is written from such a list: building one by gate puts Nai's money on Bầu's cell, which no test of the
    /// numbers alone would catch (the two orders have the same six values).
    /// </summary>
    public static T[] ByCell<T>(Func<int, T> ofGate)
    {
        ArgumentNullException.ThrowIfNull(ofGate);
        var byCell = new T[Cells.Count];
        for (var cell = Gourd; cell <= Deer; cell++)
        {
            byCell[cell - 1] = ofGate(GateOfCell[cell]);
        }

        return byCell;
    }
}
