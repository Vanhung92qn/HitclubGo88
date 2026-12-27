using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.ThoNgo;

/// <summary>
/// A mooncake standing on the grid of one spin, as the NEXT spin collects it (Info_2.png, "Khi Bánh Trung Thu rời khỏi ma
/// trận, chúng sẽ trượt vào Hộp Quà").
/// </summary>
/// <param name="Cell">Where it stood.</param>
/// <param name="Code">Which mooncake it is.</param>
/// <param name="Carried">
/// Whether it is a Khoai Môn that had already stood a spin and is leaving now. A box takes the carried ones first: the recorded
/// box of reel 3 goes "K1" → "K1;K2;K1" when a carried Khoai Môn at cell 14 and a new Thập Cẩm at cell 12 slide in together.
/// </param>
public sealed record ThoNgoCake(int Cell, short Code, bool Carried);

/// <summary>A gift box under a reel, with the mooncakes it holds in the order they slid in; four fill it (Info_2.png).</summary>
public sealed record ThoNgoBox(int Reel, IReadOnlyList<short> Cakes);

/// <summary>
/// A WILD column standing over a whole reel (Info_2.png, Info_4.png).
/// </summary>
/// <param name="Reel">The reel it covers, every row of it.</param>
/// <param name="Multiplier">What every winning line through it is multiplied by: one for each Matcha of its box, over a base of one; ten for the Lucky Box's.</param>
/// <param name="Left">How many FURTHER spins it stands after the one just played: one for each Khoai Môn of its box, and <see cref="ThoNgoBoard.LuckyHold"/> for the Lucky Box's, which never counts down.</param>
/// <param name="Lucky">Whether this is the Lucky Box's column, which popped the jackpot and stands to the end of the free round.</param>
/// <param name="Recipe">The mooncakes its box held, in the order they slid in: the client's <c>wrInfo</c>.</param>
public sealed record ThoNgoColumn(int Reel, int Multiplier, int Left, bool Lucky, IReadOnlyList<short> Recipe);

/// <summary>What one gift box took in this spin, in the order the cakes left the grid: the client's <c>lcRPN</c> / <c>lcRPF</c>.</summary>
public sealed record ThoNgoCollected(int Reel, IReadOnlyList<short> Taken);

/// <summary>
/// The gift boxes, WILD columns and sticky mooncakes of one side of the game — the paid game's, which a player carries from one
/// session to the next, or the free round's, which starts empty and dies with the round. The client keeps the two apart all the
/// way down the wire (<c>cRPN</c> / <c>cRPF</c>, <c>sPN</c> / <c>sPF</c>, <c>nMx</c> / <c>fMx</c>), and so does this.
/// </summary>
/// <param name="Boxes">The reels that have a gift box, reel ascending; in a free round, always all five (Info_3.png).</param>
/// <param name="Columns">The WILD columns that will still stand on the NEXT spin, reel ascending.</param>
/// <param name="Sticky">The cells where a Khoai Môn will show again on the next spin, ascending.</param>
/// <param name="Pending">The mooncakes of the grid just shown, which the next spin slides into the boxes.</param>
public sealed record ThoNgoBoard(
    IReadOnlyList<ThoNgoBox> Boxes,
    IReadOnlyList<ThoNgoColumn> Columns,
    IReadOnlyList<int> Sticky,
    IReadOnlyList<ThoNgoCake> Pending)
{
    /// <summary>How many mooncakes fill a gift box (Info_2.png, Info_4.png: four slots drawn in both).</summary>
    public const int BoxSize = 4;

    /// <summary>
    /// What the Lucky Box's column is told to stand for: the client reads the number straight out of <c>sPF</c> and the
    /// recorded frames spell it "12-99". It never counts down — the column stands to the end of the free round (Info_4.png).
    /// </summary>
    public const int LuckyHold = 99;

    /// <summary>What the Lucky Box's column multiplies by (Info_4.png, "Hệ số x10").</summary>
    public const int LuckyMultiplier = 10;

    /// <summary>A side with nothing on it: no box, no column, no sticky, nothing to collect.</summary>
    public static ThoNgoBoard Empty { get; } = new([], [], [], []);

    /// <summary>A free round as it opens: an empty gift box under every reel (Info_3.png, "Mỗi cột luôn có thanh tiến trình Hộp Quà").</summary>
    public static ThoNgoBoard FreeRound { get; } =
        new([.. Enumerable.Range(0, Reels).Select(reel => new ThoNgoBox(reel, []))], [], [], []);

    /// <summary>The gift box under a reel; null for a reel with none.</summary>
    public ThoNgoBox? BoxOf(int reel) => Boxes.FirstOrDefault(box => box.Reel == reel);

    /// <summary>The WILD column that will stand over a reel on the next spin; null for a reel with none.</summary>
    public ThoNgoColumn? ColumnOf(int reel) => Columns.FirstOrDefault(column => column.Reel == reel);

    /// <summary>Whether anything at all is on this side: a board that is <see cref="Empty"/> is not told to the client.</summary>
    public bool IsEmpty => Boxes.Count == 0 && Columns.Count == 0 && Sticky.Count == 0 && Pending.Count == 0;
}

