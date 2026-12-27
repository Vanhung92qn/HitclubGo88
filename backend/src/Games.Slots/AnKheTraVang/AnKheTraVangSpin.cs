using Games.Slots.Cc30;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.AnKheTraVang;

/// <summary>
/// A paid spin of Ăn Khế Trả Vàng and what it does (Sprites/9998_Info_1.png to 9998_Info_4.png of bundle ktek_slot_9998).
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top, as the client's <c>matrix</c> once the frame lays it out by row.</param>
/// <param name="Wins">The ways won, in the pay table's order, as the client's <c>payLines</c>.</param>
public sealed record AnKheTraVangSpin(IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins)
{
    /// <summary>Three Scatters, one on each of reels 2, 3 and 4: the free game opens, and the player chooses among three (9998_Info_2.png).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>Three Bonuses, one on each of those reels: the mini game opens (9998_Info_1.png).</summary>
    public const int BonusesForMiniGame = 3;

    /// <summary>What the ways pay, in coins.</summary>
    public long WonCoins => Wins.Sum(win => win.Coins);

    public int Scatters => Count(Matrix, Scatter);

    public int Bonuses => Count(Matrix, Bonus);

    public bool OpensFreeGame => Scatters >= ScattersForFreeGame;

    public bool OpensMiniGame => Bonuses >= BonusesForMiniGame;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => Wins.Count == 0 && !OpensFreeGame && !OpensMiniGame;

    /// <summary>What these cells do. Pure: the same cells always read the same.</summary>
    public static AnKheTraVangSpin Read(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        // One wild, standing for one of whatever a run needs: the multiplier is the free game's (9998_Info_2.png).
        return new AnKheTraVangSpin([.. matrix], Table.Read([.. matrix], Rows, Phoenix));
    }

    /// <summary>The plain draw.</summary>
    public static AnKheTraVangSpin Draw(IRandomSource random) => Read(AnKheTraVangReels.DrawPaid(random));

    /// <summary>An operator's spin that opens the free game: a Scatter on each of reels 2, 3 and 4.</summary>
    public static AnKheTraVangSpin DrawFreeGame(IRandomSource random) => Read(AnKheTraVangReels.DrawPaid(random, scatters: true));

    /// <summary>An operator's spin that opens the mini game: a Bonus on each of those reels.</summary>
    public static AnKheTraVangSpin DrawMiniGame(IRandomSource random) => Read(AnKheTraVangReels.DrawPaid(random, bonuses: true));

    /// <summary>An operator's spin, and an auto-lose's, that pays nothing and opens nothing.</summary>
    public static AnKheTraVangSpin DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Ăn Khế Trả Vàng that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}

/// <summary>
/// One free spin of Ăn Khế Trả Vàng (9998_Info_2.png): every wild of the spin stands for <paramref name="Multiplier"/> of whatever
/// symbol a run needs — "WILD mang hệ số nhân, áp dụng cho tổ hợp có chứa nó" — and each Scatter it shows gives one more free
/// spin. The multiplier is the one the chosen option drew and never changes inside a free game
/// (TutorialData9998b.json: every <c>freeSpinResult</c> of the recorded session carries the <c>multiplier</c> of its
/// <c>freeSpinOptionResult</c>).
/// </summary>
/// <param name="Multiplier">What one wild cell counted for on this spin.</param>
/// <param name="Scatters">How many Scatters landed: as many more free spins.</param>
/// <param name="Left">Free spins still to come after this one, the Scatters counted in.</param>
public sealed record AnKheTraVangFreeSpin(
    IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, int Multiplier, int Scatters, int Left)
{
    /// <summary>What one Scatter gives (9998_Info_2.png, "Mỗi biểu tượng SCATTER sẽ được thêm 1 lượt quay").</summary>
    public const int SpinsPerScatter = 1;

    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>
    /// What these cells do on a free spin of this multiplier. Pure.
    /// </summary>
    /// <param name="left">Free spins still to come after this one, before its own Scatters are counted.</param>
    public static AnKheTraVangFreeSpin Read(IReadOnlyList<short> matrix, int multiplier, int left)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (multiplier < AnKheTraVangFreeOptions.LeastMultiplier || left < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier), "A free spin starts from a multiplier of two or more, with no spins owed back.");
        }

        var wins = Table.Read([.. matrix], Rows, [new WildCount(Phoenix, multiplier)]);
        var scatters = Count(matrix, Scatter);
        return new AnKheTraVangFreeSpin([.. matrix], wins, multiplier, scatters, left + (scatters * SpinsPerScatter));
    }

    /// <summary>The plain draw of a free spin.</summary>
    public static AnKheTraVangFreeSpin Draw(IRandomSource random, int multiplier, int left) =>
        Read(AnKheTraVangReels.DrawFree(random), multiplier, left);
}
