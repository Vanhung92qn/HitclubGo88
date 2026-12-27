using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Games.Slots.KhungLong;

/// <summary>What one entry of a step's script is (the wire's <c>scr</c>, built by the frames from these).</summary>
public enum KhungLongMoveKind : short
{
    /// <summary>A dinosaur walked a path and ate what it stepped on.</summary>
    Walk = 1,

    /// <summary>A special symbol was eaten and did what it does; the board after it is here.</summary>
    Transform = 2,

    /// <summary>A dinosaur's turn ended; the board after it is here.</summary>
    Settled = 3,
}

/// <summary>One symbol collected so far in a step, and how many of it: what the client reads to colour a Wild.</summary>
public sealed record KhungLongTally(short Symbol, int Count);

/// <summary>One move of a step's script.</summary>
/// <param name="Kind">What the move is.</param>
/// <param name="Actor">The dinosaur of a <see cref="KhungLongMoveKind.Walk"/> or <see cref="KhungLongMoveKind.Settled"/>; the special symbol of a <see cref="KhungLongMoveKind.Transform"/>.</param>
/// <param name="Path">Where the dinosaur went, its own cell first, every later cell beside the one before it — a cell it has eaten already is walked over again on the way back.</param>
/// <param name="Collected">What the step has collected up to the end of this walk, counted from its start.</param>
/// <param name="Board">The board after a transform or at the end of a turn; empty for a walk.</param>
public sealed record KhungLongMove(
    KhungLongMoveKind Kind,
    short Actor,
    IReadOnlyList<int> Path,
    IReadOnlyList<KhungLongTally> Collected,
    IReadOnlyList<short> Board);

/// <summary>One line of what a step paid: every cell of one food eaten in it (the wire's <c>pl</c>).</summary>
/// <param name="Symbol">The food.</param>
/// <param name="Cells">How many cells of it were collected.</param>
/// <param name="Each">What one of them pays in coins — the pay table at the food's level.</param>
public sealed record KhungLongPay(short Symbol, int Cells, int Each)
{
    /// <summary>What the line pays in coins.</summary>
    public long Coins => (long)Cells * Each;
}

/// <summary>What one step of a cascade did.</summary>
/// <param name="Board">The board it left, before anything falls.</param>
/// <param name="Moves">Its script.</param>
/// <param name="Pays">What its food paid.</param>
/// <param name="MultiplierCoins">What the multipliers eaten in it paid, in coins; they are not in <paramref name="Pays"/> — the client reads their worth out of their own code.</param>
/// <param name="Points">The points it put on the flower bar: every symbol collected but the Scatter.</param>
/// <param name="Scatters">The Scatters it collected.</param>
/// <param name="Eaten">Every cell it cleared, ascending.</param>
public sealed record KhungLongTurn(
    KhungLongBoard Board,
    IReadOnlyList<KhungLongMove> Moves,
    IReadOnlyList<KhungLongPay> Pays,
    long MultiplierCoins,
    int Points,
    int Scatters,
    IReadOnlyList<int> Eaten)
{
    /// <summary>What the step paid in coins, food and multipliers together.</summary>
    public long Coins => Pays.Sum(pay => pay.Coins) + MultiplierCoins;

    /// <summary>Whether anything at all was eaten: a step that ate nothing ends the cascade, unless something else keeps it going.</summary>
    public bool Ate => Eaten.Count > 0;
}

