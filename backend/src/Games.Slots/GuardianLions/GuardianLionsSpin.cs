using Games.Slots.Cc30;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.GuardianLions;

/// <summary>
/// One spin of Sư Tử Hộ Vệ — the paid spin, a respin of its chain, or a free spin — and everything it does
/// (Sprites/9775_Info_1.png … _Info_10.png of bundle ktek_slotv3_9775). Pure: these cells with these badges always read the same.
/// </summary>
/// <param name="Cells">The 48 cells, by reel, row 0 at the top: the client's <c>mx</c>. The wire always carries all eight rows; the player sees the bottom <paramref name="RowSize"/> of them.</param>
/// <param name="Plain">The same 48 cells before the lion on the right threw its Wilds: the client's <c>mx0</c>, the board it shows the reels stopping on. Equal to <paramref name="Cells"/> where the lion threw nothing.</param>
/// <param name="Blocks">How the reels were cut into blocks: the GigaBlox among them are the client's <c>rCgRl</c> and <c>gGbI</c>.</param>
/// <param name="Badges">The cells wearing the panel's multiplier, ascending: the client's <c>muliF</c>. Empty outside the free round.</param>
/// <param name="Wins">The lines that paid, in line order, each already multiplied: the client's <c>pl</c>.</param>
/// <param name="RowSize">How many of the bottom rows the player sees: four on the paid spin, one more on each respin, all eight in the free round.</param>
/// <param name="Scatters">How many Scatters the player SEES; the ones above the window are not counted.</param>
/// <param name="Multiplier">The panel's multiplier at this spin: 1 outside the free round. The client's <c>mul</c>.</param>
/// <param name="Free">Whether this is a free spin.</param>
public sealed record GuardianLionsSpin(
    IReadOnlyList<short> Cells,
    IReadOnlyList<short> Plain,
    IReadOnlyList<GuardianLionsBlock> Blocks,
    IReadOnlyList<int> Badges,
    IReadOnlyList<PayLineWin> Wins,
    int RowSize,
    int Scatters,
    int Multiplier,
    bool Free)
{
    /// <summary>Five Scatters in the window open the free round (Info_4.png, "5+ Scatter").</summary>
    public const int ScattersForFreeGame = 5;

    /// <summary>The Scatters the lion on the left holds when it pours the GRAND out (Info_6.png, the bar's last step).</summary>
    public const int ScattersForJackpot = 20;

    /// <summary>
    /// The steps of the free round's bar and the multiplier each step gives (Info_6.png, and ProgressBarFree9775.ts:12
    /// <c>[0, 2, 6, 12, 20]</c>): under 2 Scatters ×2, under 6 ×3, under 12 ×5, from 12 ×10.
    /// </summary>
    public static readonly IReadOnlyList<(int From, int Multiplier)> Panel = [(0, 2), (2, 3), (6, 5), (12, 10)];

    /// <summary>What this spin pays in coins, the panel's multiplier already in it: the client's <c>wa</c>.</summary>
    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>A spin that paid: in the paid chain it buys one more respin on a taller board (Info_8.png).</summary>
    public bool Pays => Wins.Count > 0;

    /// <summary>The board is as tall as it goes, so no respin can grow it further (NormalGameDirectorModule9775.ts:138, <c>Math.min(s, 4)</c>).</summary>
    public bool BoardIsFull => RowSize >= TallBoard;

    /// <summary>Whether this spin of the paid chain earns one more respin.</summary>
    public bool EarnsRespin => !Free && Pays && !BoardIsFull;

    /// <summary>Pays nothing and shows no Scatter: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && Scatters == 0;

    /// <summary>The panel's multiplier when the lion on the left holds this many Scatters.</summary>
    public static int MultiplierAt(int collected)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(collected);
        var multiplier = Panel[0].Multiplier;
        foreach (var (from, at) in Panel)
        {
            if (collected >= from)
            {
                multiplier = at;
            }
        }

        return multiplier;
    }

    /// <summary>
    /// What these cells do. A line pays what its run is worth, times the panel's multiplier where a badge lies ON THE RUN — a
    /// badge further along the line changes nothing, which is what the recorded frames show (every one of the 26 reproduces to
    /// the coin, <c>GuardianLionsRecordedTests</c>).
    /// </summary>
    /// <param name="cells">The 48 cells, by reel.</param>
    /// <param name="plain">The same cells before the lion threw its Wilds; null where it threw none.</param>
    /// <param name="blocks">How the reels were cut; it must cover every cell exactly once.</param>
    /// <param name="badges">The cells wearing the multiplier; empty outside the free round.</param>
    /// <param name="rowSize">How many of the bottom rows the player sees.</param>
    /// <param name="multiplier">The panel's multiplier; 1 outside the free round.</param>
    /// <param name="free">Whether this is a free spin.</param>
    public static GuardianLionsSpin Read(
        IReadOnlyList<short> cells,
        IReadOnlyList<GuardianLionsBlock> blocks,
        IReadOnlyList<int> badges,
        int rowSize,
        int multiplier,
        bool free,
        IReadOnlyList<short>? plain = null)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(badges);
        ArgumentOutOfRangeException.ThrowIfLessThan(multiplier, 1);
        if (cells.Count != GuardianLionsSymbols.Cells)
        {
            throw new ArgumentException("Six reels of eight.", nameof(cells));
        }

        if (!free && (badges.Count > 0 || multiplier != 1))
        {
            throw new ArgumentException("Only a free spin wears the panel's multiplier.", nameof(badges));
        }

        var table = LinesOf(rowSize);
        var badged = new HashSet<int>(badges);
        var read = table.Read([.. cells]);
        var wins = new PayLineWin[read.Count];
        for (var at = 0; at < read.Count; at++)
        {
            var win = read[at];
            var on = false;
            foreach (var cell in table.Lit(win))
            {
                on |= badged.Contains(cell);
            }

            wins[at] = on ? win with { Coins = checked(win.Coins * multiplier) } : win;
        }

        return new GuardianLionsSpin(
            [.. cells], [.. plain ?? cells], [.. blocks], [.. badges], wins, rowSize, SeenScatters(cells, rowSize), multiplier, free);
    }

    /// <summary>A drawn spin of the paid chain: the board of <paramref name="rowSize"/> rows, no badges and no multiplier.</summary>
    public static GuardianLionsSpin Draw(IRandomSource random, int rowSize, bool scatters = false, bool blank = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var blocks = GuardianLionsReels.DrawBlocks(random);
        var (plain, cells) = GuardianLionsReels.Fill(blocks, rowSize, free: false, random, scatters, blank);
        return Read(cells, blocks, [], rowSize, 1, free: false, plain);
    }

    /// <summary>
    /// A drawn free spin: the whole board, the panel's multiplier of the Scatters the lion already holds, and the badges of
    /// this spin. Once the lion holds <see cref="ScattersForJackpot"/> no Scatter is drawn any more — the GRAND has been poured
    /// and the round plays its remaining spins out (Info_6.png).
    /// </summary>
    public static GuardianLionsSpin DrawFree(IRandomSource random, int collected, bool scatters = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var blocks = GuardianLionsReels.DrawBlocks(random);
        var done = collected >= ScattersForJackpot;
        scatters &= !done;
        var (plain, cells) = GuardianLionsReels.Fill(blocks, TallBoard, free: true, random, scatters, noScatter: done);
        var badges = GuardianLionsReels.DrawBadges(blocks, random);
        return Read(cells, blocks, badges, TallBoard, MultiplierAt(checked(collected + SeenScatters(cells, TallBoard))), free: true, plain);
    }

    /// <summary>
    /// The paid spin a BOUGHT round opens on (<see cref="GuardianLionsGame.BoughtLevel"/>): an ordinary paid spin, drawn again
    /// until it shows the five Scatters that open the round. The round a purchase opens is then the round the game opens by
    /// itself - the same reels, the same board, the same draw - which is what its price is measured against. About one paid
    /// spin in seventy-two shows the five (GuardianLionsRtpTests), and the worst run of 100,000 purchases took 831 draws.
    /// </summary>
    public static GuardianLionsSpin DrawBought(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random, ShortBoard);
            if (spin.Scatters >= ScattersForFreeGame)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No paid spin of Sư Tử Hộ Vệ that shows {ScattersForFreeGame} Scatters in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>An operator's paid spin that opens the free round: Scatters wherever the draw allows them, until the window holds five.</summary>
    public static GuardianLionsSpin DrawFreeGame(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random, ShortBoard, scatters: true);
            if (spin.Scatters >= ScattersForFreeGame)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No paid spin of Sư Tử Hộ Vệ that shows {ScattersForFreeGame} Scatters in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>
    /// A free spin of a SILENT round (<see cref="GuardianLionsSession.Silent"/>): the whole board, paying nothing and showing
    /// no Scatter, so the round neither pays nor grows. It is drawn like any other free spin and then drawn again until it
    /// shows nothing, which is how an auto-lost spin of the paid chain is drawn (<see cref="DrawBlank"/>).
    /// </summary>
    public static GuardianLionsSpin DrawFreeBlank(IRandomSource random, int collected)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var blocks = GuardianLionsReels.DrawBlocks(random);
            var (plain, cells) = GuardianLionsReels.Fill(blocks, TallBoard, free: true, random, blank: true);
            var badges = GuardianLionsReels.DrawBadges(blocks, random);
            var spin = Read(cells, blocks, badges, TallBoard, MultiplierAt(collected), free: true, plain);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No free spin of Sư Tử Hộ Vệ that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>
    /// An operator's spin, and an auto-lose's, that pays nothing and shows no Scatter: the short board of a paid spin, or the
    /// taller board of a respin in a silent round (<see cref="GuardianLionsSession.Silent"/>).
    /// </summary>
    public static GuardianLionsSpin DrawBlank(IRandomSource random, int rowSize = ShortBoard)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Draw(random, rowSize, blank: true);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Sư Tử Hộ Vệ that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}
