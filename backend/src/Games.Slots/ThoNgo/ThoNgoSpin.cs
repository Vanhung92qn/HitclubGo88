using Games.Slots.Cc30;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.ThoNgo;

/// <summary>One hot bonus the client draws on the grid: a cell and what it pays (the client's <c>iCLN</c> / <c>iCLF</c> entry "12:50000.0000").</summary>
/// <param name="Cell">The cell it is drawn over: a Thập Cẩm mooncake's own cell, or the TOP cell of a WILD column.</param>
/// <param name="Money">What it pays; zero for a column that pays none, which the client lists and draws nothing for.</param>
public readonly record struct ThoNgoCash(int Cell, long Money);

/// <summary>
/// One spin of Thỏ Ngố, paid or free, and everything it does (Sprites of bundle ktek_slotv3_9697, 9697_Info_1.png …
/// _Info_4.png). Pure: the same board, the same cells and the same mooncakes always read the same.
/// </summary>
/// <param name="Bet">What the session stakes: the hot bonus, the Scatter bonus and the maximum win are all read in total bets.</param>
/// <param name="Free">Whether this is a free spin.</param>
/// <param name="LuckyReel">The reel of the free round's Lucky Box (Info_4.png); −1 on a paid spin.</param>
/// <param name="Slide">What the start of the spin did to the gift boxes: what slid in, what filled, what stands.</param>
/// <param name="Expanded">The cells with the WILD columns and the Khoai Môn held over, before the rabbit throws: the client's <c>mx0</c>.</param>
/// <param name="Matrix">The same cells with this spin's mooncakes on them: the client's <c>mx</c>, and what the lines are read from.</param>
/// <param name="Thrown">The mooncakes the rabbit threw this spin, cell ascending.</param>
/// <param name="Wins">The lines that paid, in line order: the client's <c>pl</c>.</param>
/// <param name="Cash">The hot bonuses the spin shows, in the order the client lists them: the client's <c>iCLN</c> / <c>iCLF</c>.</param>
/// <param name="Scatters">How many Scatters the grid shows, 0 to 5; always 0 inside the free game.</param>
/// <param name="After">The board this spin leaves behind, which the next one collects from.</param>
public sealed record ThoNgoSpin(
    CoinBet Bet,
    bool Free,
    int LuckyReel,
    ThoNgoSlide Slide,
    IReadOnlyList<short> Expanded,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<ThoNgoCake> Thrown,
    IReadOnlyList<ThoNgoLineWin> Wins,
    IReadOnlyList<ThoNgoCash> Cash,
    int Scatters,
    ThoNgoBoard After)
{
    /// <summary>How many Scatters open the free game (Info_3.png, "3 / 4 / 5 SCATTER").</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>How many free spins they give, however many of them landed (Info_3.png, "6 Lượt quay miễn phí").</summary>
    public const int FreeSpins = 6;

    /// <summary>What a WILD column that fills inside the free round adds (Info_3.png, Info_4.png: "+1 Lượt quay miễn phí").</summary>
    public const int ColumnFreeSpin = 1;

    /// <summary>What four and five Scatters pay on top, in total bets (Info_3.png); three pay nothing extra.</summary>
    public static readonly IReadOnlyList<int> ScatterTotalBets = [0, 0, 0, 0, 3, 10];

    /// <summary>
    /// The most a free round may win, in total bets, the jackpot left out (Info_3.png, "Free Game kết thúc ngay khi đạt Thắng
    /// Tối Đa bằng x10.000 Tổng cược (không bao gồm tiền thắng Jackpot)").
    /// </summary>
    public const int MaxWinTotalBets = 10_000;

    /// <summary>What one Thập Cẩm mooncake pays: half a total bet (Info_1.png, Info_2.png, "0,5x Tổng cược").</summary>
    public long HotBonus => Bet.TotalBet / 2;

    /// <summary>What the lines paid, their multipliers counted.</summary>
    public long LineMoney => Bet.Pay(Wins.Sum(win => win.PaidCoins));

    /// <summary>What the hot bonuses paid: the client's <c>iCA</c>.</summary>
    public long CashMoney => Cash.Sum(cash => cash.Money);

    /// <summary>What four or five Scatters paid on top: the client's <c>scWAmt</c>, which rides inside <see cref="WonMoney"/>.</summary>
    public long ScatterMoney => Free ? 0 : checked(ScatterTotalBets[Scatters] * Bet.TotalBet);

    /// <summary>What this spin pays, the jackpot apart: the client's <c>wa</c>.</summary>
    public long WonMoney => checked(LineMoney + CashMoney + ScatterMoney);

    /// <summary>The WILD columns that filled on this spin.</summary>
    public IReadOnlyList<ThoNgoColumn> Formed => Slide.Formed;

    /// <summary>The Lucky Box filled: the jackpot pops at once (Info_4.png).</summary>
    public bool PopsJackpot => Slide.Formed.Any(column => column.Lucky);

    /// <summary>A paid spin whose three Scatters open the free round.</summary>
    public bool OpensFreeGame => !Free && Scatters >= ScattersForFreeGame;

    /// <summary>How many free spins this spin gives: six when it opens the round, one for each WILD column that fills inside it.</summary>
    public int FreeSpinsGiven => Free
        ? Slide.Formed.Count * ColumnFreeSpin
        : OpensFreeGame ? FreeSpins : 0;

    /// <summary>
    /// No line paid and no Scatter landed: what an auto-lose and an order for nothing draw until
    /// (docs/TINH-NANG-CHO-PHEP.md). A WILD column that an earlier spin filled the box of still pays its hot bonus here,
    /// because the player watched that box fill and the bonus was promised before this spin was ordered.
    /// </summary>
    public bool IsBlank => Wins.Count == 0 && Scatters == 0;

    /// <summary>
    /// What these cells do. The boxes collect first — which is what makes the WILD columns of this spin — and only then are the
    /// reels drawn, so nothing of the spin may land on a reel a column covers.
    /// </summary>
    /// <param name="bet">What the session stakes.</param>
    /// <param name="before">The side of the board the spin before left.</param>
    /// <param name="free">Whether this is a free spin.</param>
    /// <param name="luckyReel">The free round's Lucky Box reel; −1 on a paid spin.</param>
    /// <param name="paying">Twenty paying symbols, one a cell: what the reels show before anything is laid on them.</param>
    /// <param name="scatters">Where the Scatters landed, ascending; empty inside the free game.</param>
    /// <param name="thrown">The mooncakes the rabbit threw, cell ascending.</param>
    /// <param name="newBoxes">The reels a new, empty gift box appears under; empty inside the free game, which always has five.</param>
    public static ThoNgoSpin Read(
        CoinBet bet,
        ThoNgoBoard before,
        bool free,
        int luckyReel,
        IReadOnlyList<short> paying,
        IReadOnlyList<int> scatters,
        IReadOnlyList<ThoNgoCake> thrown,
        IReadOnlyList<int> newBoxes)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(paying);
        ArgumentNullException.ThrowIfNull(scatters);
        ArgumentNullException.ThrowIfNull(thrown);
        ArgumentNullException.ThrowIfNull(newBoxes);
        if (paying.Count != Cells || paying.Any(symbol => !PaysAlone(symbol)))
        {
            throw new ArgumentException("Five reels of four paying symbols.", nameof(paying));
        }

        if (bet.TotalBet % 2 != 0)
        {
            throw new ArgumentException("A total bet of Thỏ Ngố is even: a Thập Cẩm mooncake pays half of one.", nameof(bet));
        }

        var slide = ThoNgoSlide.Of(before, free, luckyReel);
        var expanded = paying.ToArray();
        foreach (var cell in scatters)
        {
            if (free)
            {
                throw new ArgumentException("The Scatter never shows inside the free game.", nameof(scatters));
            }

            if (slide.Covered(ReelOf(cell)))
            {
                throw new ArgumentException("A reel a WILD column covers shows nothing else.", nameof(scatters));
            }

            expanded[cell] = Scatter;
        }

        foreach (var column in slide.Standing)
        {
            for (var row = 0; row < Rows; row++)
            {
                expanded[CellAt(column.Reel, row)] = Column;
            }
        }

        foreach (var cell in slide.Sticky)
        {
            expanded[cell] = Taro;
        }

        var matrix = expanded.ToArray();
        foreach (var cake in thrown)
        {
            if (!IsCake(cake.Code) || cake.Carried)
            {
                throw new ArgumentException("The rabbit throws one of the four mooncakes, and throws it new.", nameof(thrown));
            }

            if (slide.Covered(ReelOf(cake.Cell)) || matrix[cake.Cell] != expanded[cake.Cell] || expanded[cake.Cell] != paying[cake.Cell])
            {
                throw new ArgumentException("A mooncake lands on a paying cell of a reel no WILD column covers, and on no cell twice.", nameof(thrown));
            }

            matrix[cake.Cell] = cake.Code;
        }

        var multipliers = slide.Multipliers;
        var hotBonus = bet.TotalBet / 2;
        var cash = new List<ThoNgoCash>();
        foreach (var cake in thrown)
        {
            if (cake.Code == Mixed)
            {
                cash.Add(new ThoNgoCash(cake.Cell, hotBonus));
            }
        }

        foreach (var column in slide.Standing)
        {
            // A column pays its box's Thập Cẩm once, on the spin it fills; the Lucky Box's pays none at all, and a column
            // standing on from an earlier spin is told as nothing — which is what the recorded frames spell "12:0.0000".
            var fills = slide.Formed.Any(filled => filled.Reel == column.Reel);
            var money = fills && !column.Lucky
                ? checked(column.Recipe.Count(cake => cake == Mixed) * hotBonus)
                : 0;
            cash.Add(new ThoNgoCash(TopOf(column.Reel), money));
        }

        cash.Sort((left, right) => CompareRowMajor(left.Cell, right.Cell));

        var boxes = slide.Boxes;
        if (newBoxes.Count > 0)
        {
            if (free)
            {
                throw new ArgumentException("A free round has a gift box under every reel from the start.", nameof(newBoxes));
            }

            var taken = boxes.Select(box => box.Reel).ToHashSet();
            foreach (var reel in newBoxes)
            {
                if (!taken.Add(reel) || slide.Covered(reel))
                {
                    throw new ArgumentException("A new gift box appears under a reel that has neither a box nor a WILD column.", nameof(newBoxes));
                }
            }

            boxes = [.. boxes, .. newBoxes.Select(reel => new ThoNgoBox(reel, []))];
            boxes = [.. boxes.OrderBy(box => box.Reel)];
        }

        var after = new ThoNgoBoard(
            boxes,
            [.. slide.Standing.Where(column => column.Left >= 1)],
            [.. thrown.Where(cake => cake.Code == Taro).Select(cake => cake.Cell).Order()],
            [
                .. slide.Sticky.Select(cell => new ThoNgoCake(cell, Taro, Carried: true)),
                .. thrown.Where(cake => cake.Code != Taro),
            ]);

        return new ThoNgoSpin(
            bet,
            free,
            luckyReel,
            slide,
            expanded,
            matrix,
            [.. thrown],
            ReadLines(matrix, multipliers),
            cash,
            Count(expanded, Scatter),
            after);
    }

    /// <summary>
    /// A drawn spin: the boxes collect, then the reels, the Scatters, the rabbit's mooncakes and — in the paid game — the new
    /// gift boxes are drawn in that order, because each of them has to know what the one before left on the grid.
    /// </summary>
    /// <param name="scattersAll">Every reel that can take a Scatter does: an operator's order for the free game.</param>
    /// <param name="nothing">No Scatter and no mooncake at all: an auto-lose, and an operator's order for a spin that does nothing.</param>
    /// <param name="fillReel">The one reel the rabbit throws at, as many as it can: an operator's jackpot order. −1 for the whole grid.</param>
    public static ThoNgoSpin Draw(
        CoinBet bet,
        ThoNgoBoard before,
        bool free,
        int luckyReel,
        IRandomSource random,
        bool scattersAll = false,
        bool nothing = false,
        int fillReel = -1)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(random);
        var slide = ThoNgoSlide.Of(before, free, luckyReel);
        var paying = ThoNgoReels.DrawPaying(random);
        int[] scatters = free ? [] : ThoNgoReels.DrawScatters(random, slide.Covered, scattersAll, nothing);
        var taken = scatters.ToHashSet();
        taken.UnionWith(slide.Sticky);
        var count = nothing ? 0 : ThoNgoReels.DrawThrow(random, free);
        if (fillReel >= 0)
        {
            count = ThoNgoBoard.BoxSize;
        }

        var thrown = ThoNgoReels.DrawCakes(random, count, taken.Contains, slide.Covered, fillReel);
        int[] boxes = free
            ? []
            : ThoNgoReels.DrawBoxes(random, reel => slide.Boxes.Any(box => box.Reel == reel), slide.Covered);
        return Read(bet, before, free, luckyReel, paying, scatters, thrown, boxes);
    }

    /// <summary>
    /// A paid spin, and a free spin, whose lines pay NOTHING: the rabbit throws nothing, no Scatter lands, and the reels are
    /// drawn again until no line pays at all. A WILD column an EARLIER spin filled the box of still stands — the player
    /// watched that box fill, so holding it back would be a lie on the screen — and still pays its hot bonus; what this does
    /// is keep the forced spin from paying a LINE on top of it.
    /// </summary>
    /// <remarks>
    /// A line pays on a run of three, so no line pays exactly when each line's first three cells hold two different symbols
    /// that are not wild. That can be laid when at least two of reels 1, 2 and 3 are free of a WILD column, and cannot when
    /// two of the three are covered: every line then has one cell of its own to show and the run reaches three whatever it
    /// is. Where it cannot, <see cref="Losing"/> lays the grid that pays LEAST.
    /// </remarks>
    public static ThoNgoSpin DrawNothing(CoinBet bet, ThoNgoBoard before, bool free, int luckyReel, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(random);
        var slide = ThoNgoSlide.Of(before, free, luckyReel);
        var open = 0;
        for (var reel = 0; reel < RunForAPay; reel++)
        {
            if (!slide.Covered(reel))
            {
                open++;
            }
        }

        if (open >= 2)
        {
            for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
            {
                var spin = Draw(bet, before, free, luckyReel, random, nothing: true);
                if (spin.Wins.Count == 0)
                {
                    return spin;
                }
            }
        }

        int[] boxes = free
            ? []
            : ThoNgoReels.DrawBoxes(random, reel => slide.Boxes.Any(box => box.Reel == reel), slide.Covered);
        return Read(bet, before, free, luckyReel, Losing(slide), [], [], boxes);
    }

    /// <summary>How many cells a run must reach to pay: the first three reels decide whether a line pays at all.</summary>
    private const int RunForAPay = 3;

    /// <summary>
    /// The grid that pays least under these WILD columns: one symbol over each whole reel, the eight tried against each
    /// other. Every line sees the same columns, so every line can be held to the same least pay at the same time, and a grid
    /// of whole reels reaches it — which makes this the least of ALL grids, not only of the plain ones. It is plain to look
    /// at, and it is laid only where no grid pays nothing at all.
    /// </summary>
    private static short[] Losing(ThoNgoSlide slide)
    {
        var multipliers = slide.Multipliers;
        var best = Array.Empty<short>();
        var least = long.MaxValue;
        var reels = new short[Reels];
        var run = new short[Reels];
        var at = new int[Reels];
        while (true)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                reels[reel] = Cheapest[at[reel]];
                run[reel] = slide.Covered(reel) ? Column : reels[reel];
            }

            var read = Pays.Read(run);
            var multiplier = 0;
            for (var reel = 0; reel < read.Run; reel++)
            {
                multiplier += MultiplierAt(run[reel], reel, multipliers);
            }

            var pay = PayRates.Pay(1, read.RateBp) * Math.Max(1, multiplier);
            if (pay < least)
            {
                least = pay;
                best = [.. reels];
                if (least == 0)
                {
                    break;
                }
            }

            var carry = Reels - 1;
            while (carry >= 0 && ++at[carry] == Cheapest.Count)
            {
                at[carry] = 0;
                carry--;
            }

            if (carry < 0)
            {
                break;
            }
        }

        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                cells[CellAt(reel, row)] = best[reel];
            }
        }

        return cells;
    }

    /// <summary>The paying symbols from the one worth least, so a tie between two grids that pay the same takes the cheaper symbol.</summary>
    private static readonly IReadOnlyList<short> Cheapest = [.. Paying.Reverse()];
}
