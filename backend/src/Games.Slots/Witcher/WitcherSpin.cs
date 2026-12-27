using Games.Slots.Cc30;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Witcher;

/// <summary>
/// A paid spin of the Witcher and what it does (Sprites/Info_1.png, Info_3.png, Info_4.png of bundle ktek_slot_9985).
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top, as the client's <c>matrix</c>.</param>
/// <param name="Wins">The ways won, in the pay table's order, as the client's <c>payLines</c>.</param>
/// <param name="Swords">Where the twin swords landed, ascending, as the client's <c>subSym1</c>.</param>
public sealed record WitcherSpin(IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, IReadOnlyList<int> Swords)
{
    /// <summary>Five twin swords, one on each reel: the jackpot pops (Info_4.png).</summary>
    public const int SwordsForJackpot = Reels;

    /// <summary>Three Scatters, one on each of reels 2, 3 and 4: eight free spins (Info_3.png).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>What the free game gives (Info_3.png, "thưởng 8 lần quay miễn phí").</summary>
    public const int FreeSpins = 8;

    /// <summary>What the ways pay, in coins.</summary>
    public long WonCoins => Wins.Sum(win => win.Coins);

    public int Scatters => Count(Matrix, Scatter);

    public bool PopsJackpot => Swords.Count == SwordsForJackpot;

    public bool OpensFreeGame => Scatters >= ScattersForFreeGame;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => Wins.Count == 0 && !PopsJackpot && !OpensFreeGame;

    /// <summary>What these cells do. Pure: the same cells with the same swords always read the same.</summary>
    public static WitcherSpin Read(IReadOnlyList<short> matrix, IReadOnlyList<int> swords)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(swords);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        // Only Geralt is wild in the paid game: the wild of Triss and Yennefer is the free game's (Info_3.png).
        var wins = Table.Read([.. matrix], Rows, Geralt);
        return new WitcherSpin([.. matrix], wins, [.. swords]);
    }

    /// <summary>The plain draw.</summary>
    public static WitcherSpin Draw(IRandomSource random)
    {
        var cells = WitcherReels.DrawPaid(random);
        return Read(cells, WitcherReels.DrawSwords(cells, random));
    }

    /// <summary>An operator's spin that pops the jackpot: the twin swords on all five reels (Geralt stays off reel 1, which must pay).</summary>
    public static WitcherSpin DrawJackpot(IRandomSource random)
    {
        var cells = WitcherReels.DrawPaid(random, geralt: false);
        return Read(cells, WitcherReels.DrawSwords(cells, random, all: true));
    }

    /// <summary>An operator's spin that opens the free game: a Scatter on each of reels 2, 3 and 4.</summary>
    public static WitcherSpin DrawFreeGame(IRandomSource random)
    {
        var cells = WitcherReels.DrawPaid(random, scatters: true);
        return Read(cells, WitcherReels.DrawSwords(cells, random));
    }

    /// <summary>An operator's spin, and an auto-lose's, that pays nothing and opens nothing.</summary>
    public static WitcherSpin DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of the Witcher that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}

/// <summary>
/// One free spin of the Witcher (Info_3.png): Geralt fills reel 3, and each wild of Triss and Yennefer on reels 1 and 5 stands
/// for <paramref name="Multiplier"/> of whatever symbol a run needs. Every such wild fills one of the magic bar's four marks;
/// a full bar raises the multiplier by one and starts over.
/// </summary>
/// <param name="Multiplier">What a wild of Triss and Yennefer counted for on this spin: the bar's multiplier before it.</param>
/// <param name="Landed">How many of those wilds landed, as the client's <c>flwc</c>.</param>
/// <param name="MultiplierAfter">The multiplier the next free spin uses, as the client's <c>fwm</c>.</param>
/// <param name="BarAfter">The marks of the bar after this spin, as the client's <c>fmbl</c>.</param>
/// <param name="Left">Free spins still to come after this one.</param>
public sealed record WitcherFreeSpin(
    IReadOnlyList<short> Matrix,
    IReadOnlyList<WayWin> Wins,
    int Multiplier,
    int Landed,
    int MultiplierAfter,
    int BarAfter,
    int Left)
{
    /// <summary>The marks of the magic bar; the fourth fills it (Info_3.png, four marks drawn on the bar).</summary>
    public const int BarMarks = 4;

    /// <summary>What the wilds of Triss and Yennefer count for as the free game begins (Info_3.png, "khởi đầu … là x2").</summary>
    public const int FirstMultiplier = 2;

    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>Whether this run of a symbol took a wild of Triss and Yennefer, which is what the client shows the multiplier of.</summary>
    public bool Multiplied(WayWin win) => Multiplier > 1 && Matrix.Take(win.Reels * Rows).Contains(Magic);

    /// <summary>What these cells do on a free spin that starts from this multiplier and this bar. Pure.</summary>
    public static WitcherFreeSpin Read(IReadOnlyList<short> matrix, int multiplier, int bar, int left)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (multiplier < FirstMultiplier || bar is < 0 or >= BarMarks || left < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier), "A free spin starts from a multiplier of two or more and a bar below full.");
        }

        var wins = Table.Read([.. matrix], Rows, [new WildCount(Geralt, 1), new WildCount(Magic, multiplier)]);
        var landed = Count(matrix, Magic);
        var after = multiplier;
        var marks = bar + landed;
        while (marks >= BarMarks)
        {
            marks -= BarMarks;
            after++;
        }

        return new WitcherFreeSpin([.. matrix], wins, multiplier, landed, after, marks, left);
    }

    /// <summary>The plain draw of a free spin.</summary>
    public static WitcherFreeSpin Draw(IRandomSource random, int multiplier, int bar, int left) =>
        Read(WitcherReels.DrawFree(random), multiplier, bar, left);
}
