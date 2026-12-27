using static Games.Slots.MeoTaiLoc.MeoTaiLocGrid;

namespace Games.Slots.MeoTaiLoc;

/// <summary>
/// Mèo Tài Lộc as the Hitclub and Go88 clients play it (docs/cong/go88/HOP-DONG-SLOT-LON.md §6, gid 224 on their wire): thirty cells
/// that pay by count and tumble, the Scatter paying and awarding ten free spins, four Jackpots popping the pool. Its pay table is
/// the help page's four images (bundle _atlas/popupFAQ.png, pages 1-4), read against the TOTAL bet; its weights are ours, chosen
/// for the return the lead set (2026-12-27). It has no line, no X2 and no bonus round. The version runs under the canonical id the
/// lead registered: the gid is the caller's.
/// </summary>
public sealed class MeoTaiLocMachine(short gameId) : ISlotMachine
{
    /// <summary>
    /// Help page 2, parts of ten thousand of the TOTAL bet, for 8, 9, 10, 11 and 12 cells or more. The Scatter's own row is
    /// <see cref="ScatterRates"/>; the Jackpot pays the pool, not a rate.
    /// </summary>
    public static readonly IReadOnlyDictionary<short, int[]> Rates = new Dictionary<short, int[]>
    {
        [Gem] = [200_000, 200_000, 500_000, 500_000, 1_000_000],
        [Blossom] = [50_000, 50_000, 200_000, 200_000, 500_000],
        [Fan] = [40_000, 40_000, 100_000, 100_000, 300_000],
        [Lantern] = [30_000, 30_000, 40_000, 40_000, 240_000],
        [Firecracker] = [20_000, 20_000, 30_000, 30_000, 200_000],
        [Ace] = [16_000, 16_000, 24_000, 24_000, 160_000],
        [King] = [10_000, 10_000, 20_000, 20_000, 100_000],
        [Queen] = [8_000, 8_000, 18_000, 18_000, 80_000],
        [Jack] = [5_000, 5_000, 15_000, 15_000, 40_000],
    };

    /// <summary>Help page 2, the Scatter's row: four cells ×6, five ×10, six or more ×200 of the total bet.</summary>
    public static readonly int[] ScatterRates = [60_000, 100_000, 2_000_000];

    public static readonly MeoTaiLocPays Pays = new(Rates, ScatterRates);

    /// <summary>
    /// One table for every cell: a tumble has no reel. Ours, no client's — the help pages print the pay table and no chance at all
    /// (HOP-DONG-SLOT-LON.md §6.8). Measured by <c>MeoTaiLocRtpTests</c>.
    /// </summary>
    public static readonly WeightedSymbols Cells = new(
        (Jackpot, 7),
        (Scatter, 21),
        (Gem, 55),
        (Blossom, 66),
        (Fan, 80),
        (Lantern, 96),
        (Firecracker, 116),
        (Ace, 142),
        (King, 173),
        (Queen, 209),
        (Jack, 251));

    /// <summary>
    /// What a free spin may be paid at: ×2, ×3 or ×4 (help page 3, "mỗi vòng quay miễn phí có cơ hội nhân tổng thắng lên X2 - X3 -
    /// X4"). A paid spin is always ×1. Weighted so the bigger the multiplier the rarer it is.
    /// </summary>
    public static readonly WeightedSymbols FreeMultipliers = new((2, 50), (3, 35), (4, 15));

    /// <summary>
    /// How deep one tumble may run. The help page lets it run forever ("Tumble có khả năng diễn ra vô tận"), but the draw is kept
    /// whole in one row and one frame, so the family draws again rather than grow without bound. Sixteen is far past what the
    /// weights ever reach: over 5,000,000 paid spins the deepest tumble ran twelve tiers, and only one spin in all of them went
    /// that deep (MeoTaiLocRtpTests), so nothing is ever drawn again and the ceiling never bends the return.
    /// </summary>
    public const int MaxTiers = 16;

    public short GameId => gameId;

    public IReadOnlyList<long> Stakes => MeoTaiLocGrid.Stakes;

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLine;

    public bool HasFreeSpins => true;

    public long? TotalBet(long stake, IReadOnlyList<int> lines) => MeoTaiLocGrid.TotalBet(stake, lines);

    public IReadOnlyList<short> Draw(IRandomSource random) => Draw(random, free: false);

