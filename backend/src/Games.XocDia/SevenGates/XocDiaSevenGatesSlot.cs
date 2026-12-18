namespace Games.XocDia.SevenGates;

/// <summary>How a round's slot cells are drawn (<see cref="XocDiaSevenGatesSlot.Draw"/>): what the round's jackpot needs them to say.</summary>
public enum SlotDraw
{
    /// <summary>Every cell on its own: the round pops by its own result when three or four show the bowl's figure.</summary>
    Free = 0,

    /// <summary>An operator's ask pops the round, someone standing on its gate: three or four cells show the bowl's figure.</summary>
    Popping = 1,

    /// <summary>Nobody stands on the pop's gate: fewer than three cells show the bowl's figure — never a pattern that pays nobody.</summary>
    NotPopping = 2,
}

/// <summary>
/// The Phoenix room's jackpot slot (HOP-DONG-XOC-DIA, "Hũ Phụng"; the lead, 2026-12-18): four cells, each one of the five figures
/// of the bowl — its white coins, 0 to 4, the five frames each column of the client's slot shows (XocDiaSlotCot.ts:43,
/// <c>listItemSpriteFrame[this.result]</c>). The client's rule (PopupBauCuaLSHu.ts:52): three cells alike and alike the bowl's result
/// pop the jackpot, on the bowl's own gate (<see cref="GateOf"/>). The cells are drawn at the round's close, after the bowl is
/// final, outside its MD5 commitment. Each cell shows the bowl's figure with chance <see cref="MatchWeight"/> / <see cref="Weights"/>
/// (0.0657), otherwise one of the four other figures, each <see cref="OtherWeight"/> / <see cref="Weights"/>: a round pops on its
/// own about once in 927 (the lead chose about three pops a day). Pure: the random source is handed in — the cryptographic one in
/// production (CLAUDE.md rule 15).
/// </summary>
public static class XocDiaSevenGatesSlot
{
    /// <summary>The slot's cells.</summary>
    public const int Cells = 4;

    /// <summary>The figures a cell shows: the bowl's white coins, 0 to 4.</summary>
    public const int Figures = Gates.MaxWhiteCount + 1;

    /// <summary>The cells alike the bowl's figure that pop the jackpot (the client's "3 kết quả").</summary>
    public const int PopsAt = 3;

    /// <summary>A cell is drawn as a number below this.</summary>
    public const int Weights = 40_000;

    /// <summary>The numbers that show the bowl's figure: p = 2628 / 40000 = 0.0657.</summary>
    public const int MatchWeight = 2_628;

    /// <summary>The numbers that show each of the four other figures: (40000 − 2628) / 4.</summary>
    public const int OtherWeight = (Weights - MatchWeight) / (Figures - 1);

    /// <summary>
    /// A popping slot shows four alike against three alike as p⁴ to 4 p³ (1 − p) — as p to 4 (1 − p), the four the odd cell's
    /// places: drawn as a number below this (2628 + 4 × 37372 = 152116), four alike under <see cref="MatchWeight"/>.
    /// </summary>
    public const int PoppingWeights = MatchWeight + (Cells * (Weights - MatchWeight));

    /// <summary>The most draws a slot that must not pop takes before it gives up (about one draw in 927 is refused).</summary>
    public const int MostDraws = 32;

    /// <summary>The gate the jackpot pops on for a bowl of <paramref name="figure"/> white coins: its one single gate — never Chẵn or Lẻ.</summary>
    public static Gate GateOf(int figure) => figure switch
    {
        0 => Gate.FourRed,
        1 => Gate.ThreeRed,
        2 => Gate.DoublePair,
        3 => Gate.ThreeWhite,
        4 => Gate.FourWhite,
        _ => throw new ArgumentOutOfRangeException(nameof(figure), figure, "A figure is 0 to 4 white coins."),
    };

    /// <summary>How many of <paramref name="cells"/> show <paramref name="figure"/>.</summary>
    public static int Matches(IReadOnlyList<int> cells, int figure)
    {
        Check(cells);
        return cells.Count(cell => cell == figure);
    }

    /// <summary>Whether <paramref name="cells"/> pop the jackpot of a bowl of <paramref name="figure"/>: three or four alike it.</summary>
    public static bool Pops(IReadOnlyList<int> cells, int figure) => Matches(cells, figure) >= PopsAt;

    /// <summary>Four cells for a bowl of <paramref name="figure"/> white coins, drawn as <paramref name="draw"/> asks.</summary>
    public static IReadOnlyList<int> Draw(int figure, SlotDraw draw, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        _ = GateOf(figure);
        switch (draw)
        {
            case SlotDraw.Free:
                return DrawFree(figure, random);
            case SlotDraw.Popping:
                return DrawPopping(figure, random);
            case SlotDraw.NotPopping:
                for (var tries = 0; tries < MostDraws; tries++)
                {
                    var cells = DrawFree(figure, random);
                    if (!Pops(cells, figure))
                    {
                        return cells;
                    }
                }

                // Never in practice (one in 927 to the power 32): refused, never laid as a pattern that pays nobody (rule 16).
                throw new InvalidOperationException($"No slot below {PopsAt} alike after {MostDraws} draws.");
            default:
                throw new ArgumentOutOfRangeException(nameof(draw), draw, "Not a way to draw the slot.");
        }
    }

    // One figure other than `figure`, each of the four alike: `index` 0 to 3.
    private static int Other(int figure, int index) => index < figure ? index : index + 1;

    private static int[] DrawFree(int figure, IRandomSource random)
    {
        var cells = new int[Cells];
        for (var k = 0; k < Cells; k++)
        {
            var drawn = random.NextBelow(Weights);
            cells[k] = drawn < MatchWeight ? figure : Other(figure, (drawn - MatchWeight) / OtherWeight);
        }

        return cells;
    }

    // Three or four alike, as the free draw has them given that it pops: four with chance p / (p + 4 (1 − p)); otherwise one cell,
    // any of the four alike, shows one of the four other figures alike.
    private static int[] DrawPopping(int figure, IRandomSource random)
    {
        var cells = Enumerable.Repeat(figure, Cells).ToArray();
        if (random.NextBelow(PoppingWeights) < MatchWeight)
        {
            return cells;
        }

        cells[random.NextBelow(Cells)] = Other(figure, random.NextBelow(Figures - 1));
        return cells;
    }

    private static void Check(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != Cells || cells.Any(cell => cell is < 0 or >= Figures))
        {
            throw new ArgumentException($"A slot is {Cells} cells of 0 to {Figures - 1}.", nameof(cells));
        }
    }
}
