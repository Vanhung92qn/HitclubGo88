using Games.Slots.Cc30;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Games.Slots.SonTinhThuyTinh;

/// <summary>
/// The mini game of Sơn Tinh Thuỷ Tinh (Sprites/info5.png, TutorialText9999b.json TEXT_BONUS_ITEMS "Chọn 3 rương lễ vật để dâng
/// lên"): fifteen chests, drawn and written down the moment it opens, of which the player opens three. Each chest pays what it
/// holds, in coins (T541/MiniGameWriter9999b.js getBonusWinAmount: <c>bet / 20 × sum</c>, and a spin stakes 20 coins, so a chest
/// of 100 pays 100 coins).
/// </summary>
public static class SonTinhThuyTinhMiniGame
{
    /// <summary>How many chests the board shows: five across and three down (Sprites/info5.png).</summary>
    public const int Boxes = 15;

    /// <summary>How many of them the player opens.</summary>
    public const int Picks = 3;

    /// <summary>What the fifteen chests hold, before they are shuffled (Config9999b.js:87-95: 100 × 8, 200 × 4, 400 × 3).</summary>
    public static readonly IReadOnlyList<int> Values =
        [.. Enumerable.Repeat(100, 8), .. Enumerable.Repeat(200, 4), .. Enumerable.Repeat(400, 3)];
}

/// <summary>
/// One spin of Sơn Tinh Thuỷ Tinh and what it does — a paid spin and a free spin read the same, because the reels are the same
/// (T537/Config9999b.js:70-83).
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top: <c>Matrix[(reel * Rows) + row]</c>.</param>
/// <param name="Wins">What the twenty lines won, by line number ascending, as the client's <c>payLines</c>.</param>
/// <param name="JackpotLine">
/// The line of five Wilds that pops the jackpot, 1-based, as the client's <c>payLineJackPot</c>; 0 for a spin that does not pop.
/// Where more than one line is all Wild, it is the lowest of them: in the recorded round, lines 2, 8 and 16 were all Wild and the
/// frame told line 2 alone.
/// </param>
public sealed record SonTinhThuyTinhSpin(IReadOnlyList<short> Matrix, IReadOnlyList<PayLineWin> Wins, int JackpotLine)
{
    /// <summary>Three Scatters anywhere open the free game (Sprites/info4.png).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>Three Bonuses anywhere open the mini game (Sprites/info5.png).</summary>
    public const int BonusesForMiniGame = 3;

    /// <summary>How many Scatters the grid shows.</summary>
    public int Scatters => Count(Matrix, Scatter);

    /// <summary>How many Bonuses the grid shows.</summary>
    public int Bonuses => Count(Matrix, Bonus);

    /// <summary>What the twenty lines pay, in coins.</summary>
    public long LineCoins => Wins.Sum(win => win.Coins);

    /// <summary>
    /// What the Scatters pay, in coins. It rides in <c>winAmount</c> and never in <c>payLines</c>: the client throws away any
    /// entry whose symbol is "A" (T537/DataStore9999b.js convertPayLine), and the recorded paid spin of three Scatters told
    /// <c>winAmount</c> 1,000,000 = 40 coins with no <c>payLines</c> at all.
    /// </summary>
    public long ScatterCoins => ScatterPay(Scatters);

    /// <summary>What the spin pays, in coins, the pool of a pop NOT counted: the house pays this.</summary>
    public long WonCoins => LineCoins + ScatterCoins;

    public bool OpensFreeGame => Scatters >= ScattersForFreeGame;

    /// <summary>How many free spins the Scatters open; 0 for fewer than three.</summary>
    public int FreeSpins => ScatterFreeSpins(Scatters);

    public bool OpensMiniGame => Bonuses >= BonusesForMiniGame;

    public bool PopsJackpot => JackpotLine > 0;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && !PopsJackpot && !OpensFreeGame && !OpensMiniGame;

    /// <summary>What these cells do. Pure: the same cells always read the same.</summary>
    public static SonTinhThuyTinhSpin Read(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        var cells = matrix.ToArray();
        return new SonTinhThuyTinhSpin(cells, Table.Read(cells), JackpotLineOf(cells));
    }

    /// <summary>
    /// The lowest line whose five cells are all Wild, 1-based; 0 for none. Five Wilds on one pay line pop the jackpot
    /// (TutorialText9999b.json TEXT_WIN_JACKPOT: "Nổ Hũ ngay khi xuất hiện 5 biểu tượng Wild trên cùng 1 dòng thắng"), and such
    /// a line pays nothing besides, because the Wild has no pay of its own.
    /// </summary>
    public static int JackpotLineOf(IReadOnlyList<short> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (var line = 1; line <= Table.Count; line++)
        {
            var rows = Table.Of(line);
            var whole = true;
            for (var reel = 0; reel < Reels && whole; reel++)
            {
                whole = cells[(reel * Rows) + rows[reel]] == Wild;
            }

            if (whole)
            {
                return line;
            }
        }

        return 0;
    }

    /// <summary>The plain draw.</summary>
    public static SonTinhThuyTinhSpin Draw(IRandomSource random) => Read(SonTinhThuyTinhReels.Draw(random));

    /// <summary>An operator's spin that pops the jackpot.</summary>
    public static SonTinhThuyTinhSpin DrawJackpot(IRandomSource random) => Read(SonTinhThuyTinhReels.DrawJackpot(random));

    /// <summary>An operator's spin that opens the free game.</summary>
    public static SonTinhThuyTinhSpin DrawFreeGame(IRandomSource random) => Read(SonTinhThuyTinhReels.DrawFreeGame(random));

    /// <summary>An operator's spin that opens the mini game.</summary>
    public static SonTinhThuyTinhSpin DrawMiniGame(IRandomSource random) => Read(SonTinhThuyTinhReels.DrawMiniGame(random));

    /// <summary>An operator's spin, and an auto-lose's, that pays nothing and opens nothing.</summary>
    public static SonTinhThuyTinhSpin DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Sơn Tinh Thuỷ Tinh that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>The cells the spin lights up, ascending, each once: the lines it won, and the line that popped.</summary>
    public IReadOnlyList<int> Lit()
    {
        var lit = new SortedSet<int>(Table.Lit(Wins));
        if (JackpotLine > 0)
        {
            var rows = Table.Of(JackpotLine);
            for (var reel = 0; reel < Reels; reel++)
            {
                lit.Add((reel * Rows) + rows[reel]);
            }
        }

        return [.. lit];
    }
}
