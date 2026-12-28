namespace Games.Slots.Aztec;

/// <summary>
/// What one symbol won on a board: the reels its run covered, the ways over them, what that pays in coins, and every cell it
/// lit. The client is told one of these for each symbol that paid (<c>line_wins</c>, <c>symbol_win_ways_count</c>,
/// <c>winning_positions</c>, <c>top_winning_positions</c>; T778/C6_AZTEC_FullApiAdapter.ts:160-184 <c>getWins</c>).
/// </summary>
/// <param name="Symbol">The symbol that paid; never Wild, which pays nothing of its own, and never Scatter.</param>
/// <param name="Reels">How many reels the run covered, from the leftmost: 3 to 6.</param>
/// <param name="Ways">How many ways the run had: the product of the matching symbols on each of those reels.</param>
/// <param name="Coins">What it pays, in coins, the step's multiplier included.</param>
/// <param name="Cells">The main cells it lit, ascending, as the wire numbers the thirty.</param>
/// <param name="TopCells">The cells of the top row it lit, ascending.</param>
public sealed record AztecWin(short Symbol, int Reels, int Ways, long Coins, IReadOnlyList<int> Cells, IReadOnlyList<int> TopCells);

/// <summary>
/// The ways of Kho Báu Aztec. A way is one choice of a matching symbol on each reel of the run, counted from the leftmost reel
/// and over reels standing side by side; a tall box counts as ONE symbol however many cells it fills, which is what makes the
/// board's ways run from 5·3·3·3·3·5 = 2,025 to 5·6·6·6·6·5 = 32,400 (the rule page in
/// assets/resources/c6-resources/c6-aztec/textures/i18n/vi/). A win pays <c>table × coin × ways × multiplier</c>; everything
/// here is in coins, so the coin itself is the session store's business.
/// </summary>
public static class AztecWays
{
    /// <summary>Where a paying symbol sits in <see cref="AztecSymbols.Paying"/>; −1 for the Wild and the Scatter.</summary>
    private static int IndexOf(short symbol) => symbol switch
    {
        AztecSymbols.Yellow => 0,
        AztecSymbols.Red => 1,
        AztecSymbols.Pink => 2,
        AztecSymbols.Violet => 3,
        AztecSymbols.Blue => 4,
        AztecSymbols.Green => 5,
        AztecSymbols.Ace => 6,
        AztecSymbols.King => 7,
        AztecSymbols.Queen => 8,
        AztecSymbols.Jack => 9,
        AztecSymbols.Ten => 10,
        _ => -1,
    };

    /// <summary>How many symbols each reel shows, left to right: what their product is the board's ways.</summary>
    /// <remarks>Read off the boxes rather than off the symbols: the outer two reels always show five, and a middle reel shows six less what a box of two to four cells swallows.</remarks>
    public static int[] PerReel(AztecBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var counts = new int[AztecBoard.Reels];
        for (var reel = 0; reel < AztecBoard.Reels; reel++)
        {
            counts[reel] = AztecBoard.Rows + (AztecBoard.HasTop(reel) ? 1 : 0) - (board.BoxOn(reel) is { } box ? box.Height - 1 : 0);
        }

        return counts;
    }

    /// <summary>The board's ways: the product of <see cref="PerReel"/>.</summary>
    public static int Count(AztecBoard board)
    {
        var ways = 1;
        foreach (var count in PerReel(board))
        {
            ways = checked(ways * count);
        }

        return ways;
    }

    /// <summary>
    /// Everything the board pays, richest symbol first. One symbol pays once: its run is the longest one from the leftmost
    /// reel, and a Wild on the way stands in for it (<see cref="AztecSymbols.SubstitutedBy"/>).
    /// </summary>
    /// <param name="multiplier">The step's multiplier, which every win of the step is paid at.</param>
    public static IReadOnlyList<AztecWin> Read(AztecBoard board, int multiplier)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentOutOfRangeException.ThrowIfLessThan(multiplier, 1);
        var kinds = AztecSymbols.Paying.Count;
        var units = new IReadOnlyList<AztecUnit>[AztecBoard.Reels];
        var counts = new int[AztecBoard.Reels * kinds];
        var wilds = new int[AztecBoard.Reels];
        for (var reel = 0; reel < AztecBoard.Reels; reel++)
        {
            units[reel] = board.Units(reel);
            foreach (var unit in units[reel])
            {
                if (unit.Symbol == AztecSymbols.Wild)
                {
                    wilds[reel]++;
                }
                else if (IndexOf(unit.Symbol) is var index and >= 0)
                {
                    counts[(reel * kinds) + index]++;
                }
            }
        }

        List<AztecWin>? wins = null;
        for (var index = 0; index < kinds; index++)
        {
            var run = 0;
            var ways = 1;
            for (var reel = 0; reel < AztecBoard.Reels; reel++)
            {
                var matching = counts[(reel * kinds) + index] + wilds[reel];
                if (matching == 0)
                {
                    break;
                }

                run++;
                ways = checked(ways * matching);
            }

            var symbol = AztecSymbols.Paying[index];
            if (run < AztecSymbols.ShortestRun)
            {
                continue;
            }

            var coins = checked((long)AztecSymbols.Pay(symbol, run) * ways * multiplier);
            if (coins <= 0)
            {
                continue;
            }

            var cells = new List<int>();
            var tops = new List<int>();
            for (var reel = 0; reel < run; reel++)
            {
                foreach (var unit in units[reel])
                {
                    if (unit.Symbol != symbol && unit.Symbol != AztecSymbols.Wild)
                    {
                        continue;
                    }

                    if (unit.IsTop)
                    {
                        tops.Add(unit.TopCell);
                    }
                    else
                    {
                        cells.AddRange(unit.Cells);
                    }
                }
            }

            cells.Sort();
            tops.Sort();
            (wins ??= []).Add(new AztecWin(symbol, run, ways, coins, cells, tops));
        }

        return (IReadOnlyList<AztecWin>?)wins ?? [];
    }

    /// <summary>What the wins pay in all, in coins.</summary>
    public static long Coins(IReadOnlyList<AztecWin> wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var coins = 0L;
        foreach (var win in wins)
        {
            coins = checked(coins + win.Coins);
        }

        return coins;
    }
}