    /// <summary>A paid spin is drawn at ×1; a free one draws its multiplier with it, so the spin's row alone says what it paid at.</summary>
    public IReadOnlyList<short> Draw(IRandomSource random, bool free)
    {
        ArgumentNullException.ThrowIfNull(random);
        var multiplier = free ? FreeMultipliers.Draw(random) : (short)1;
        return MeoTaiLocTumble.Draw(random, Cells, Pays, MaxTiers, multiplier);
    }

    /// <summary>
    /// A draw that pops: a plain grid with four Jackpots laid on it before it tumbles. Drawing again until four came up on their
    /// own would take tens of thousands of draws, and a Jackpot is never cleared, so the spin is the same either way. The lines
    /// named are no part of it, for the family has none.
    /// </summary>
    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        return MeoTaiLocTumble.Draw(random, Cells, Pays, MaxTiers, multiplier: 1, jackpots: SpecialCount);
    }

    public bool Accepts(IReadOnlyList<short> symbols) =>
        MeoTaiLocTumble.TryRead(symbols, MeoTaiLocGrid.TotalBet(Stakes[0], [0])!.Value, Pays, MaxTiers, out _, out _);

    /// <summary>
    /// An operator lays the opening grid alone: thirty cells, each a symbol of the family. What falls after it is no operator's
    /// to write — every refill must match exactly what its tier cleared — so the admin page lays one grid and the tumble is
    /// drawn when the spin comes (<see cref="Complete"/>). A whole draw is taken as well, which is what the admin's own tests and
    /// a spin laid again from the history hand over.
    /// </summary>
    public bool AcceptsOrder(IReadOnlyList<short> laid)
    {
        ArgumentNullException.ThrowIfNull(laid);
        return laid.Count == MeoTaiLocGrid.Cells ? laid.All(MeoTaiLocGrid.IsSymbol) : Accepts(laid);
    }

    /// <summary>
    /// The grid an operator laid, tumbled to rest: what it clears and what pays is the laid grid's own, and the cells that fall
    /// in are drawn as any spin's. A free spin draws its multiplier here too, so a forced free spin reads back like a drawn one.
    /// A draw that is whole already is left as it is.
    /// </summary>
    public IReadOnlyList<short> Complete(IRandomSource random, IReadOnlyList<short> laid, bool free)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(laid);
        if (laid.Count != MeoTaiLocGrid.Cells)
        {
            return laid;
        }

        var multiplier = free ? FreeMultipliers.Draw(random) : (short)1;
        return MeoTaiLocTumble.Draw(random, Cells, Pays, MaxTiers, multiplier, opening: laid);
    }

    /// <summary>
    /// What a draw pays at this stake: every tier of the tumble and the Scatters it collected, the free spin's multiplier already in
    /// them; four Jackpots pop. The lines named must be the one the client sends.
    /// </summary>
    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        var read = Read(symbols, stake, lines);
        var wins = new List<LineWin>();
        foreach (var tier in read.Tiers)
        {
            foreach (var win in tier)
            {
                wins.Add(new LineWin(win.Symbol, win.Amount, Jackpot: false));
            }
        }

        if (read.ScatterPay > 0)
        {
            wins.Add(new LineWin(Scatter, read.ScatterPay, Jackpot: false));
        }

        if (read.Pops)
        {
            wins.Add(new LineWin(MeoTaiLocGrid.Jackpot, 0, Jackpot: true));
        }

        return new SpinOutcome(wins, read.Won, read.Pops)
        {
            FreeSpins = read.AwardsFreeSpins ? FreeSpinsAwarded : 0,
        };
    }

    /// <summary>The spin read whole: what the wire, the history and the admin all read it by, so none of them reads it its own way.</summary>
    public MeoTaiLocRead Read(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int>? lines = null)
    {
        var totalBet = MeoTaiLocGrid.TotalBet(stake, lines ?? [0])
            ?? throw new ArgumentException($"Stake {stake} on {(lines is null ? "the one line" : string.Join(',', lines))} is no bet of game {GameId}.", nameof(stake));
        return MeoTaiLocTumble.Read(symbols, totalBet, Pays, MaxTiers);
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The draw as the history detail reads it: the client steps through the same grids it was sent (LSCView_SlotCandy.ts:47-75).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;
}
