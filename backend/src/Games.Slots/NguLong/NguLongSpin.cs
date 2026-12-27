using Games.Slots.Cc30;
using static Games.Slots.NguLong.NguLongSymbols;

namespace Games.Slots.NguLong;

/// <summary>
/// One spin of Ngũ Long, paid or free, and what it does (Sprites/Info_page1.png … Info_page6.png of bundle ktek_slot_9987). A free
/// spin reads the same way as a paid one — all ways from reel 1, one wild standing for every symbol but the Scatter — and differs
/// only in the rows its reels show and in where its multiplier comes from.
/// </summary>
/// <param name="Free">Whether this is a free spin: its three middle reels show four rows (<see cref="FreeReelRows"/>).</param>
/// <param name="Matrix">The cells by reel, row 0 at the top, a rectangle of <see cref="RowsOf"/> rows; a cell a short reel does not have is 0.</param>
/// <param name="Wins">The ways won, in the pay table's order, as the client's <c>payLines</c> without the Scatter's line.</param>
/// <param name="Multiplier">What the wild carries on this spin, as the client's <c>nwm</c>: it multiplies the ways a wild took part in.</param>
/// <param name="Jackpot">Where the jackpot symbol landed, ascending, as the client's <c>subSym</c> and <c>fSubSym</c>.</param>
public sealed record NguLongSpin(
    bool Free, IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, int Multiplier, IReadOnlyList<int> Jackpot)
{
    /// <summary>Three Scatters running from reel 1: the free game opens (Info_page4.png).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>What one coin of the pay table is worth in a spin's own coins: a spin stakes fifty of them at the lowest extra level.</summary>
    public const int Credits = 50;

    /// <summary>The rows this spin's grid is a rectangle of: three for a paid spin, four for a free one.</summary>
    public int RowsOf => Free ? FreeRows : Rows;

    /// <summary>How many rows each reel really shows.</summary>
    public IReadOnlyList<int> ReelRows => Free ? FreeReelRows : PaidReelRows;

    public static readonly IReadOnlyList<int> PaidReelRows = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>How many reels from reel 1 show the Scatter, each in turn.</summary>
    public int Scatters => ScatterRun(Matrix, RowsOf);

    /// <summary>
    /// Whether this run of a symbol took the wild, which is what the client tags "K" and shows the multiplier of: the wild lands on
    /// reels 2, 3 and 4 alone, so a run holds it when its own reels do.
    /// </summary>
    public bool Multiplied(WayWin win)
    {
        for (var cell = 0; cell < win.Reels * RowsOf; cell++)
        {
            if (Matrix[cell] == Wild)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What one way of this run pays, with the spin's multiplier when the run took the wild.</summary>
    public int PayOf(WayWin win)
    {
        return Multiplied(win) ? checked(win.Pay * Multiplier) : win.Pay;
    }

    /// <summary>What the ways pay, in coins of the pay table.</summary>
    public long LineCoins => Wins.Sum(win => checked((long)win.Ways * PayOf(win)));

    /// <summary>What the Scatter pays, in coins of the pay table: so many whole bets (Info_page4.png).</summary>
    public long ScatterCoins => (long)ScatterBets(Scatters) * Credits;

    /// <summary>What this spin pays, in coins of the pay table, without the pool of a jackpot.</summary>
    public long WonCoins => checked(LineCoins + ScatterCoins);

    /// <summary>Whether any way took the wild: the client is sent <c>nwm</c> only then, as the recorded frames send it.</summary>
    public bool ShowsMultiplier => Wins.Any(Multiplied);

    /// <summary>How many reels from reel 1 carry the jackpot symbol, each in turn (Info_page6.png, "từ trái qua phải liên tiếp").</summary>
    public int JackpotRun
    {
        get
        {
            var run = 0;
            while (run < Reels && Jackpot.Any(cell => cell / RowsOf == run))
            {
                run++;
            }

            return run;
        }
    }

    /// <summary>
    /// The jackpot this spin pops: five jackpot symbols running from reel 1 take KIM TÀI, four take NGÂN LỘC (Info_page6.png).
    /// Null for a spin that pops none, however many of them landed out of a run.
    /// </summary>
    public JackpotTier? Pops => JackpotRun switch
    {
        Reels => JackpotTier.Grand,
        4 => JackpotTier.Major,
        _ => null,
    };

    public bool OpensFreeGame => Scatters >= ScattersForFreeGame;

    /// <summary>Pays nothing, pops nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && Pops is null && !OpensFreeGame;

    /// <summary>What these cells do with this multiplier and these jackpot symbols. Pure: the same three always read the same.</summary>
    public static NguLongSpin Read(bool free, IReadOnlyList<short> matrix, int multiplier, IReadOnlyList<int> jackpot)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(jackpot);
        var rows = free ? FreeRows : Rows;
        if (matrix.Count != rows * Reels)
        {
            throw new ArgumentException("Five reels of the spin's rows.", nameof(matrix));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(multiplier, 1);
        if (jackpot.Any(cell => cell < 0 || cell >= matrix.Count))
        {
            throw new ArgumentException("A jackpot symbol sits on a cell of the grid.", nameof(jackpot));
        }

        // One wild stands for every paying symbol (Info_page3.png); the Scatter it never stands for pays on its own run.
        var wins = Table.Read([.. matrix], rows, Wild);
        return new NguLongSpin(free, [.. matrix], wins, multiplier, [.. jackpot]);
    }

    /// <summary>The plain draw of a paid spin.</summary>
    public static NguLongSpin Draw(IRandomSource random, int betLevel)
    {
        var cells = NguLongReels.DrawPaid(random);
        return Read(false, cells, NguLongReels.DrawMultiplier(random), Marks(cells, PaidReelRows, Rows, betLevel, random));
    }

    /// <summary>An operator's paid spin that pops a jackpot: the jackpot symbol on the five reels it takes, or on the first four.</summary>
    public static NguLongSpin DrawJackpot(IRandomSource random, int betLevel, JackpotTier tier)
    {
        var run = tier switch
        {
            JackpotTier.Grand => Reels,
            JackpotTier.Major => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Ngũ Long has KIM TÀI and NGÂN LỘC."),
        };
        var cells = NguLongReels.DrawPaid(random);
        return Read(false, cells, NguLongReels.DrawMultiplier(random), Marks(cells, PaidReelRows, Rows, betLevel, random, run));
    }

    /// <summary>An operator's paid spin that opens the free game: a Scatter on each of the first three reels.</summary>
    public static NguLongSpin DrawFreeGame(IRandomSource random, int betLevel)
    {
        var cells = NguLongReels.DrawPaid(random, scatters: ScattersForFreeGame);
        return Read(false, cells, NguLongReels.DrawMultiplier(random), Marks(cells, PaidReelRows, Rows, betLevel, random));
    }

    /// <summary>An operator's paid spin, and an auto-lose's, that pays nothing and opens nothing.</summary>
    public static NguLongSpin DrawBlank(IRandomSource random, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var cells = NguLongReels.DrawPaid(random, blank: true);
            var spin = Read(false, cells, NguLongReels.DrawMultiplier(random), Marks(cells, PaidReelRows, Rows, betLevel, random));
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Ngũ Long that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>The plain draw of a free spin of this dragon, whose wild carries one of its multipliers.</summary>
    public static NguLongSpin DrawFree(IRandomSource random, int betLevel, NguLongDragon dragon)
    {
        ArgumentNullException.ThrowIfNull(dragon);
        var cells = NguLongReels.DrawFree(random);
        return Read(true, cells, dragon.DrawMultiplier(random), Marks(cells, FreeReelRows, FreeRows, betLevel, random));
    }

    private static int[] Marks(
        IReadOnlyList<short> cells, IReadOnlyList<int> reelRows, int rows, int betLevel, IRandomSource random, int run = 0) =>
        NguLongReels.DrawJackpot(cells, rows, reelRows, betLevel, random, run);
}
