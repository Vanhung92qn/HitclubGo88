using Games.Slots.Cc30;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Games.Slots.SacXuanChoTet;

/// <summary>
/// What one board of Sắc Xuân Chợ Tết shows and pays (Info_4.png, Info_5.png, Info_1.png). Pure: the cells and the two
/// multipliers are the caller's, and the same board with the same multipliers always reads the same.
/// </summary>
/// <param name="Cells">
/// The rectangle of six reels of four the rules keep, row 0 at the top, <see cref="Cc30SlotGrid.NoCell"/> at the foot of a
/// reel shorter than four. The client is sent <see cref="SacXuanChoTetSymbols.Pack"/> of it.
/// </param>
/// <param name="Left">The runs that start on reel 1, in the pay table's order, as the client's <c>pl</c>.</param>
/// <param name="Right">The runs that start on reel 6, in the pay table's order, as the client's <c>rpl</c>.</param>
/// <param name="LeftMultiply">The snake's multiplier as this board leaves it, after absorbing the envelopes it shows (<c>lmul</c>).</param>
/// <param name="RightMultiply">The horse's multiplier as this board leaves it, after absorbing the pouches it shows (<c>rmul</c>).</param>
/// <param name="Destroyed">
/// The cells every win covers, ascending, which the next respin drops away (<c>rRe</c> is owed while this is not empty).
/// </param>
/// <param name="Scatters">How many Scatters the board shows.</param>
/// <param name="Jackpots">How many jackpot symbols the board shows; never above zero outside the free game.</param>
public sealed record SacXuanChoTetBoard(
    IReadOnlyList<short> Cells,
    IReadOnlyList<WayWin> Left,
    IReadOnlyList<WayWin> Right,
    int LeftMultiply,
    int RightMultiply,
    IReadOnlyList<int> Destroyed,
    int Scatters,
    int Jackpots)
{
    /// <summary>What the runs from the left pay before the multipliers, in coins: the client's <c>ltwa</c> in coins.</summary>
    public long LeftCoins => Left.Sum(win => win.Coins);

    /// <summary>What the runs from the right pay before the multipliers, in coins: the client's <c>rtwa</c> in coins.</summary>
    public long RightCoins => Right.Sum(win => win.Coins);

    /// <summary>
    /// 🔴 What the board's wins are multiplied by: the multiplier of each SIDE THAT WON, added
    /// (MultiplyResult9906.js:258-299 getMultiplyResultData, which adds <c>leftMultiply</c> only when
    /// <c>leftNormalGameWinAmountTotal</c> is not zero, and the same on the right). A board that wins on both sides is therefore
    /// multiplied by the two added — twice over at the smallest multiplier of all, and that is the version's own arithmetic, not
    /// a slip: the client refuses to play the multiplier effect unless <c>winAmount === normalWinAmount * totalMultiply</c>
    /// (MultiplyResult9906.js:75-84), and four of the recorded session's paying frames are exactly this sum
    /// (TutorialData9906.json v4 (800,000 + 800,000) × 12, v7 400,000 × 6, v12 (480,000 + 160,000) × 16, v13 200,000 × 8).
    /// </summary>
    public int Multiply => (LeftCoins > 0 ? LeftMultiply : 0) + (RightCoins > 0 ? RightMultiply : 0);

    /// <summary>What the board pays in coins: both sides added, times <see cref="Multiply"/>.</summary>
    public long WonCoins => checked((LeftCoins + RightCoins) * Multiply);

    /// <summary>Whether a respin is owed: a win took cells away, so what stood above them falls.</summary>
    public bool Cascades => Destroyed.Count > 0;

    /// <summary>Whether the board pops the GRAND: three jackpot symbols or more (Info_3.png; TutorialData9906.json v15).</summary>
    public bool Pops => Jackpots >= SacXuanChoTetPlay.JackpotSymbols;

    /// <summary>Pays nothing, opens nothing and pops nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && !Cascades && Scatters < SacXuanChoTetPlay.ScattersForFreeGame && !Pops;

    /// <summary>
    /// Reads a board that has already been drawn, with the multipliers the step carries INTO it already raised by what it shows
    /// (<see cref="SacXuanChoTetPlay.Raise"/>): the snake and the horse absorb before the win is paid, as the recorded session
    /// has it (TutorialData9906.json v3, where two envelopes and two pouches take a free game's 2 and 2 to 6 and 6, and v4,
    /// which shows neither and pays at those same 6 and 6).
    /// </summary>
    /// <param name="cells">The rectangle of six reels of four, <see cref="Cc30SlotGrid.NoCell"/> at the foot of a short reel.</param>
    /// <param name="leftMultiply">The snake's multiplier for this board, 1 or more.</param>
    /// <param name="rightMultiply">The horse's multiplier for this board, 1 or more.</param>
    public static SacXuanChoTetBoard Read(IReadOnlyList<short> cells, int leftMultiply, int rightMultiply)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != SacXuanChoTetSymbols.Cells)
        {
            throw new ArgumentException("Six reels of four, the cells a short reel does not have left empty.", nameof(cells));
        }

        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                var cell = cells[(reel * Rows) + row];
                if (Has(reel, row) == (cell == Cc30SlotGrid.NoCell))
                {
                    throw new ArgumentException("A cell the reel has holds a symbol, and one it does not have holds none.", nameof(cells));
                }
            }
        }

        if (leftMultiply < 1 || rightMultiply < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(leftMultiply), "A multiplier is 1 or more.");
        }

        var grid = cells.ToArray();
        var mirror = Mirror(cells);
        var left = Table.Read(grid, Rows, Wild);
        var right = Table.Read(mirror, Rows, Wild);

        var destroyed = new SortedSet<int>();
        foreach (var win in left)
        {
            foreach (var at in Table.Lit(grid, Rows, win, [new WildCount(Wild, 1)]))
            {
                destroyed.Add(at);
            }
        }

        foreach (var win in right)
        {
            foreach (var at in Table.Lit(mirror, Rows, win, [new WildCount(Wild, 1)]))
            {
                destroyed.Add(MirrorOf(at));
            }
        }

        return new SacXuanChoTetBoard(
            grid, left, right, leftMultiply, rightMultiply, [.. destroyed], Count(grid, Scatter), Count(grid, Jackpot));
    }
}