/// <summary>
/// One step of Khủng Long on a board that is already full: each dinosaur in turn walks over everything of its own colour it
/// can reach and eats it, a special symbol doing what its rule page says the moment it is stepped on. Pure: the board goes in,
/// the script and what it paid come out.
/// </summary>
/// <remarks>
/// A dinosaur reaches a cell when a chain of cells beside one another runs from it to that cell, each of them its own food or a
/// symbol that belongs to nobody — a Wild, a Scatter, a multiplier, one of the four specials — which it eats on the way and
/// walks THROUGH, so one of those can join two patches of a colour (T461/GameDataStore9809.ts:133-203 getTargetIndices, the
/// client's own reading of the rule). The walk is a depth-first one with the steps back written out, exactly as the recorded
/// frames show it (_frompack/9809_Tutorial_VND.json step 3: "21;22;17;12;11;10;15;10;11;12;17;18;19;14;19;24").
/// </remarks>
public static class KhungLongRound
{
    /// <summary>Runs the step and leaves the board it ends on.</summary>
    public static KhungLongTurn Run(KhungLongBoard board, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(random);
        var state = new Table(board.Size, board.Cells.ToArray(), board.Levels.ToArray());
        var moves = new List<KhungLongMove>();
        var tally = new SortedDictionary<short, int>();
        var cells = new SortedDictionary<short, int>();
        var eaten = new SortedSet<int>();
        var eatenWilds = new HashSet<int>();
        long multiplierCoins = 0;
        var points = 0;
        var scatters = 0;

        foreach (var colour in Order(random))
        {
            var mine = new HashSet<int>();
            var walked = false;
            while (true)
            {
                var den = state.Den(colour);
                if (den < 0)
                {
                    break;
                }

                var region = Region(state, den, colour, mine);
                if (region.Count == 0)
                {
                    break;
                }

                var path = Walk(state, den, region, random);
                short fired = 0;
                for (var at = 1; at < path.Length; at++)
                {
                    var cell = path[at];
                    var symbol = state.Cells[cell];
                    state.Step(colour, path[at - 1], cell);
                    if (!mine.Add(cell))
                    {
                        continue;
                    }

                    eaten.Add(cell);
                    if (symbol == Scatter)
                    {
                        scatters++;
                        Count(tally, Scatter);
                        continue;
                    }

                    points++;
                    if (symbol == Wild)
                    {
                        eatenWilds.Add(cell);
                        symbol = FoodOf(colour, state.Levels[colour]);
                    }

                    Count(tally, symbol);
                    if (IsFood(symbol))
                    {
                        Count(cells, symbol);
                    }
                    else if (IsMultiplier(symbol))
                    {
                        multiplierCoins = checked(multiplierCoins + ((long)MultiplierOf(symbol) * CoinsASpin));
                    }
                    else if (Specials.Contains(symbol))
                    {
                        fired = symbol;
                    }
                }

                walked = true;
                moves.Add(new KhungLongMove(KhungLongMoveKind.Walk, DinosaurOf(colour), path, Tallied(tally), []));
                if (fired == 0)
                {
                    break;
                }

                Fire(state, fired, colour, mine, random);
                moves.Add(new KhungLongMove(KhungLongMoveKind.Transform, fired, [], [], state.Cells.ToArray()));
            }

            if (walked)
            {
                moves.Add(new KhungLongMove(KhungLongMoveKind.Settled, DinosaurOf(colour), [], [], state.Cells.ToArray()));
            }
        }

        state.Clear(eatenWilds);
        return new KhungLongTurn(
            new KhungLongBoard(state.Size, state.Cells, state.Levels),
            moves,
            [.. cells.Select(pay => new KhungLongPay(pay.Key, pay.Value, PayOf(pay.Key)))],
            multiplierCoins,
            points,
            scatters,
            [.. eaten]);
    }

    /// <summary>The order the dinosaurs take their turn in, drawn: nothing in the rules puts one of them first.</summary>
    private static int[] Order(IRandomSource random)
    {
        var order = Enumerable.Range(0, Colours).ToArray();
        for (var at = order.Length - 1; at > 0; at--)
        {
            var with = random.NextBelow(at + 1);
            (order[at], order[with]) = (order[with], order[at]);
        }

        return order;
    }

    /// <summary>Every cell this dinosaur can reach from where it stands and has not eaten yet.</summary>
    private static HashSet<int> Region(Table state, int den, int colour, HashSet<int> mine)
    {
        var region = new HashSet<int>();
        var waiting = new Queue<int>();
        waiting.Enqueue(den);
        while (waiting.Count > 0)
        {
            foreach (var next in state.Around(waiting.Dequeue()))
            {
                if (!region.Contains(next) && !mine.Contains(next) && Eatable(state.Cells[next], colour))
                {
                    region.Add(next);
                    waiting.Enqueue(next);
                }
            }
        }

        return region;
    }

    /// <summary>
    /// The path through the region: depth first from where the dinosaur stands, the steps back written out, stopping the moment
    /// it steps on a special symbol — that fires at once, and what is left to eat is worked out again afterwards.
    /// </summary>
    private static int[] Walk(Table state, int den, HashSet<int> region, IRandomSource random)
    {
        var path = new List<int> { den };
        var seen = new HashSet<int> { den };
        var last = 0;
        var stopped = false;

        void Visit(int from)
        {
            foreach (var next in Shuffled(state.Around(from).Where(region.Contains).ToArray(), random))
            {
                if (stopped)
                {
                    return;
                }

                if (!seen.Add(next))
                {
                    continue;
                }

                path.Add(next);
                last = path.Count;
                if (Specials.Contains(state.Cells[next]))
                {
                    stopped = true;
                    return;
                }

                Visit(next);
                if (stopped)
                {
                    return;
                }

                path.Add(from);
            }
        }

        Visit(den);
        // Whatever is left on the end is the way back from the last cell eaten; the dinosaur stays where it finished eating.
        return path.Take(last).ToArray();
    }

