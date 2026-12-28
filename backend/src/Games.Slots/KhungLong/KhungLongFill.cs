using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Games.Slots.KhungLong;

/// <summary>
/// Where Khủng Long's boards come from. The server does not scatter symbols and then look at what happened: it decides what
/// each dinosaur will find, and builds a board that holds exactly that. Everything else it fills with food no dinosaur beside
/// it hunts, so an unplanned mouthful cannot appear by accident.
/// </summary>
/// <remarks>
/// 🔴 Why not scatter and look: four dinosaurs on twenty-five cells, each with about four neighbours and four colours of food
/// to meet, almost always touch something. A freely drawn board feeds somebody nearly every time, the cascade never stops, and
/// the return is whatever the board shape happens to give — unmeasurable and untunable. Deciding the meal first makes the
/// return a number in <see cref="KhungLongOdds"/>, which a test can measure. The recorded trial session shows the same hand:
/// its second board (_frompack/9809_Tutorial_VND.json, step 2) leaves all four dinosaurs with nothing at all to eat, which a
/// free draw would manage about once in five hundred boards.
/// </remarks>
public static class KhungLongFill
{
    /// <summary>
    /// The board a paid spin opens on: five of five, every food at level one, the four dinosaurs placed and the rest filled.
    /// </summary>
    /// <param name="random">Where every draw comes from.</param>
    /// <param name="fed">Whether this first step is one of the spin's fed ones; a spin whose cascade was drawn at no steps at all opens calm.</param>
    /// <param name="scatters">Scatters to lay in meals whatever the draw says: three of them open the free round.</param>
    public static KhungLongBoard Opening(IRandomSource random, bool fed, int scatters = 0)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!fed)
        {
            return Calm(FirstSize, KhungLongBoard.FirstLevels, free: false, random);
        }

        return Filled(Blank(FirstSize, KhungLongBoard.FirstLevels), free: false, fed: true, random, scatters);
    }

    /// <summary>
    /// The board a free spin of a STARVED session opens on (<see cref="KhungLong.KhungLongSession.Starved"/>): the session's
    /// own size and food levels, and nobody able to eat. The ordinary <see cref="FreeOpening"/> is not this: a board it was
    /// asked to leave unfed still feeds somebody about once in a thousand through <see cref="Pad"/>'s last resort, which on an
    /// ordinary spin is a harmless crumb and under an auto-lose set to a hundred per cent is the brake slipping.
    /// </summary>
    public static KhungLongBoard FreeCalm(KhungLongBoard board, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(random);
        return Calm(board.Size, board.Levels, free: true, random);
    }

    /// <summary>
    /// A board no dinosaur on it can eat from. 🔴 A calm board has to be calm: an operator's "pays nothing", the auto-lose and
    /// a starved round are this and nothing else. The filling can fail it on one board in about a thousand — a hole whose four
    /// neighbours are four different dinosaurs has no colour left that none of them hunts, and takes the cheapest
    /// (<see cref="Pad"/>). Drawing again is almost always enough; when it is not, placing the four in the CORNERS makes that
    /// hole impossible — no cell of a board of five or more is beside two corners, so every hole has three colours to choose
    /// from. A board the draw could not make calm is therefore made calm by hand, and nothing is thrown on a money path.
    /// </summary>
    private static KhungLongBoard Calm(int size, IReadOnlyList<int> levels, bool free, IRandomSource random)
    {
        for (var tries = 0; tries < Tries; tries++)
        {
            var board = Filled(Blank(size, levels), free, fed: false, random);
            if (!Feeds(board))
            {
                return board;
            }
        }

        var corners = Blank(size, levels).Cells.ToArray();
        corners[0] = DinosaurOf(0);
        corners[size - 1] = DinosaurOf(1);
        corners[(size - 1) * size] = DinosaurOf(2);
        corners[(size * size) - 1] = DinosaurOf(3);
        return Filled(new KhungLongBoard(size, corners, levels), free, fed: false, random);
    }

    /// <summary>How many boards are drawn before the calm one is built by hand.</summary>
    private const int Tries = 20;

    /// <summary>A board of nothing but holes.</summary>
    private static KhungLongBoard Blank(int size, IReadOnlyList<int> levels)
    {
        var cells = new short[size * size];
        Array.Fill(cells, Empty);
        return new KhungLongBoard(size, cells, levels);
    }

    /// <summary>Whether any dinosaur on this board has something beside it to eat.</summary>
    public static bool Feeds(KhungLongBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var dens = board.Dens();
        for (var colour = 0; colour < Colours; colour++)
        {
            if (dens[colour] >= 0 && board.Around(dens[colour]).Any(next => Eatable(board.Cells[next], colour)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The board a free spin opens on: the size, the food levels and the bars are the session's, but every cell is drawn afresh
    /// (Sprites/9809_Content_FreeSpins1.png: a free round does not reset them, and the recorded frames redraw the whole board at
    /// each free spin).
    /// </summary>
    public static KhungLongBoard FreeOpening(KhungLongBoard board, IRandomSource random, bool fed, int scatters = 0)
    {
        ArgumentNullException.ThrowIfNull(board);
        return Filled(Blank(board.Size, board.Levels), free: true, fed: fed, random, scatters);
    }

    /// <summary>
    /// The holes of a board filled. Each dinosaur is given a meal or nothing at all; the meal is grown over the holes beside it,
    /// and every other hole is filled with food that joins nobody's meal.
    /// </summary>
    /// <param name="board">The board after the fall: what survived, and the holes above it.</param>
    /// <param name="free">Whether a free spin's board, which is given meals more often.</param>
    /// <param name="fed">
    /// Whether this step is one the spin's drawn cascade still feeds: a fed board gives at least one dinosaur a meal, and a
    /// board that is not fed gives none, which is what brings a cascade to its end.
    /// </param>
    /// <param name="random">Where every draw comes from.</param>
    /// <param name="scatters">Scatters to lay in meals whatever the draw says: three of them open the free round.</param>
    public static KhungLongBoard Filled(KhungLongBoard board, bool free, bool fed, IRandomSource random, int scatters = 0)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(random);
        var cells = board.Cells.ToArray();
        var holes = new HashSet<int>(board.Holes());
        if (holes.Count == 0)
        {
            return board;
        }

        var dens = Denned(cells, holes, board, random);

        // What each dinosaur will reach once the board is full. It starts as what it can already reach through what survived
        // the fall — that much is forced, hole or no hole — and grows by the meal this filling gives it.
        var live = new HashSet<int>[Colours];
        for (var colour = 0; colour < Colours; colour++)
        {
            live[colour] = Reached(cells, board, dens[colour], colour, holes);
        }

        var claimed = new int[board.Count];
        Array.Fill(claimed, -1);
        var order = Shuffled(Enumerable.Range(0, Colours).ToArray(), random);
        foreach (var colour in order)
        {
            if (!fed || dens[colour] < 0 || !KhungLongOdds.Comes(free ? KhungLongOdds.FreeEatsBp : KhungLongOdds.EatsBp, random))
            {
                continue;
            }

            Grow(board, live[colour], dens[colour], holes, claimed, colour, KhungLongOdds.Pick(KhungLongOdds.MealWeights, random) + 1, random);
        }

        // A fed step feeds somebody: the cascade's length is a drawn number of steps that eat, so a step the draw left empty
        // is given a mouthful anyway. The first dinosaur of the drawn order that has a hole beside it takes it.
        if (fed && !claimed.Any(colour => colour >= 0))
        {
            foreach (var colour in order)
            {
                if (dens[colour] < 0)
                {
                    continue;
                }

                Grow(board, live[colour], dens[colour], holes, claimed, colour, KhungLongOdds.Pick(KhungLongOdds.MealWeights, random) + 1, random);
                if (claimed.Any(taken => taken >= 0))
                {
                    break;
                }
            }
        }

        var seeded = new short[board.Count];
        Order(board, live, dens, holes, claimed, seeded, scatters, random);
        for (var at = 0; at < cells.Length; at++)
        {
            if (claimed[at] >= 0)
            {
                cells[at] = seeded[at] != 0 ? seeded[at] : FoodOf(claimed[at], board.Levels[claimed[at]]);
            }
        }

        for (var colour = 0; colour < Colours; colour++)
        {
            Season(cells, claimed, seeded, colour, random);
        }

        Pad(cells, board, holes, claimed, live, dens, random);
        return board.With(cells);
    }

    /// <summary>
    /// The four dinosaurs' cells, one a colour. One whose cell an eruption cleared is put back on a hole; the board always shows
    /// all four (Sprites/9809_Content_FoodCollection.png: "4 chú khủng long luôn xuất hiện").
    /// </summary>
    private static int[] Denned(short[] cells, HashSet<int> holes, KhungLongBoard board, IRandomSource random)
    {
        var dens = board.Dens();
        for (var colour = 0; colour < Colours; colour++)
        {
            if (dens[colour] >= 0 || holes.Count == 0)
            {
                continue;
            }

            var at = holes.Order().ElementAt(random.NextBelow(holes.Count));
            holes.Remove(at);
            cells[at] = DinosaurOf(colour);
            dens[colour] = at;
        }

        return dens;
    }

    /// <summary>What a dinosaur can already reach through the cells that survived the fall: the holes block it, for now.</summary>
    private static HashSet<int> Reached(short[] cells, KhungLongBoard board, int den, int colour, HashSet<int> holes)
    {
        var reached = new HashSet<int>();
        if (den < 0)
        {
            return reached;
        }

        var waiting = new Queue<int>();
        waiting.Enqueue(den);
        while (waiting.Count > 0)
        {
            foreach (var next in board.Around(waiting.Dequeue()))
            {
                if (!holes.Contains(next) && !reached.Contains(next) && Eatable(cells[next], colour))
                {
                    reached.Add(next);
                    waiting.Enqueue(next);
                }
            }
        }

        return reached;
    }

    /// <summary>Grows a meal over the holes beside what the dinosaur already reaches, one hole at a time, up to the meal's size.</summary>
    private static void Grow(
        KhungLongBoard board, HashSet<int> live, int den, HashSet<int> holes, int[] claimed, int colour, int cells, IRandomSource random)
    {
        for (var grown = 0; grown < cells; grown++)
        {
            var beside = new List<int>();
            foreach (var from in live.Append(den))
            {
                foreach (var next in board.Around(from))
                {
                    if (holes.Contains(next) && claimed[next] < 0 && !beside.Contains(next))
                    {
                        beside.Add(next);
                    }
                }
            }

            if (beside.Count == 0)
            {
                return;
            }

            var taken = beside[random.NextBelow(beside.Count)];
            claimed[taken] = colour;
            live.Add(taken);
        }
    }

    /// <summary>
    /// What a meal carries besides food. Each is put on one of the meal's own cells, so the dinosaur walks into it: a Wild it
    /// counts as one more of its own food, a Scatter brings the free round nearer, a multiplier pays at once, and the four
    /// special symbols do what their rule page says when they are eaten.
    /// </summary>
    private static void Season(short[] cells, int[] claimed, short[] seeded, int colour, IRandomSource random)
    {
        var meal = new List<int>();
        for (var at = 0; at < claimed.Length; at++)
        {
            if (claimed[at] == colour && seeded[at] == 0)
            {
                meal.Add(at);
            }
        }

        if (meal.Count == 0)
        {
            return;
        }

        var free = Shuffled(meal.ToArray(), random);
        var next = 0;
        void Put(int chanceBp, Func<short> symbol)
        {
            if (next < free.Length && KhungLongOdds.Comes(chanceBp, random))
            {
                cells[free[next++]] = symbol();
            }
        }

        Put(KhungLongOdds.WildBp, () => Wild);
        Put(KhungLongOdds.ScatterBp, () => Scatter);
        Put(KhungLongOdds.MultiplierBp, () => (short)(FirstMultiplier + KhungLongOdds.Pick(KhungLongOdds.MultiplierWeights, random)));
        Put(KhungLongOdds.RainBp, () => Rain);
        Put(KhungLongOdds.StormBp, () => Storm);
        Put(KhungLongOdds.VolcanoBp, () => Volcano);
        Put(KhungLongOdds.HurricaneBp, () => Hurricane);
    }

    /// <summary>
    /// Lays an operator's Scatters in meals: on a meal cell where there is one, and where there is none it gives some
    /// dinosaur a mouthful of one cell to carry it. Scatters it cannot place at all are dropped — the order then goes
    /// unfinished and waits for a spin it fits, which is the family's own answer to a lever it could not pull.
    /// </summary>
    private static void Order(
        KhungLongBoard board, HashSet<int>[] live, int[] dens, HashSet<int> holes, int[] claimed, short[] seeded, int scatters, IRandomSource random)
    {
        for (var laid = 0; laid < scatters; laid++)
        {
            var free = new List<int>();
            for (var at = 0; at < claimed.Length; at++)
            {
                if (claimed[at] >= 0 && seeded[at] == 0)
                {
                    free.Add(at);
                }
            }

            if (free.Count == 0)
            {
                foreach (var colour in Shuffled(Enumerable.Range(0, Colours).ToArray(), random))
                {
                    if (dens[colour] < 0)
                    {
                        continue;
                    }

                    Grow(board, live[colour], dens[colour], holes, claimed, colour, 1, random);
                    for (var at = 0; at < claimed.Length; at++)
                    {
                        if (claimed[at] == colour && seeded[at] == 0)
                        {
                            free.Add(at);
                        }
                    }

                    if (free.Count > 0)
                    {
                        break;
                    }
                }
            }

            if (free.Count == 0)
            {
                return;
            }

            seeded[free[random.NextBelow(free.Count)]] = Scatter;
        }
    }

    /// <summary>
    /// 🔴 Fills every hole no meal took with food that joins no meal: a colour none of whose neighbours is already a cell that
    /// dinosaur reaches. A cell placed that way can never be reached later either — the only way to join it to a den would be to
    /// fill a neighbouring hole with the same colour beside the live set, and that is exactly what this refuses. Nothing but food
    /// goes here: every other symbol is eatable by all four, so one would hand a dinosaur a meal nobody planned.
    /// </summary>
    private static void Pad(
        short[] cells, KhungLongBoard board, HashSet<int> holes, int[] claimed, HashSet<int>[] live, int[] dens, IRandomSource random)
    {
        foreach (var at in holes.Order())
        {
            if (claimed[at] >= 0)
            {
                continue;
            }

            var free = new List<int>();
            for (var colour = 0; colour < Colours; colour++)
            {
                if (!board.Around(at).Any(next => live[colour].Contains(next) || next == dens[colour]))
                {
                    free.Add(colour);
                }
            }

            // Every colour beside this hole is already somebody's: whatever goes here is eaten. The cheapest food costs the
            // least to be wrong about, and the round that follows pays for what it really finds, not for what was planned.
            var chosen = free.Count > 0 ? free[random.NextBelow(free.Count)] : Cheapest;
            cells[at] = FoodOf(chosen, board.Levels[chosen]);
            if (free.Count == 0)
            {
                live[chosen].Add(at);
            }
        }
    }

    /// <summary>The colour whose food pays least, for the hole no colour fits.</summary>
    private static readonly int Cheapest = Enumerable.Range(0, Colours).MinBy(colour => Pays[colour][0]);

    /// <summary>The list in a drawn order: Fisher and Yates, every order equally likely.</summary>
    private static T[] Shuffled<T>(T[] items, IRandomSource random)
    {
        var shuffled = items.ToArray();
        for (var at = shuffled.Length - 1; at > 0; at--)
        {
            var with = random.NextBelow(at + 1);
            (shuffled[at], shuffled[with]) = (shuffled[with], shuffled[at]);
        }

        return shuffled;
    }
}