/// <summary>
/// The numbers of Sắc Xuân Chợ Tết that are rules and not odds: the two multipliers, the free game the Scatter opens, and the
/// jackpot the free game's three jackpot symbols pop (Info_1.png, Info_2.png, Info_3.png).
/// </summary>
public static class SacXuanChoTetPlay
{
    /// <summary>Three Scatters open the free game (Info_2.png; TutorialData9906.json v1, whose three "A" give <c>fg</c> 10).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>
    /// What three Scatters give. Four, five or six give the same: the client's rule page says only "Kích hoạt Vòng Quay Miễn
    /// Phí" with no ladder, and the recorded session's three give ten (lead, 2026-12-27).
    /// </summary>
    public const int FreeSpins = 10;

    /// <summary>What each Scatter inside the free game adds (Info_2.png, "Mỗi Scatter xuất hiện ở Vòng Quay Miễn Phí tăng 1 lượt quay").</summary>
    public const int FreeSpinsPerScatter = 1;

    /// <summary>
    /// How many jackpot symbols pop the GRAND. Three, as the recorded session's popping board shows exactly three
    /// (TutorialData9906.json v15, "JP" on reels 1, 3 and 6, <c>jp</c> "9906_7_GRAND;8.0001E8"); the rule page names no other
    /// count (lead, 2026-12-27).
    /// </summary>
    public const int JackpotSymbols = 3;

    /// <summary>The snake's and the horse's multiplier as a paid spin starts: one each, so a one-sided win pays its table flat.</summary>
    public const int NormalMultiply = 1;

    /// <summary>What one envelope, or one pouch, adds in the paid game (Config9906.js T546/MultiplyResult9906.js:43 defaultMul 1).</summary>
    public const int NormalStep = 1;

    /// <summary>The highest either side reaches in the paid game: ×5, so the two together reach the ×10 of Info_1.png (MultiplyResult9906.js:44 mulLimit 5).</summary>
    public const int NormalCap = 5;

    /// <summary>The free game's multiplier as it opens: ×2 each side (Info_2.png; MultiplyResult9906.js:47 defaultMul 2).</summary>
    public const int FreeMultiply = 2;

    /// <summary>What one envelope, or one pouch, adds in the free game (Info_2.png, "tăng thêm 2 và duy trì mãi").</summary>
    public const int FreeStep = 2;

    /// <summary>The highest either side reaches in the free game: ×20, so the two together reach the ×40 of Info_1.png (MultiplyResult9906.js:48 mulLimit 20).</summary>
    public const int FreeCap = 20;

    /// <summary>
    /// The multiplier a board leaves on one side, from what the side carried into it and how many of its own symbol the board
    /// shows.
    ///
    /// 🔴 The two games count differently. The free game's multiplier is kept for the whole free game — "duy trì mãi" — so it
    /// climbs from what was carried (TutorialData9906.json: 2 at v2, 6 at v3 after two envelopes and two pouches, still 6 at
    /// v4 to v10, which show neither, then 8 at v11 after one of each). The paid game's is the board's own: the client starts
    /// its count from <c>defaultMul</c> every step and only the free game reads <c>currentMulValues</c>
    /// (MultiplyResult9906.js:370-376), so what the paid game carried never enters.
    /// </summary>
    /// <param name="carried">What the side carried into this board; read only in the free game.</param>
    /// <param name="symbols">How many of that side's symbol the board shows: envelopes on the left, pouches on the right.</param>
    /// <param name="free">Whether this board belongs to the free game.</param>
    public static int Raise(int carried, int symbols, bool free)
    {
        if (carried < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(carried), carried, "A multiplier is 1 or more.");
        }

        if (symbols < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(symbols), symbols, "A board shows no fewer than no symbols.");
        }

        return free
            ? Math.Min(carried + (FreeStep * symbols), FreeCap)
            : Math.Min(NormalMultiply + (NormalStep * symbols), NormalCap);
    }

    /// <summary>What the free spins a count of Scatters opens; 0 for a count that opens none.</summary>
    public static int FreeSpinsOf(int scatters) => scatters >= ScattersForFreeGame ? FreeSpins : 0;
}
