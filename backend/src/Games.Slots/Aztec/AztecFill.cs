namespace Games.Slots.Aztec;

/// <summary>
/// A tall box that changed when it won: silver turns gold on a new symbol, gold turns into a Wild. The client is told one of
/// these for each (<c>respin_state.symbol_state_transition</c>, keyed by a cell of the box); without it the block it already
/// draws cannot be matched to the one the next board shows and it prints "[C6_AZTEC] Skip …"
/// (T778/C6_AZTEC_FullApiAdapter.ts:394-443).
/// </summary>
/// <param name="Position">The box's lowest cell, as the wire numbers the thirty: the key the client looks it up by.</param>
/// <param name="OldSymbol">What it showed.</param>
/// <param name="NewSymbol">What it shows now.</param>
/// <param name="OldBoxType">Silver or gold, as it was.</param>
/// <param name="NewBoxType">Silver or gold, as it is now.</param>
public sealed record AztecTransform(int Position, short OldSymbol, short NewSymbol, short OldBoxType, short NewBoxType);

/// <summary>One step of a cascade: the board it leaves, what burst on the board before it, and what the boxes turned into.</summary>
/// <param name="Board">The board the next step stands on.</param>
/// <param name="Replaced">The main cells that burst, ascending, as the wire numbers the thirty. Never a cell of a box.</param>
/// <param name="TopReplaced">The cells of the top row that burst, ascending.</param>
/// <param name="Transforms">What each box that took part in a win turned into.</param>
public sealed record AztecCascade(
    AztecBoard Board, IReadOnlyList<int> Replaced, IReadOnlyList<int> TopReplaced, IReadOnlyList<AztecTransform> Transforms);

/// <summary>
/// How a board of Kho Báu Aztec is built and how a cascade moves it on. The rules alone: no clock, no I/O, no randomness of
/// its own (CLAUDE.md §8).
/// </summary>
public static class AztecFill
{
    /// <summary>
    /// A spin's opening board: the tall boxes first, then every cell the boxes leave, then the top row.
    /// </summary>
    /// <param name="free">Whether this is a free spin's board: the free round carries more boxes, and more gold ones.</param>
    /// <param name="plantScatters">
    /// How many Scatters the board must carry at the least, for a spin that was BOUGHT or that an operator ordered the free
    /// round of; 0 for an ordinary spin, whose Scatters are only what the draw gave it. Planting one only takes a symbol off
    /// the board, so it can break a run but never make one.
    /// </param>
    public static AztecBoard Opening(IRandomSource random, bool free, int plantScatters = 0)
    {
        ArgumentNullException.ThrowIfNull(random);
        var boxes = DrawBoxes(random, free);
        var main = new short[AztecBoard.Reels * AztecBoard.Rows];
        for (var reel = 0; reel < AztecBoard.Reels; reel++)
        {
            var box = boxes.FirstOrDefault(one => one.Reel == reel);
            if (box is not null)
            {
                var symbol = AztecOdds.BoxSymbols.Draw(random);
                for (var row = box.Bottom; row < box.Bottom + box.Height; row++)
                {
                    main[AztecBoard.At(reel, row)] = symbol;
                }
            }

            var table = AztecBoard.HasTop(reel) ? AztecOdds.MiddleOpening : AztecOdds.Outer(free, refill: false);
            for (var row = 0; row < AztecBoard.Rows; row++)
            {
                if (box is null || !box.Covers(row))
                {
                    main[AztecBoard.At(reel, row)] = table.Draw(random);
                }
            }
        }

        var top = new short[AztecBoard.TopCells];
        for (var cell = 0; cell < AztecBoard.TopCells; cell++)
        {
            top[cell] = AztecOdds.TopOpening.Draw(random);
        }

        Plant(main, boxes, plantScatters, random);
        return new AztecBoard(main, top, boxes);
    }

