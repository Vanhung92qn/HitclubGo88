using System.Collections.Frozen;
using System.Globalization;

namespace Games.Roulette.Live;

/// <summary>
/// The gates of Roulette C5 (gid 435, the C5 table 77886) as its page names them on the wire, and as the live money layer stores a bet on
/// them (docs/HOP-DONG-ROULETTE-C5.md §4). A stored gate is the family's own gate id (<see cref="Gates"/>: a number N is N + 1, the rest
/// 39..160), so this version keeps no table of its own. The page builds a name as its bet type, then ":" and the cell's id for an inside bet
/// (c5-roullet r000/C5RoulletBetView.ts:162, r000/C5RoulletBetItem.ts:24-43): <c>straight:17</c>, <c>split:0_1</c>, <c>street:1_2_3</c>,
/// <c>trio:0_1_2</c>, <c>corner:1_2_4_5</c>, <c>six_line:1_2_3_4_5_6</c> — the numbers ascending, joined by "_" — and the outside bets bare:
/// <c>red</c>, <c>black</c>, <c>even</c>, <c>odd</c>, <c>low</c>, <c>high</c>, <c>dozen_1..3</c>, <c>column_1..3</c>. 156 gates: the family's
/// 157 less the basket 0-1-2-3, whose cell the page's scene holds switched off. Names are compared exactly. Pure.
/// </summary>
public static class RouletteLiveGates
{
    /// <summary>How many gates the page can bet on.</summary>
    public const int Count = 156;

    private static readonly GateInfo[] Playable = [.. Roulette.Gates.All.Where(gate => !IsBasket(gate))];

    private static readonly FrozenDictionary<short, string> NameByGate =
        Playable.ToFrozenDictionary(gate => (short)gate.Id, BuildName);

    private static readonly FrozenDictionary<string, short> GateByName =
        NameByGate.ToFrozenDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    /// <summary>Every gate as stored, ascending.</summary>
    public static IReadOnlyList<short> All { get; } = [.. Playable.Select(gate => (short)gate.Id)];

    /// <summary>Whether <paramref name="gate"/> is one the page can bet on.</summary>
    public static bool IsValid(short gate) => NameByGate.ContainsKey(gate);

    /// <summary>The wire name of a stored gate.</summary>
    public static string NameOf(short gate) =>
        NameByGate.TryGetValue(gate, out var name)
            ? name
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Roulette C5.");

    /// <summary>The stored gate a wire name names, compared exactly (lower case, nothing around it); false for anything else.</summary>
    public static bool TryGateOf(string? name, out short gate)
    {
        if (name is not null && GateByName.TryGetValue(name, out gate))
        {
            return true;
        }

        gate = 0;
        return false;
    }

    /// <summary>The family's gate a stored gate is: its group and the numbers it wins on.</summary>
    public static GateInfo InfoOf(short gate) =>
        IsValid(gate)
            ? Roulette.Gates.Of(gate)
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Roulette C5.");

    /// <summary>The straight bet on a number.</summary>
    public static short StraightOf(int number) => (short)Roulette.Gates.StraightOf(number);

    private static bool IsBasket(GateInfo gate) => gate.Group == GateGroup.Corner && gate.Numbers.Contains(0);

    private static string BuildName(GateInfo gate) => gate.Group switch
    {
        GateGroup.Straight => "straight:" + Joined(gate),
        GateGroup.Split => "split:" + Joined(gate),
        // The family keeps the two trios with the streets (both pay as a street); the page names them apart.
        GateGroup.Street => (gate.Numbers.Contains(0) ? "trio:" : "street:") + Joined(gate),
        GateGroup.Corner => "corner:" + Joined(gate),
        GateGroup.Line => "six_line:" + Joined(gate),
        GateGroup.Column => "column_" + Text(gate.Numbers[0]),
        GateGroup.Dozen => "dozen_" + Text((gate.Numbers[0] / 12) + 1),
        GateGroup.RedBlack => gate.Numbers.Contains(1) ? "red" : "black",
        GateGroup.OddEven => gate.Numbers.Contains(1) ? "odd" : "even",
        GateGroup.LowHigh => gate.Numbers.Contains(1) ? "low" : "high",
        _ => throw new InvalidOperationException($"Gate {gate.Id} has no Roulette C5 name."),
    };

    private static string Joined(GateInfo gate) => string.Join('_', gate.Numbers.Select(Text));

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