    /// <summary>What a special symbol does the moment it is eaten (Sprites/9809_Content_SpecialSymbols2.png and …3.png).</summary>
    private static void Fire(Table state, short special, int colour, HashSet<int> mine, IRandomSource random)
    {
        switch (special)
        {
            case Rain:
                state.Raise(colour);
                break;
            case Storm:
                for (var other = 0; other < Colours; other++)
                {
                    state.Raise(other);
                }

                break;
            case Volcano:
                state.Erupt(state.Den(colour, standing: true));
                break;
            case Hurricane:
                Blow(state, colour, mine, random);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(special), special, "Not a special symbol of Khủng Long.");
        }
    }

    /// <summary>
    /// The hurricane: it turns the food around the eater into the eater's own, so the mouthful it was about to finish grows
    /// (Sprites/9809_Content_SpecialSymbols2.png). It takes cells beside what the dinosaur already reaches, one at a time, so
    /// everything it turns is food the dinosaur can then walk to.
    /// </summary>
    private static void Blow(Table state, int colour, HashSet<int> mine, IRandomSource random)
    {
        var turning = KhungLongOdds.Pick(KhungLongOdds.HurricaneWeights, random) + 1;
        for (var turned = 0; turned < turning; turned++)
        {
            var region = Region(state, state.Den(colour, standing: true), colour, mine);
            var beside = new List<int>();
            foreach (var from in region.Append(state.Den(colour, standing: true)))
            {
                foreach (var next in state.Around(from))
                {
                    if (IsFood(state.Cells[next]) && ColourOf(state.Cells[next]) != colour && !mine.Contains(next) && !beside.Contains(next))
                    {
                        beside.Add(next);
                    }
                }
            }

            if (beside.Count == 0)
            {
                return;
            }

            state.Cells[beside[random.NextBelow(beside.Count)]] = FoodOf(colour, state.Levels[colour]);
        }
    }

    private static void Count(SortedDictionary<short, int> counts, short symbol) =>
        counts[symbol] = counts.TryGetValue(symbol, out var count) ? count + 1 : 1;

    private static KhungLongTally[] Tallied(SortedDictionary<short, int> counts) =>
        [.. counts.Select(count => new KhungLongTally(count.Key, count.Value))];

    private static T[] Shuffled<T>(T[] items, IRandomSource random)
    {
        for (var at = items.Length - 1; at > 0; at--)
        {
            var with = random.NextBelow(at + 1);
            (items[at], items[with]) = (items[with], items[at]);
        }

        return items;
    }

    /// <summary>
    /// The board while a step runs. A dinosaur's cell shows the dinosaur, unless what is under it has to stay visible — an
    /// erupting volcano or a Wild another dinosaur may still eat — and then it shows that and the dinosaur is where this class
    /// remembers it.
    /// </summary>
    private sealed class Table(int size, short[] cells, int[] levels)
    {
        private readonly int[] _standing = [-1, -1, -1, -1];

        public int Size => size;

        public short[] Cells => cells;

        public int[] Levels => levels;

        /// <summary>The cells beside this one: up, down, left, right, as <see cref="KhungLongBoard.Around"/> reads them.</summary>
        public IEnumerable<int> Around(int at)
        {
            var reel = at / size;
            var row = at % size;
            if (row > 0)
            {
                yield return at - 1;
            }

            if (row < size - 1)
            {
                yield return at + 1;
            }

            if (reel > 0)
            {
                yield return at - size;
            }

            if (reel < size - 1)
            {
                yield return at + size;
            }
        }

        /// <summary>Where a dinosaur is; −1 for one that is not on the board at all.</summary>
        /// <param name="standing">Take the cell this class remembers even when the cell does not show the dinosaur.</param>
        public int Den(int colour, bool standing = false)
        {
            if (standing && _standing[colour] >= 0)
            {
                return _standing[colour];
            }

            var at = Array.IndexOf(cells, DinosaurOf(colour));
            return at >= 0 ? at : _standing[colour];
        }

        /// <summary>One step of a walk: the cell left behind empties unless it is one that stays, and the cell entered takes the dinosaur.</summary>
        public void Step(int colour, int from, int to)
        {
            if (cells[from] == DinosaurOf(colour))
            {
                cells[from] = Empty;
            }

            _standing[colour] = to;
            if (cells[to] != Wild && cells[to] != Erupting)
            {
                cells[to] = DinosaurOf(colour);
            }
        }

        /// <summary>Raises a colour's food one level, to the top at most.</summary>
        public void Raise(int colour)
        {
            if (levels[colour] >= KhungLongSymbols.Levels)
            {
                return;
            }

            levels[colour]++;
            for (var at = 0; at < cells.Length; at++)
            {
                if (IsFood(cells[at]) && ColourOf(cells[at]) == colour)
                {
                    cells[at] = FoodOf(colour, levels[colour]);
                }
            }
        }

        /// <summary>The volcano the dinosaur is standing on starts erupting: the cell keeps the mark until the next full board blows it.</summary>
        public void Erupt(int at) => cells[at] = Erupting;

        /// <summary>
        /// The end of the step: a Wild that was eaten goes, unless a dinosaur finished its turn standing on it, in which case
        /// the dinosaur takes the cell — the board always shows all four.
        /// </summary>
        public void Clear(IEnumerable<int> wilds)
        {
            foreach (var at in wilds)
            {
                var standing = Array.IndexOf(_standing, at);
                cells[at] = standing >= 0 && Array.IndexOf(cells, DinosaurOf(standing)) < 0 ? DinosaurOf(standing) : Empty;
            }
        }
    }
}
