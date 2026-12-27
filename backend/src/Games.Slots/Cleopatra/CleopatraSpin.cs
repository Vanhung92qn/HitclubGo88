using Games.Slots.Cc30;
using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Games.Slots.Cleopatra;

/// <summary>
/// One spin of Bí Mật Cleopatra and what it does. A paid spin and a free spin read the same 243 ways, but not from the same
/// reels: only a free spin holds the wild, and only a paid spin the Scatter and the scarab.
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top: <c>Matrix[(reel * Rows) + row]</c>.</param>
/// <param name="Wins">What the ways won, symbol by symbol in the table's order, as the client's <c>payLines</c>.</param>
/// <param name="Free">Whether this is a free spin.</param>
/// <param name="Multiplier">What the free spin multiplies its ways by — its number in the free game, 1 to 10; 1 for a paid spin.</param>
public sealed record CleopatraSpin(IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, bool Free, int Multiplier)
{
    /// <summary>Three Scatters, one on each of reels 2, 3 and 4, open the free game (_frompack/infoPage2Left.csv).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>How many free spins they open: ten, and no free spin opens more ("Free Game with 10 Free Spins").</summary>
    public const int FreeSpinsGiven = 10;

    /// <summary>How many Scatters the grid shows.</summary>
    public int Scatters => Count(Matrix, Scatter);

    /// <summary>How many scarabs the grid shows.</summary>
    public int Scarabs => Count(Matrix, Scarab);

    /// <summary>What the ways pay before the multiplier, in coins.</summary>
    public long LineCoins => Wins.Sum(win => win.Coins);

    /// <summary>What the spin pays, in coins, the pool of a pop NOT counted: the ways times the multiplier.</summary>
    public long WonCoins => checked(LineCoins * Multiplier);

    /// <summary>A paid spin of three Scatters opens the free game; a free spin opens no other.</summary>
    public bool OpensFreeGame => !Free && Scatters >= ScattersForFreeGame;

    /// <summary>How many free spins this spin opens; 0 for one that opens none.</summary>
    public int FreeSpins => OpensFreeGame ? FreeSpinsGiven : 0;

    /// <summary>A paid spin of five scarabs opens the bonus game; a free spin has no scarab at all.</summary>
    public bool OpensBonus => !Free && Scarabs >= CleopatraBonus.ScarabsForBonus;

    /// <summary>
    /// The wild on all five reels of a free spin pops the jackpot (_frompack/infoPage2Right.csv: "Appears on all 5 reels hits
    /// the Jackpot of the Game"), whatever the ways pay besides. A paid spin holds no wild and never pops.
    /// </summary>
    public bool PopsJackpot => Free && ReelsShowing(Matrix, Wild) == Reels;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && !OpensFreeGame && !OpensBonus && !PopsJackpot;

    /// <summary>What these cells do. Pure: the same cells always read the same.</summary>
    /// <param name="multiplier">The free spin's multiplier, 1 to 10; 1 for a paid spin.</param>
    public static CleopatraSpin Read(IReadOnlyList<short> matrix, bool free, int multiplier = 1)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (multiplier < 1 || (!free && multiplier != 1))
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "A free spin multiplies by its number; a paid spin by one.");
        }

        var cells = matrix.ToArray();
        return new CleopatraSpin(cells, Table.Read(cells, Rows, Wild), free, multiplier);
    }

    /// <summary>The plain paid spin.</summary>
    public static CleopatraSpin Draw(IRandomSource random) => Read(CleopatraReels.DrawPaid(random), false);

    /// <summary>An operator's paid spin that opens the free game.</summary>
    public static CleopatraSpin DrawFreeGame(IRandomSource random) => Read(CleopatraReels.DrawPaid(random, scatters: true), false);

    /// <summary>An operator's paid spin that opens the bonus game.</summary>
    public static CleopatraSpin DrawBonusGame(IRandomSource random) => Read(CleopatraReels.DrawPaid(random, bonus: true), false);

    /// <summary>An operator's paid spin, and an auto-lose's, that pays nothing and opens nothing.</summary>
    public static CleopatraSpin DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No paid spin of Bí Mật Cleopatra that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>A free spin, the <paramref name="multiplier"/>th of its free game.</summary>
    /// <param name="jackpot">Whether the wild lands on every reel, whatever the draw says: an operator's jackpot.</param>
    public static CleopatraSpin DrawFree(IRandomSource random, int multiplier, bool jackpot = false) =>
        Read(CleopatraReels.DrawFree(random, jackpot), true, multiplier);

    /// <summary>
    /// A free spin that pays nothing and does not pop: what an auto-lose draws until, for a free game played under one.
    /// </summary>
    public static CleopatraSpin DrawFreeBlank(IRandomSource random, int multiplier)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = DrawFree(random, multiplier);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No free spin of Bí Mật Cleopatra that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>
    /// The cells the spin lights up, ascending, each once: every way it won, and the wilds that popped the jackpot. The
    /// Scatters that open the free game are not a win of the ways and are not lit (T519/SlotTablePayline9988.js, which lights
    /// only what a <c>payLines</c> entry names).
    /// </summary>
    public IReadOnlyList<int> Lit()
    {
        var cells = Matrix.ToArray();
        var lit = new SortedSet<int>();
        ReadOnlySpan<WildCount> wilds = [new WildCount(Wild, 1)];
        foreach (var win in Wins)
        {
            foreach (var cell in Table.Lit(cells, Rows, win, wilds))
            {
                lit.Add(cell);
            }
        }

        if (PopsJackpot)
        {
            for (var cell = 0; cell < Cells; cell++)
            {
                if (cells[cell] == Wild)
                {
                    lit.Add(cell);
                }
            }
        }

        return [.. lit];
    }
}
