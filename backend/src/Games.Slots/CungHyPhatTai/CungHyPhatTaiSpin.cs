using Games.Slots.Cc30;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Games.Slots.CungHyPhatTai;

/// <summary>
/// The bonus bar of Cung Hỷ Phát Tài (Sprites/_2/Info_3.png, "Bảng thưởng đặc biệt"): five cells, one above each reel. A Gong
/// that lands on reel <c>i</c> collects cell <c>i</c> — credits, the free round, or the jackpot wheel.
/// <para>
/// 🔴 Cells 1 and 3 are ALWAYS the jackpot, and the normal round cannot reach them: the client locks them there
/// (T534/MiniReel9968.js:
/// <c>n = 1 === e || 3 === e</c> locks those two, and T531/FreeGameDirector9968.js alone sends <c>UNBLOCK_JACKPOT</c>), and
/// thirty-five of the thirty-eight recorded bars of _frompack/TutorialData9968.json hold "JP" in both. The other three are one
/// step, the tutorial's first demo, where the client has not unlocked the two cells yet (TutorialText9968.json
/// UN_LOCK_JACKPOT: "Bảng thưởng khi vào vòng quay miễn phí sẽ kích hoạt ở cột 2 và 4"). The normal round therefore never reaches a
/// jackpot at all: the Gong lands only on reels 0, 2 and 4 of a paid spin (<see cref="CungHyPhatTaiReels"/>), and a paid spin's
/// three open cells hold no jackpot. The jackpot is a free-round feature, exactly as Sprites/_2/Info_3.png says.
/// </para>
/// <para>
/// 🔴 <c>MINI_SYMBOL_NAME_LIST</c> of T531/Config9968.js:30 is the strip the cell SCROLLS, not the values it may stop on: the
/// recorded bars hold 250, 300, 400, 750 and 1,250, and none of those is on that strip. The server chooses the values, and this
/// is the choice (docs/cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md). The recorded paid spins stop on small credits (100, 200)
/// and the recorded free spins on large ones (300…1,250), which is what the two bags below keep.
/// </para>
/// </summary>
public static class CungHyPhatTaiBar
{
    /// <summary>How many cells the bar has: one above each reel.</summary>
    public const int Cells = Reels;

    /// <summary>A cell that opens the free round, the client's "FR".</summary>
    public const int FreeRound = -1;

    /// <summary>A cell that gives one spin of the jackpot wheel, the client's "JP".</summary>
    public const int Jackpot = -2;

    /// <summary>The cells the normal round cannot reach, which always hold <see cref="Jackpot"/>.</summary>
    public static bool IsLocked(int cell) => cell is 1 or 3;

    /// <summary>What a Gong collecting this cell pays, in coins, before the multiplier; 0 for a cell that pays no credits.</summary>
    public static int CreditsOf(int cell) => cell > 0 ? cell : 0;

    /// <summary>The cell's name on the wire, as the client reads it (T531/DataStore9968.js:57 <c>bRoll</c> → <c>bonusRoll</c>).</summary>
    public static string NameOf(int cell) => cell switch
    {
        FreeRound => "FR",
        Jackpot => "JP",
        > 0 => cell.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, "Not a cell of the bonus bar."),
    };

    /// <summary>The cell a name on the wire stands for; used by the tests that replay the recorded frames.</summary>
    public static int Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name switch
        {
            "FR" => FreeRound,
            "JP" => Jackpot,
            _ => int.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var credits) && credits > 0
                ? credits
                : throw new ArgumentOutOfRangeException(nameof(name), name, "Not a cell of the bonus bar."),
        };
    }
}

