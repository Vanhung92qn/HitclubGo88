using System.Collections.Frozen;
using System.Globalization;

namespace Games.Sicbo.Live;

/// <summary>
/// The 52 gates of Sicbo Live (gid 322, the C5 table 77783) as its page names them on the wire, and as the live money layer stores a bet
/// on them (docs/HOP-DONG-SICBO-LIVE.md §5.1). A stored gate is the family's own gate id, 1..52 (<see cref="Gates"/>: 1 Chẵn, 2 Lẻ,
/// 3 Tài, 4 Xỉu, 5–10 the doubles, 11 any triple, 12–17 the triples, 18–32 the two-dice combinations, 33–38 the single faces, 39–52 the
/// totals). The page spells each gate in lower case and compares it exactly (c5-sicbo-livestream r002/C5SBL_GameUltis.ts:35-145):
/// <c>even</c>, <c>odd</c>, <c>big</c>, <c>small</c>, <c>s_pair:F</c>, <c>triple</c>, <c>s_triple:F</c>, <c>pair:LH</c> (low face first),
/// <c>dice:F</c>, <c>points:T</c>. Pure.
/// </summary>
public static class SicboLiveGates
{
    /// <summary>The length of a Dealer result: three dice.</summary>
    public const int ResultLength = 3;

    private static readonly string[] Names = BuildNames();

    private static readonly FrozenDictionary<string, short> ByName =
        Names.Select((name, index) => (name, gate: (short)(index + 1))).ToFrozenDictionary(pair => pair.name, pair => pair.gate, StringComparer.Ordinal);

    /// <summary>Every gate as stored, ascending: 1..52.</summary>
    public static IReadOnlyList<short> All { get; } = [.. Enumerable.Range(1, Gates.Count).Select(id => (short)id)];

    /// <summary>The wire name of a stored gate.</summary>
    public static string NameOf(short gate) =>
        Gates.IsValid(gate)
            ? Names[gate - 1]
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Sicbo Live gate is 1 to 52.");

    /// <summary>The stored gate a wire name names, compared exactly (lower case, nothing around it); false for anything else.</summary>
    public static bool TryGateOf(string? name, out short gate)
    {
        if (name is not null && ByName.TryGetValue(name, out gate))
        {
            return true;
        }

        gate = 0;
        return false;
    }

    /// <summary>The family's gate a stored gate is.</summary>
    public static Gate GateOf(short gate) =>
        Gates.IsValid(gate)
            ? Gates.Of(gate)
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Sicbo Live gate is 1 to 52.");

    /// <summary>
    /// The Dealer's three dice as <c>game.live_round.result_raw</c> keeps them for 322: exactly three ASCII digits, each 1 to 6, in the order
    /// the dice came (<c>"145"</c>; docs/HOP-DONG-SICBO-LIVE.md §9 — 6 064 rounds on prod, none with a comma). Null for anything else — a
    /// comma form, a 0 or a 7, a full-width digit, a space —: never read on a guess.
    /// </summary>
    public static Dice? DiceOf(string? resultRaw)
    {
        if (resultRaw is not { Length: ResultLength } || !IsFace(resultRaw[0]) || !IsFace(resultRaw[1]) || !IsFace(resultRaw[2]))
        {
            return null;
        }

        return new Dice(resultRaw[0] - '0', resultRaw[1] - '0', resultRaw[2] - '0');
    }

    private static bool IsFace(char c) => c is >= '1' and <= '6';

    private static string[] BuildNames()
    {
        var names = new string[Gates.Count];
        foreach (var gate in Gates.All)
        {
            names[gate.Id - 1] = gate.Kind switch
            {
                GateKind.Even => "even",
                GateKind.Odd => "odd",
                GateKind.Tai => "big",
                GateKind.Xiu => "small",
                GateKind.SpecificDouble => Name("s_pair:", gate.Face),
                GateKind.AnyTriple => "triple",
                GateKind.SpecificTriple => Name("s_triple:", gate.Face),
                GateKind.TwoDiceCombination => string.Create(CultureInfo.InvariantCulture, $"pair:{gate.Face}{gate.OtherFace}"),
                GateKind.SingleFace => Name("dice:", gate.Face),
                GateKind.Total => Name("points:", gate.Total),
                _ => throw new InvalidOperationException($"Gate {gate.Id} has no Sicbo Live name."),
            };
        }

        return names;
    }

    private static string Name(string prefix, int value) => prefix + value.ToString(CultureInfo.InvariantCulture);
}
