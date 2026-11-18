using System.Globalization;
using static Games.Slots.Momotaro.MomotaroSymbol;

namespace Games.Slots.Momotaro;

/// <summary>Which way an animal reaches (<c>aMD</c>, <c>aPD</c>): to the left, to the right, or all round it (the monkey's Wild).</summary>
public enum MomotaroSide : byte
{
    Left = 0,
    Right = 1,
    Full = 2,
}

/// <summary>The Oni King on the grid (free game only): the top-left cell of its 2×2 block.</summary>
/// <param name="Reel">Its left reel, 0 to 4.</param>
/// <param name="Row">Its top row, 0 to 2.</param>
public sealed record MomotaroKing(int Reel, int Row)
{
    /// <summary>Where the free game starts it (ST:119-124, OKC:114-118; MOT frame 1: cells 9, 10, 13, 14).</summary>
    public static MomotaroKing Starting { get; } = new(2, 1);

    /// <summary>Every place a block of 2×2 fits the grid.</summary>
    public static IReadOnlyList<MomotaroKing> Places { get; } =
        [.. from reel in Enumerable.Range(0, MomotaroSymbols.Columns - 1) from row in Enumerable.Range(0, MomotaroSymbols.Rows - 1) select new MomotaroKing(reel, row)];

    /// <summary>Its four cells, ascending.</summary>
    public IReadOnlyList<int> Cells =>
        [MomotaroSymbols.CellOf(Reel, Row), MomotaroSymbols.CellOf(Reel, Row + 1), MomotaroSymbols.CellOf(Reel + 1, Row), MomotaroSymbols.CellOf(Reel + 1, Row + 1)];
}

/// <summary>The draws the animals' skills leave to chance (§4.10.2: no source; MO2 draws them evenly). The rules ask, the game draws, a test reads a recording.</summary>
public interface IMomotaroChoices
{
    /// <summary>The side a plain monkey reaches to.</summary>
    MomotaroSide MonkeySide(int cell);

    /// <summary>The kind a monkey turns the plain cells of its reach to: the peach or the armor.</summary>
    MomotaroSymbol MonkeyKind(int cell);

    /// <summary>Whether a plain monkey turns one plain cell of its reach (its Wild turns them all).</summary>
    bool MonkeyTurns(int cell, int target);

    /// <summary>The side a pheasant reaches to.</summary>
    MomotaroSide PheasantSide(int cell);

    /// <summary>The second row of a pheasant's Wild: one of the rows beside its own.</summary>
    int PheasantSecondRow(int cell, IReadOnlyList<int> rows);
}

/// <summary>What a monkey did: where it reached and the cells it turned (or the Oni it slew instead).</summary>
public sealed record MonkeyDeed(int Cell, MomotaroSide Side, IReadOnlyList<int> Done, IReadOnlyList<int> Reach)
{
    /// <summary>As <c>aMD</c> tells it: "R:6;8-4;6;8;9;10".</summary>
    public override string ToString() => string.Concat(SideCode(Side), ":", string.Join(';', Done), "-", string.Join(';', Reach));

    public static string SideCode(MomotaroSide side) => side switch { MomotaroSide.Left => "L", MomotaroSide.Right => "R", _ => "F" };
}

/// <summary>A cell a pheasant reached: its multiplier, or 1 for an Oni it slew there.</summary>
public readonly record struct PheasantMark(int Cell, int Times);

/// <summary>A blow on the Oni King: who struck (its code on the grid) and how hard.</summary>
public sealed record KingStrike(string Code, int Damage);

/// <summary>What a pheasant did: the rows it reached and each cell of them it raised (or 1, an Oni it slew).</summary>
public sealed record PheasantDeed(int Cell, MomotaroSide Side, IReadOnlyList<int> Rows, IReadOnlyList<PheasantMark> Marks)
{
    /// <summary>As <c>aPD</c> tells it: "L:1-17:2;1:2;13:2".</summary>
    public override string ToString() => string.Concat(
        MonkeyDeed.SideCode(Side), ":", string.Join(';', Rows), "-", string.Join(';', Marks.Select(mark => string.Create(CultureInfo.InvariantCulture, $"{mark.Cell}:{mark.Times}"))));
}

