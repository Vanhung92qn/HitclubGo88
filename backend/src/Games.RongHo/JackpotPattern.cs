namespace Games.RongHo;

/// <summary>
/// What a round that pops the jackpot shows (docs/THIET-KE-HU.md model A; docs/THIET-KE-RONG-HO.md §8): the client prints
/// "5 màu giống nhau và trùng với cửa thắng sẽ nổ hũ", and the owner matched the colours to the gates by the bet areas'
/// artwork (2026-10-29, Q5): gold (4) for Rồng, purple (3) for Hổ, green (5) for Hòa. A pop is asked on one of those three
/// gates; its round deals a pair that side wins — every such pair of the shoe equally likely — and shows five gems of the
/// gate's colour. Black and red never pop, and a round that does not pop never shows five alike (<see cref="SlotGems.Draw"/>).
/// Pure.
/// </summary>
public static class JackpotPattern
{
    /// <summary>The gates a pop can be asked on: the three sides.</summary>
    public static IReadOnlyList<Gate> Gates { get; } = [Gate.Dragon, Gate.Tiger, Gate.Tie];

    /// <summary>Whether a pop can be asked on <paramref name="gate"/>.</summary>
    public static bool Pops(Gate gate) => gate is Gate.Dragon or Gate.Tiger or Gate.Tie;

    /// <summary>The gem colour of a popping gate: gold for Rồng, purple for Hổ, green for Hòa.</summary>
    public static int ColourOf(Gate gate) => gate switch
    {
        Gate.Dragon => 4,
        Gate.Tiger => 3,
        Gate.Tie => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Only Rồng, Hổ and Hòa pop the jackpot."),
    };

    /// <summary>The five gems of a round that pops on <paramref name="gate"/>: all of its colour.</summary>
    public static SlotGems GemsOf(Gate gate)
    {
        var colour = ColourOf(gate);
        return new SlotGems(colour, colour, colour, colour, colour);
    }

    /// <summary>
    /// The deal of a round that pops on <paramref name="gate"/>: one pair from <paramref name="source"/> among every pair of the
    /// shoe that side wins — Rồng's black and red alike in one draw, as the shoe deals them — so it looks like any deal of it.
    /// </summary>
    public static Coup DealFor(Gate gate, IRandomSource source) => gate switch
    {
        Gate.Dragon => Shoe.DealOfAny([CoupKind.DragonBlack, CoupKind.DragonRed], source),
        Gate.Tiger => Shoe.DealOfAny([CoupKind.TigerBlack, CoupKind.TigerRed], source),
        Gate.Tie => Shoe.DealOf(CoupKind.Tie, source),
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Only Rồng, Hổ and Hòa pop the jackpot."),
    };
}