/// <summary>
/// One spin of Cung Hỷ Phát Tài: the grid, what its fifty lines won, the bonus bar that stood over it, and the bar's
/// multiplier. A paid spin and a free spin read the same; they draw differently (<see cref="CungHyPhatTaiReels"/>).
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top: <c>Matrix[(reel * Rows) + row]</c>.</param>
/// <param name="Wins">What the fifty lines won, by line number ascending, as the client's <c>pLines</c>.</param>
/// <param name="Bar">The five cells of the bonus bar, one above each reel, as the client's <c>bRoll</c>.</param>
/// <param name="Multiplier">
/// What the bar's credits are multiplied by, the client's <c>mul</c>: 1 on a paid spin, 1 to 5 on a free spin. It never touches
/// a line win — the recorded free spin of <c>mul</c> 4 paid 500 × 4 = 2,000 in <c>crAmt</c> and its lines at face value.
/// </param>
/// <param name="Free">Whether this is a free spin: a free spin's Gong grants two more free spins where a paid spin's grants ten.</param>
public sealed record CungHyPhatTaiSpin(
    IReadOnlyList<short> Matrix, IReadOnlyList<PayLineWin> Wins, IReadOnlyList<int> Bar, int Multiplier, bool Free)
{
    /// <summary>How many free spins a Gong on <see cref="CungHyPhatTaiBar.FreeRound"/> gives a paid spin (Sprites/_3/Info_4.png: "10 lượt").</summary>
    public const int FreeSpinsGranted = 10;

    /// <summary>How many it gives a free spin, which retriggers instead of restarting (Sprites/_3/Info_4.png: "+2 lượt").</summary>
    public const int FreeSpinsRetriggered = 2;

    /// <summary>The reels whose stack carries the Gong, ascending: each collects the bar cell above it.</summary>
    public IReadOnlyList<int> GongReels
    {
        get
        {
            var reels = new List<int>(Reels);
            for (var reel = 0; reel < Reels; reel++)
            {
                for (var row = 0; row < Rows; row++)
                {
                    if (Matrix[(reel * Rows) + row] == Gong)
                    {
                        reels.Add(reel);
                        break;
                    }
                }
            }

            return reels;
        }
    }

    /// <summary>What the fifty lines pay, in coins.</summary>
    public long LineCoins => Wins.Sum(win => win.Coins);

    /// <summary>What the Gongs collect off the bar, in coins, the multiplier counted: the client's <c>crAmt</c>.</summary>
    public long CreditCoins
    {
        get
        {
            long coins = 0;
            foreach (var reel in GongReels)
            {
                coins += (long)CungHyPhatTaiBar.CreditsOf(Bar[reel]) * Multiplier;
            }

            return coins;
        }
    }

    /// <summary>What the spin pays, in coins, the pool of a pop NOT counted: the house pays this.</summary>
    public long WonCoins => LineCoins + CreditCoins;

    /// <summary>How many free spins the Gongs opened: ten each on a paid spin, two each on a free spin.</summary>
    public int FreeSpinsWon
    {
        get
        {
            var each = Free ? FreeSpinsRetriggered : FreeSpinsGranted;
            var spins = 0;
            foreach (var reel in GongReels)
            {
                if (Bar[reel] == CungHyPhatTaiBar.FreeRound)
                {
                    spins += each;
                }
            }

            return spins;
        }
    }

    /// <summary>How many spins of the jackpot wheel the Gongs won: the client's <c>bg</c>.</summary>
    public int WheelsWon
    {
        get
        {
            var wheels = 0;
            foreach (var reel in GongReels)
            {
                if (Bar[reel] == CungHyPhatTaiBar.Jackpot)
                {
                    wheels++;
                }
            }

            return wheels;
        }
    }

    /// <summary>Whether a Gong landed at all: the client's <c>feature</c>, which it sets to 1 for a spin that collected something.</summary>
    public bool Collected => GongReels.Count > 0;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && FreeSpinsWon == 0 && WheelsWon == 0;

    /// <summary>What these cells, this bar and this multiplier do. Pure: the same three always read the same.</summary>
    public static CungHyPhatTaiSpin Read(IReadOnlyList<short> matrix, IReadOnlyList<int> bar, int multiplier, bool free)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(bar);
        if (matrix.Count != CungHyPhatTaiSymbols.Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (bar.Count != CungHyPhatTaiBar.Cells)
        {
            throw new ArgumentException("A bonus bar of five cells.", nameof(bar));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(multiplier, 1);
        return new CungHyPhatTaiSpin([.. matrix], Table.Read(Folded(matrix)), [.. bar], multiplier, free);
    }

    /// <summary>The cells the spin lights up, ascending, each once: the lines it won.</summary>
    public IReadOnlyList<int> Lit() => Table.Lit(Wins);
}