/// <summary>What the skills made of a drawn grid (§4.7.1).</summary>
/// <param name="Drawn">The grid as the reels stopped (<c>mx0</c>).</param>
/// <param name="Grid">The grid the lines read (<c>mx</c>): the animals Wild beside Momotaro, the slain Oni, the cells the monkeys turned.</param>
/// <param name="Slashed">The Oni Momotaro slew (<c>aWMD</c> "K4:…").</param>
/// <param name="Monkeys">What each monkey did (<c>aMD</c>).</param>
/// <param name="Pheasants">What each pheasant did (<c>aPD</c>).</param>
/// <param name="Multipliers">The cells the pheasants raised, summed (<c>mul</c>).</param>
/// <param name="Attacks">Who struck the Oni King, by code, and how hard (<c>aOK</c>), in the order they struck.</param>
/// <param name="Slain">The Oni slain, all of them (<c>iOP</c>).</param>
public sealed record MomotaroDeeds(
    IReadOnlyList<MomotaroSymbol> Drawn,
    IReadOnlyList<MomotaroSymbol> Grid,
    IReadOnlyList<int> Slashed,
    IReadOnlyList<MonkeyDeed> Monkeys,
    IReadOnlyList<PheasantDeed> Pheasants,
    IReadOnlyDictionary<int, int> Multipliers,
    IReadOnlyList<KingStrike> Attacks,
    int Slain)
{
    /// <summary>The blows on the Oni King in all (<c>dOKH</c>).</summary>
    public int Damage => Attacks.Sum(attack => attack.Damage);

    /// <summary>A dog shows: the grid is held for a respin (§4.6).</summary>
    public bool HasDog => Grid.Any(MomotaroSymbols.IsDog);
}

/// <summary>
/// The skills of Momotaro and his animals on a grid as drawn (§4.7.1; MOIMG 1; the client's order, SGW9:22-63): with Momotaro on the grid each
/// animal becomes its Wild; each Momotaro slays the Oni of its cross; each monkey slays the Oni of its reach, or — none there — turns its plain
/// cells into one kind (its Wild all of them, a plain monkey each by a draw: MOT frame 7 slays and turns nothing, frames 0, 1 turn); each pheasant
/// raises the cells of its row (its Wild: two rows) ×2 / ×5 and slays the Oni there. Whoever reaches the Oni King strikes it: Momotaro and a
/// monkey once, a pheasant once a row. Pure: the draws come through <see cref="IMomotaroChoices"/>.
/// </summary>
public static class MomotaroSkills
{
    /// <summary>A plain pheasant's multiplier and its Wild's (MOIMG 1; MOT).</summary>
    public const int PheasantTimes = 2;

    public const int PheasantWildTimes = 5;

    public static MomotaroDeeds Apply(IReadOnlyList<MomotaroSymbol> drawn, IMomotaroChoices choices)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(choices);
        var grid = drawn.ToArray();
        if (grid.Contains(Hero))
        {
            for (var cell = 0; cell < grid.Length; cell++)
            {
                grid[cell] = grid[cell] switch { Dog => DogWild, Monkey => MonkeyWild, Pheasant => PheasantWild, var same => same };
            }
        }

        var slain = 0;
        var attacks = new List<KingStrike>();
        void Strike(MomotaroSymbol by, int damage)
        {
            if (damage > 0)
            {
                attacks.Add(new KingStrike(MomotaroSymbols.Code(by), damage));
            }
        }

        // Momotaro: the four cells of his cross.
        var slashed = new List<int>();
        foreach (var cell in Of(grid, Hero))
        {
            var cross = Cross(cell);
            foreach (var target in cross.Where(target => grid[target] == Oni))
            {
                grid[target] = OniSlain;
                slashed.Add(target);
                slain++;
            }

            Strike(Hero, cross.Any(target => grid[target] == OniKing) ? 1 : 0);
        }

        // The monkeys: their reach, then the Oni in it or else its plain cells.
        var monkeys = new List<MonkeyDeed>();
        foreach (var cell in Of(grid, Monkey, MonkeyWild))
        {
            var wild = grid[cell] == MonkeyWild;
            var side = wild ? MomotaroSide.Full : choices.MonkeySide(cell);
            var reach = MonkeyReach(cell, side);
            List<int> done = [.. reach.Where(target => grid[target] == Oni)];
            if (done.Count > 0)
            {
                foreach (var target in done)
                {
                    grid[target] = OniSlain;
                }

                slain += done.Count;
            }
            else
            {
                var kind = choices.MonkeyKind(cell);
                done = [.. reach.Where(target => MomotaroSymbols.IsPlain(grid[target]) && (wild || choices.MonkeyTurns(cell, target)))];
                foreach (var target in done)
                {
                    grid[target] = kind;
                }
            }

            monkeys.Add(new MonkeyDeed(cell, side, done, reach));
            Strike(grid[cell], reach.Any(target => grid[target] == OniKing) ? 1 : 0);
        }