/// <summary>
/// What the start of a spin does to a side of the board, before a single reel turns: the mooncakes of the last grid slide into
/// the boxes, a box that reaches four turns its reel into a WILD column, an empty box that caught nothing disappears, and the
/// columns and sticky mooncakes of earlier spins count down.
/// </summary>
/// <param name="Boxes">The boxes as this spin shows them, reel ascending: the client's <c>cRPN</c> / <c>cRPF</c>.</param>
/// <param name="Standing">Every WILD column standing on THIS spin's grid, reel ascending, each with the further spins it has left after it.</param>
/// <param name="Formed">The columns that filled on this spin, reel ascending: these pay their hot bonus and, in a free round, add a free spin each.</param>
/// <param name="Collected">What each box took, reel ascending: the client's <c>lcRPN</c> / <c>lcRPF</c>.</param>
/// <param name="Sticky">The cells of this spin's grid a Khoai Môn of the spin before holds, ascending.</param>
public sealed record ThoNgoSlide(
    IReadOnlyList<ThoNgoBox> Boxes,
    IReadOnlyList<ThoNgoColumn> Standing,
    IReadOnlyList<ThoNgoColumn> Formed,
    IReadOnlyList<ThoNgoCollected> Collected,
    IReadOnlyList<int> Sticky)
{
    /// <summary>Each reel's standing WILD column multiplier, 0 for a reel with none: what <see cref="ThoNgoSymbols.MultiplierAt"/> reads.</summary>
    public IReadOnlyList<int> Multipliers
    {
        get
        {
            var multipliers = new int[Reels];
            foreach (var column in Standing)
            {
                multipliers[column.Reel] = column.Multiplier;
            }

            return multipliers;
        }
    }

    /// <summary>Whether a WILD column stands over this reel on this spin: nothing else may land there.</summary>
    public bool Covered(int reel) => Standing.Any(column => column.Reel == reel);

    /// <summary>
    /// What the start of a spin does to <paramref name="before"/>. Pure: the same board always collects the same way.
    /// </summary>
    /// <param name="before">The side as the spin before left it.</param>
    /// <param name="free">Whether this is a free round's side: its boxes never disappear and never go away once filled (Info_3.png).</param>
    /// <param name="luckyReel">The reel of the free round's Lucky Box (Info_4.png); −1 in the paid game, which has none.</param>
    public static ThoNgoSlide Of(ThoNgoBoard before, bool free, int luckyReel)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (luckyReel >= Reels || (!free && luckyReel >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(luckyReel), luckyReel, "The Lucky Box is a reel of the free round, and the paid game has none.");
        }

        var standing = new List<ThoNgoColumn>();
        foreach (var column in before.Columns)
        {
            // A column stored here stands on this spin; the Lucky Box's never counts down (Info_4.png).
            standing.Add(column.Lucky ? column : column with { Left = column.Left - 1 });
        }

        var boxes = new List<ThoNgoBox>();
        var formed = new List<ThoNgoColumn>();
        var collected = new List<ThoNgoCollected>();
        foreach (var box in before.Boxes.OrderBy(box => box.Reel))
        {
            var taken = Sliding(before.Pending, box.Reel);
            var room = ThoNgoBoard.BoxSize - box.Cakes.Count;
            // A box holds four; a collection that would overfill it stops there, because the four that fit have already turned
            // the reel into a WILD column and the box has nothing left to take them into.
            if (taken.Count > room)
            {
                taken = [.. taken.Take(room)];
            }

            if (taken.Count > 0)
            {
                collected.Add(new ThoNgoCollected(box.Reel, [.. taken.OrderBy(cake => cake.Cell).Select(cake => cake.Code)]));
            }

            var cakes = taken.Count == 0 ? box.Cakes : [.. box.Cakes, .. taken.Select(cake => cake.Code)];
            if (cakes.Count >= ThoNgoBoard.BoxSize)
            {
                var lucky = free && box.Reel == luckyReel;
                var column = new ThoNgoColumn(
                    box.Reel,
                    lucky ? ThoNgoBoard.LuckyMultiplier : 1 + Tally(cakes, Matcha),
                    lucky ? ThoNgoBoard.LuckyHold : Tally(cakes, Taro),
                    lucky,
                    cakes);
                standing.Add(column);
                formed.Add(column);
                // The free round's box empties and fills again; the paid game's is gone with the column it made (Info_3.png).
                if (free)
                {
                    boxes.Add(new ThoNgoBox(box.Reel, []));
                }

                continue;
            }

            // "If the box collects at least one mooncake it stays until it is full; otherwise it disappears on the next spin"
            // (Info_2.png) — so an empty box that caught nothing goes, and the free round's boxes never do.
            if (free || cakes.Count > 0)
            {
                boxes.Add(new ThoNgoBox(box.Reel, cakes));
            }
        }

        standing.Sort((left, right) => left.Reel.CompareTo(right.Reel));
        var covered = standing.Select(column => column.Reel).ToHashSet();
        return new ThoNgoSlide(
            boxes,
            standing,
            formed,
            collected,
            // A Khoai Môn under a WILD column is swallowed by it: the whole reel shows the column, so the cake is neither seen
            // again nor collected.
            [.. before.Sticky.Where(cell => !covered.Contains(ReelOf(cell))).Order()]);
    }

    /// <summary>
    /// What slides into the box of one reel, in the order it goes in: the Khoai Môn that are leaving after their extra spin
    /// first, then the mooncakes thrown on the last spin, each group by cell. Proved against the recorded box of reel 3, which
    /// reads "K1;K2;K1" where the cells are a Thập Cẩm at 12 and a carried Khoai Môn at 14.
    /// </summary>
    private static List<ThoNgoCake> Sliding(IReadOnlyList<ThoNgoCake> pending, int reel) =>
    [
        .. pending
            .Where(cake => ReelOf(cake.Cell) == reel)
            .OrderByDescending(cake => cake.Carried)
            .ThenBy(cake => cake.Cell),
    ];

    private static int Tally(IReadOnlyList<short> cakes, short code)
    {
        var count = 0;
        foreach (var cake in cakes)
        {
            if (cake == code)
            {
                count++;
            }
        }

        return count;
    }
}
