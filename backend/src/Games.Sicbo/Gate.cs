namespace Games.Sicbo;

/// <summary>The ten kinds of betting gate on the Sicbo table (the client's "tụ cược").</summary>
public enum GateKind
{
    Even = 1,
    Odd = 2,
    Tai = 3,
    Xiu = 4,

    /// <summary>"Đôi": exactly two of the three dice show the face.</summary>
    SpecificDouble = 5,

    /// <summary>"Bão bất kỳ": any triple.</summary>
    AnyTriple = 6,

    /// <summary>"Bộ ba": the triple of one face.</summary>
    SpecificTriple = 7,

    /// <summary>"Cặp số": two different faces both appear.</summary>
    TwoDiceCombination = 8,

    /// <summary>"Cược 1 mặt": the face appears on one, two or three dice.</summary>
    SingleFace = 9,

    /// <summary>"Tổng": the three dice add up to the gate's total, 4 to 17.</summary>
    Total = 10,
}

/// <summary>
/// One of the 52 gates, with the id the client gives it: the betting request's <c>bettingDetails[].type</c>
/// (bt-betting-gate-manager.ts:215-224) and the box names of Config3979.ts:420-473 (<c>MAP_BET_BOX</c>).
/// </summary>
/// <param name="Face">The face a double, triple or single-face gate names; the lower face of a combination; otherwise 0.</param>
/// <param name="OtherFace">The higher face of a two-dice combination; otherwise 0.</param>
/// <param name="Total">The total a total gate names; otherwise 0.</param>
public readonly record struct Gate(int Id, GateKind Kind, int Face, int OtherFace, int Total);

/// <summary>The 52 gates in the client's numbering.</summary>
public static class Gates
{
    public const int Count = 52;

    private static readonly Gate[] Table = Build();

    /// <summary>Every gate, by ascending id (index = id − 1).</summary>
    public static IReadOnlyList<Gate> All => Table;

    public static bool IsValid(int id) => id is >= 1 and <= Count;

    public static Gate Of(int id) =>
        IsValid(id) ? Table[id - 1] : throw new ArgumentOutOfRangeException(nameof(id), id, "A gate id is 1 to 52.");

    /// <summary>The ids of every gate <paramref name="dice"/> win, ascending. Never empty: a single-face gate always wins.</summary>
    public static IReadOnlyList<int> Winning(Dice dice)
    {
        var winning = new List<int>();
        foreach (var gate in Table)
        {
            if (Paytable.ReturnMultiple(gate, dice) > 0)
            {
                winning.Add(gate.Id);
            }
        }

        return winning;
    }

    // Config3979.ts:420-473: 1 Chan, 2 Le, 3 Tai, 4 Xiu, 5-10 one-oneDice..six-sixDice, 11 anyThree,
    // 12-17 one-one-oneDice..six-six-sixDice, 18-32 one-twoDice..five-sixDice (lexicographic), 33-38 oneDice..sixDice,
    // 39-52 four..sevenTeen.
    private static Gate[] Build()
    {
        var gates = new List<Gate>(Count)
        {
            new(1, GateKind.Even, 0, 0, 0),
            new(2, GateKind.Odd, 0, 0, 0),
            new(3, GateKind.Tai, 0, 0, 0),
            new(4, GateKind.Xiu, 0, 0, 0),
        };

        for (var face = 1; face <= 6; face++)
        {
            gates.Add(new Gate(gates.Count + 1, GateKind.SpecificDouble, face, 0, 0));
        }

        gates.Add(new Gate(gates.Count + 1, GateKind.AnyTriple, 0, 0, 0));
        for (var face = 1; face <= 6; face++)
        {
            gates.Add(new Gate(gates.Count + 1, GateKind.SpecificTriple, face, 0, 0));
        }

        for (var low = 1; low <= 5; low++)
        {
            for (var high = low + 1; high <= 6; high++)
            {
                gates.Add(new Gate(gates.Count + 1, GateKind.TwoDiceCombination, low, high, 0));
            }
        }

        for (var face = 1; face <= 6; face++)
        {
            gates.Add(new Gate(gates.Count + 1, GateKind.SingleFace, face, 0, 0));
        }

        for (var total = 4; total <= 17; total++)
        {
            gates.Add(new Gate(gates.Count + 1, GateKind.Total, 0, 0, total));
        }

        return gates.Count == Count ? [.. gates] : throw new InvalidOperationException("The gate table must hold 52 gates.");
    }
}