        // The pheasants: their rows, from the next reel to the edge (the Wild's second row from its own reel).
        var pheasants = new List<PheasantDeed>();
        // By ascending cell, the order jsonb keeps an object's keys in: the step read back from the database shows as it showed (a resend, a glt).
        var multipliers = new SortedDictionary<int, int>();
        foreach (var cell in Of(grid, Pheasant, PheasantWild))
        {
            var wild = grid[cell] == PheasantWild;
            var side = choices.PheasantSide(cell);
            var row = MomotaroSymbols.RowOf(cell);
            List<int> rows = [row];
            if (wild)
            {
                rows.Add(choices.PheasantSecondRow(cell, [.. new[] { row - 1, row + 1 }.Where(other => other is >= 0 and < MomotaroSymbols.Rows)]));
            }

            var times = wild ? PheasantWildTimes : PheasantTimes;
            var marks = new List<PheasantMark>();
            var rowsOnTheKing = 0;
            for (var at = 0; at < rows.Count; at++)
            {
                var reach = PheasantRow(cell, side, rows[at], fromOwnReel: at > 0);
                rowsOnTheKing += reach.Any(target => grid[target] == OniKing) ? 1 : 0;
                foreach (var target in reach.Where(target => grid[target] != OniKing))
                {
                    if (grid[target] == Oni)
                    {
                        grid[target] = OniSlain;
                        slain++;
                        marks.Add(new PheasantMark(target, 1));
                        continue;
                    }

                    marks.Add(new PheasantMark(target, times));
                    multipliers[target] = multipliers.GetValueOrDefault(target) + times;
                }
            }

            pheasants.Add(new PheasantDeed(cell, side, rows, marks));
            Strike(grid[cell], rowsOnTheKing);
        }

        return new MomotaroDeeds(drawn, grid, slashed, monkeys, pheasants, multipliers, attacks, slain);
    }

    /// <summary>The cells of Momotaro's cross: above, below, left, right, those the grid has.</summary>
    public static IReadOnlyList<int> Cross(int cell)
    {
        var (reel, row) = (MomotaroSymbols.ReelOf(cell), MomotaroSymbols.RowOf(cell));
        return [.. new[] { (reel, row - 1), (reel, row + 1), (reel - 1, row), (reel + 1, row) }
            .Where(at => at.Item1 is >= 0 and < MomotaroSymbols.Columns && at.Item2 is >= 0 and < MomotaroSymbols.Rows)
            .Select(at => MomotaroSymbols.CellOf(at.Item1, at.Item2))];
    }

    /// <summary>
    /// A monkey's reach (§4.7.1; MOT frames 0, 1, 7): the rows beside and at its own, on its reel and on the reel to its side — all round it for
    /// its Wild — itself left out.
    /// </summary>
    public static IReadOnlyList<int> MonkeyReach(int cell, MomotaroSide side)
    {
        var (reel, row) = (MomotaroSymbols.ReelOf(cell), MomotaroSymbols.RowOf(cell));
        int[] reels = side switch { MomotaroSide.Left => [reel, reel - 1], MomotaroSide.Right => [reel, reel + 1], _ => [reel - 1, reel, reel + 1] };
        return [.. from r in reels.Order()
                   where r is >= 0 and < MomotaroSymbols.Columns
                   from w in Enumerable.Range(row - 1, 3)
                   where w is >= 0 and < MomotaroSymbols.Rows
                   let target = MomotaroSymbols.CellOf(r, w)
                   where target != cell
                   select target];
    }

    /// <summary>One row of a pheasant's reach toward its side, from the reel after its own (or its own, for its Wild's second row) to the edge.</summary>
    public static IReadOnlyList<int> PheasantRow(int cell, MomotaroSide side, int row, bool fromOwnReel)
    {
        var reel = MomotaroSymbols.ReelOf(cell);
        var step = side == MomotaroSide.Left ? -1 : 1;
        var from = fromOwnReel ? reel : reel + step;
        var cells = new List<int>();
        for (var r = from; r is >= 0 and < MomotaroSymbols.Columns; r += step)
        {
            cells.Add(MomotaroSymbols.CellOf(r, row));
        }

        return cells;
    }

    private static int[] Of(MomotaroSymbol[] grid, params MomotaroSymbol[] symbols) =>
        Enumerable.Range(0, grid.Length).Where(cell => symbols.Contains(grid[cell])).ToArray();
}
