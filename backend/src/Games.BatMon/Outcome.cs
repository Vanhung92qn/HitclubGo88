namespace Games.BatMon;

/// <summary>
/// Where the four wheels stop: one gate per wheel. Four wheels on one gate is the jackpot pattern (docs/cong/go88/HOP-DONG-BAT-MON.md
/// §8.4; docs/THIET-KE-HU.md §13): only the admin's pop lays it, a round of its own never does, so a fair round is one of
/// <see cref="NormalCount"/> outcomes, each equally likely.
/// </summary>
public sealed class Outcome : IEquatable<Outcome>
{
    /// <summary>8⁴ − 8: every outcome but the eight jackpot patterns.</summary>
    public const int NormalCount = 4_088;

    private static readonly Lazy<IReadOnlyList<Outcome>> NormalOutcomes = new(() => ListNormal());

    private readonly int[] _gates;

    private Outcome(int[] gates)
    {
        _gates = gates;
    }

    /// <summary>The gate each wheel stops on, wheel 0 first.</summary>
    public IReadOnlyList<int> Gates => _gates;

    /// <summary>The wire's form: the client's cell id of each wheel's stop (<c>rs.d</c>: element i on wheel i).</summary>
    public IReadOnlyList<int> Cells => Wheels.CellsOfGates(_gates);

    /// <summary>All four wheels on one gate: the jackpot's pattern.</summary>
    public bool IsJackpotPattern => _gates.All(gate => gate == _gates[0]);

    /// <summary>How many wheels stop on <paramref name="gate"/>.</summary>
    public int HitsOn(int gate) => Wheels.IsGate(gate)
        ? _gates.Count(stop => stop == gate)
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate.");

    /// <summary>Every outcome a fair round can have, each once, in a fixed order (wheel 0 slowest).</summary>
    public static IReadOnlyList<Outcome> Normal => NormalOutcomes.Value;

    public static Outcome Of(IReadOnlyList<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (gates.Count != Wheels.Count)
        {
            throw new ArgumentException($"One gate per wheel, {Wheels.Count} in all.", nameof(gates));
        }

        if (!gates.All(Wheels.IsGate))
        {
            throw new ArgumentOutOfRangeException(nameof(gates), "Every stop is a gate 0..7.");
        }

        return new Outcome([.. gates]);
    }

    /// <summary>From the wire's cells: element i must be a cell of wheel i.</summary>
    public static Outcome OfCells(IReadOnlyList<int> cells) => new(Wheels.GatesOfCells(cells));

    /// <summary>The jackpot's pattern on <paramref name="gate"/>: every wheel on it.</summary>
    public static Outcome Jackpot(int gate) => Wheels.IsGate(gate)
        ? new Outcome([gate, gate, gate, gate])
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate.");

    /// <summary>
    /// A fair round: each wheel stops on a gate drawn evenly and on its own, drawn again whole while it makes the jackpot's pattern — so
    /// each of the <see cref="NormalCount"/> outcomes is equally likely and the pattern never comes but by the admin's pop.
    /// </summary>
    public static Outcome Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        while (true)
        {
            var gates = new int[Wheels.Count];
            for (var wheel = 0; wheel < gates.Length; wheel++)
            {
                gates[wheel] = random.NextBelow(Wheels.Gates);
            }

            var outcome = new Outcome(gates);
            if (!outcome.IsJackpotPattern)
            {
                return outcome;
            }
        }
    }

    public bool Equals(Outcome? other) => other is not null && _gates.AsSpan().SequenceEqual(other._gates);

    public override bool Equals(object? obj) => Equals(obj as Outcome);

    public override int GetHashCode() => HashCode.Combine(_gates[0], _gates[1], _gates[2], _gates[3]);

    public override string ToString() => $"[{string.Join(", ", _gates)}]";

    private static List<Outcome> ListNormal()
    {
        var all = new List<Outcome>(NormalCount);
        for (var code = 0; code < Wheels.Gates * Wheels.Gates * Wheels.Gates * Wheels.Gates; code++)
        {
            var gates = new[] { code / 512, code / 64 % 8, code / 8 % 8, code % 8 };
            var outcome = new Outcome(gates);
            if (!outcome.IsJackpotPattern)
            {
                all.Add(outcome);
            }
        }

        return all;
    }
}