    /// <summary>
    /// A board that pays NOTHING, for a spin the auto-lose caught or an operator ordered to pay nothing: boards are drawn
    /// until one neither pays nor carries enough Scatters to buy a free round. 🔴 The Scatters are held down too, because a
    /// board that paid nothing and opened a round would still pay through the round.
    /// </summary>
    /// <param name="plantScatters">
    /// As <see cref="Opening"/>: a BOUGHT spin the auto-lose caught still opens the round it was paid for, so its board still
    /// carries the Scatters — and pays nothing, planting taking symbols off the board and never putting a run on it.
    /// </param>
    public static AztecBoard Losing(IRandomSource random, bool free, int plantScatters = 0)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var draw = 0; draw < AztecOdds.LosingDraws; draw++)
        {
            var board = Opening(random, free, plantScatters);
            if (AztecWays.Read(board, 1).Count == 0
                && (plantScatters >= AztecOdds.ScattersForFree || board.Scatters() < AztecOdds.ScattersForFree))
            {
                return board;
            }
        }

        throw new InvalidOperationException("No board of Kho Báu Aztec that pays nothing was found; the brake is broken rather than open.");
    }

    /// <summary>
    /// A board for a spin that is aiming at a big win an operator ordered: boards are drawn until one pays at least
    /// <paramref name="atLeastCoins"/> at <paramref name="multiplier"/>, and the richest of the draws if none of them does.
    /// A spin aims at a SHARE of what the round still owes, so one short draw costs the round nothing: the next spin aims at
    /// what is left, and the round's last spin is given the Scatters to retrigger while it still owes
    /// (<see cref="AztecGame.Advance"/>).
    /// </summary>
    /// <param name="free">As <see cref="Opening"/>.</param>
    /// <param name="plantScatters">As <see cref="Opening"/>; the planting still only takes symbols off the board.</param>
    /// <param name="atLeastCoins">What this board should pay, in coins, at the multiplier it will be read at.</param>
    /// <param name="multiplier">The multiplier this spin runs at: the same number the step will be read with.</param>
    public static AztecBoard Aimed(IRandomSource random, bool free, int plantScatters, long atLeastCoins, int multiplier)
    {
        ArgumentNullException.ThrowIfNull(random);
        AztecBoard? richest = null;
        var most = -1L;
        for (var draw = 0; draw < AztecOdds.AimedDraws; draw++)
        {
            var board = Opening(random, free, plantScatters);
            var coins = AztecWays.Coins(AztecWays.Read(board, multiplier));
            if (coins >= atLeastCoins)
            {
                return board;
            }

            if (coins > most)
            {
                most = coins;
                richest = board;
            }
        }

        return richest ?? throw new InvalidOperationException("No board of Kho Báu Aztec was drawn for a big win; the brake is broken rather than open.");
    }

    /// <summary>
    /// The step after a board that paid: what won bursts, the boxes that took part turn, what is left falls to the bottom of
    /// its own stretch of the reel, and the holes are filled.
    /// </summary>
    /// <remarks>
    /// 🔴 A box never moves and never falls. It splits its reel into the cells below it and the cells above it, and each of
    /// those falls on its own; the top row does not fall at all, each of its four cells being a reel of one. That is what
    /// keeps every box where the client last drew it, which is the only way its reconcile can carry a block over
    /// (T778/C6_AZTEC_FullApiAdapter.ts:337-392).
    /// </remarks>
    public static AztecCascade Next(AztecBoard board, IReadOnlyList<AztecWin> wins, bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(wins);
        ArgumentNullException.ThrowIfNull(random);

        var lit = new HashSet<int>();
        var litTop = new HashSet<int>();
        foreach (var win in wins)
        {
            lit.UnionWith(win.Cells);
            litTop.UnionWith(win.TopCells);
        }

        // What each box that took part turns into. A silver one turns gold on a new symbol; a gold one turns into a Wild;
        // one that is already a Wild has nowhere left to go and is simply kept.
        var boxes = new List<AztecBox>(board.Boxes.Count);
        var transforms = new List<AztecTransform>();
        var boxSymbols = new Dictionary<int, short>();
        foreach (var box in board.Boxes.OrderBy(one => one.Reel))
        {
            var was = board.Main[AztecBoard.At(box.Reel, box.Bottom)];
            var took = lit.Contains(box.FirstPosition);
            if (took && was == AztecSymbols.Wild)
            {
                // 🔴 A box that is already a Wild has nowhere left to climb, so it BURSTS like any other winning symbol and
                // its reel is free of a box for the rest of the cascade. Keeping it would end the game: a Wild standing for
                // ever on two of the middle reels makes every symbol of reel 0 a three-reel run, and the cascade would run
                // to the brake every single spin (measured: 29.5 steps a free spin against 2.6).
                continue;
            }

            var type = box.BoxType;
            var symbol = was;
            if (took && box.BoxType == AztecBox.Silver)
            {
                type = AztecBox.Gold;
                symbol = AztecOdds.BoxSymbols.Draw(random);
            }
            else if (took)
            {
                symbol = AztecSymbols.Wild;
            }

            if (symbol != was || type != box.BoxType)
            {
                transforms.Add(new AztecTransform(box.FirstPosition, was, symbol, box.BoxType, type));
            }

            boxes.Add(box with { BoxType = type });
            boxSymbols[box.Reel] = symbol;
        }

        // Only the cells OUTSIDE a box burst: a box that won turned instead, and the client is told so.
        var burst = new List<int>();
        foreach (var at in lit)
        {
            var reel = at / AztecBoard.Rows;
            if (boxes.FirstOrDefault(one => one.Reel == reel) is { } standing && standing.Covers(at % AztecBoard.Rows))
            {
                continue;
            }

            burst.Add(at);
        }

        burst.Sort();
        var gone = new HashSet<int>(burst);
        var main = new short[AztecBoard.Reels * AztecBoard.Rows];
        for (var reel = 0; reel < AztecBoard.Reels; reel++)
        {
            var box = boxes.FirstOrDefault(one => one.Reel == reel);
            if (box is not null)
            {
                for (var row = box.Bottom; row < box.Bottom + box.Height; row++)
                {
                    main[AztecBoard.At(reel, row)] = boxSymbols[reel];
                }

                Fall(board, main, gone, reel, 0, box.Bottom, free, random);
                Fall(board, main, gone, reel, box.Bottom + box.Height, AztecBoard.Rows, free, random);
            }
            else
            {
                Fall(board, main, gone, reel, 0, AztecBoard.Rows, free, random);
            }
        }

        var top = board.Top.ToArray();
        foreach (var cell in litTop)
        {
            top[cell] = AztecOdds.TopOpening.Draw(random);
        }

        return new AztecCascade(new AztecBoard(main, top, boxes), burst, [.. litTop.Order()], transforms);
    }

    /// <summary>One stretch of a reel between the floor, a box and the ceiling: what survived falls to its bottom, the rest is filled.</summary>
    private static void Fall(
        AztecBoard board, short[] main, HashSet<int> gone, int reel, int from, int to, bool free, IRandomSource random)
    {
        var row = from;
        for (var was = from; was < to; was++)
        {
            var at = AztecBoard.At(reel, was);
            if (gone.Contains(at))
            {
                continue;
            }

            main[AztecBoard.At(reel, row)] = board.Main[at];
            row++;
        }

        var table = AztecBoard.HasTop(reel) ? AztecOdds.MiddleRefill : AztecOdds.Outer(free, refill: true);
        for (; row < to; row++)
        {
            main[AztecBoard.At(reel, row)] = table.Draw(random);
        }
    }

    /// <summary>The tall boxes of an opening board: each of the middle four reels may carry one, of its own height and metal.</summary>
    private static List<AztecBox> DrawBoxes(IRandomSource random, bool free)
    {
        var boxes = new List<AztecBox>();
        for (var reel = AztecBoard.FirstBoxReel; reel <= AztecBoard.LastBoxReel; reel++)
        {
            if (!AztecOdds.Comes(free ? AztecOdds.FreeBoxBp : AztecOdds.BoxBp, random))
            {
                continue;
            }

            var height = AztecBoard.ShortestBox + AztecOdds.Pick(AztecOdds.BoxHeightWeights, random);
            var bottom = random.NextBelow(AztecBoard.Rows - height + 1);
            var gold = AztecOdds.Comes(free ? AztecOdds.FreeGoldBp : AztecOdds.GoldBp, random);
            boxes.Add(new AztecBox(reel, bottom, height, gold ? AztecBox.Gold : AztecBox.Silver));
        }

        return boxes;
    }

    /// <summary>Lays Scatters on the board until it carries at least <paramref name="wanted"/> of them, never on a box.</summary>
    private static void Plant(short[] main, List<AztecBox> boxes, int wanted, IRandomSource random)
    {
        if (wanted <= 0)
        {
            return;
        }

        var free = new List<int>();
        for (var at = 0; at < main.Length; at++)
        {
            var reel = at / AztecBoard.Rows;
            if (boxes.Any(box => box.Reel == reel && box.Covers(at % AztecBoard.Rows)) || main[at] == AztecSymbols.Scatter)
            {
                continue;
            }

            free.Add(at);
        }

        var standing = main.Where((cell, at) => cell == AztecSymbols.Scatter
            && !boxes.Any(box => box.Reel == at / AztecBoard.Rows && box.Covers(at % AztecBoard.Rows))).Count();
        while (standing < wanted && free.Count > 0)
        {
            var at = free[random.NextBelow(free.Count)];
            free.Remove(at);
            main[at] = AztecSymbols.Scatter;
            standing++;
        }

        if (standing < wanted)
        {
            throw new InvalidOperationException("A board of Kho Báu Aztec with no room for the Scatters a bought round needs.");
        }
    }
}