/// <summary>
/// The round's X2 cells: one per wheel (table A, the lead's, 2026-12-17; docs/cong/go88/HOP-DONG-BAT-MON.md §2), each on a gate drawn
/// evenly and on its own. A wheel that stops on its X2 cell counts twice for that gate (<see cref="Paytable"/>). Drawn inside the
/// transaction that closes the bets and shown only after it commits: a gate with a known X2 is worth more than its stake (§7).
/// </summary>
public sealed class BonusCells : IEquatable<BonusCells>
{
    /// <summary>X2 cells per wheel: table A. The exhaustive test pins the return this gives (1141/1168).</summary>
    public const int PerWheel = 1;

    private readonly int[] _gates;

    private BonusCells(int[] gates)
    {
        _gates = gates;
    }

    /// <summary>The gate of each wheel's X2 cell, wheel 0 first.</summary>
    public IReadOnlyList<int> Gates => _gates;

    /// <summary>The wire's form (<c>bse</c> of 6026 and 6000): the client's cell id of each wheel's X2 cell, element i on wheel i.</summary>
    public IReadOnlyList<int> Cells => Wheels.CellsOfGates(_gates);

    /// <summary>Whether <paramref name="wheel"/>'s X2 cell is on <paramref name="gate"/>.</summary>
    public bool IsDoubled(int wheel, int gate) => Wheels.IsWheel(wheel) && _gates[wheel] == gate;

    /// <summary>
    /// The bet history's form (<c>bse</c> of a bet row): the positions 0..3 of the balls that stopped on their wheel's X2 cell. The client
    /// indexes four buttons over the four balls with them (T058/ItemBetHistory8Gate.ts:101-108; docs/cong/go88/HOP-DONG-BAT-MON.md §10).
    /// </summary>
    public IReadOnlyList<int> PositionsHit(Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var hit = new List<int>(Wheels.Count);
        for (var wheel = 0; wheel < Wheels.Count; wheel++)
        {
            if (outcome.Gates[wheel] == _gates[wheel])
            {
                hit.Add(wheel);
            }
        }

        return hit;
    }

    public static BonusCells Of(IReadOnlyList<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (gates.Count != Wheels.Count * PerWheel)
        {
            throw new ArgumentException($"{PerWheel} X2 cell per wheel, {Wheels.Count * PerWheel} in all.", nameof(gates));
        }

        if (!gates.All(Wheels.IsGate))
        {
            throw new ArgumentOutOfRangeException(nameof(gates), "Every X2 cell is on a gate 0..7.");
        }

        return new BonusCells([.. gates]);
    }

    /// <summary>From the wire's cells: element i must be a cell of wheel i.</summary>
    public static BonusCells OfCells(IReadOnlyList<int> cells) => new(Wheels.GatesOfCells(cells));

    /// <summary>Table A: on each wheel, one cell drawn evenly over its eight gates, on its own.</summary>
    public static BonusCells Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var gates = new int[Wheels.Count];
        for (var wheel = 0; wheel < gates.Length; wheel++)
        {
            gates[wheel] = random.NextBelow(Wheels.Gates);
        }

        return new BonusCells(gates);
    }

    public bool Equals(BonusCells? other) => other is not null && _gates.AsSpan().SequenceEqual(other._gates);

    public override bool Equals(object? obj) => Equals(obj as BonusCells);

    public override int GetHashCode() => HashCode.Combine(_gates[0], _gates[1], _gates[2], _gates[3]);

    public override string ToString() => $"[{string.Join(", ", _gates)}]";
}
