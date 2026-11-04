namespace Games.Slots.KimCuong;

/// <summary>
/// Kim Cương (gid 202, the client's TRUNGPS, bundle slot_kimcuong): three reels of three rows, twenty lines picked by the
/// player, paid per line (slot_kimcuong/data/sprites/main/lc_kc.png). The sample of its history popup holds the table to
/// account: stake 100, 20 lines, total 2,000, two lines paid, 80 won.
/// </summary>
public sealed class KimCuongMachine : ISlotMachine
{
    public const short Gid = 202;

    public const short Wild = 0;
    public const short Blue = 1;

    /// <summary>On the reels, and in no row of the table: it pays nothing (docs/THIET-KE-MINI-SLOT.md Q5).</summary>
    public const short Red = 2;

    public const short Orange = 3;
    public const short Green = 4;
    public const short Purple = 5;

    private const int ReelCount = 3;

    /// <summary>KimCuong_SlotMachineCmp.ts:162: each line's row on each reel.</summary>
    private static readonly int[][] TheLines =
    [
        [2, 2, 2], [1, 1, 1], [0, 0, 0], [2, 0, 2], [0, 2, 0], [2, 1, 2], [2, 1, 0], [0, 1, 2], [1, 0, 1], [1, 2, 1],
        [0, 1, 0], [2, 2, 1], [1, 1, 0], [1, 1, 2], [0, 0, 1], [1, 2, 2], [0, 1, 1], [2, 1, 1], [1, 0, 0], [2, 0, 1],
    ];

    /// <summary>The table of lc_kc.png, highest first; parts of ten thousand of the stake.</summary>
    private static readonly (short Symbol, int Count, int Rate)[] Pays =
    [
        (Blue, 3, 850_000),
        (Orange, 3, 200_000),
        (Green, 3, 70_000),
        (Purple, 3, 30_000),
        (Green, 2, 8_000),
        (Purple, 2, 4_000),
    ];

    /// <summary>One table for the three reels: the weights the owner approved (docs/THIET-KE-MINI-SLOT.md §3).</summary>
    public static readonly WeightedSymbols Reel = new((Wild, 1), (Blue, 1), (Red, 4), (Orange, 8), (Green, 40), (Purple, 50));

    private static readonly WeightedSymbols[] Reels = [Reel, Reel, Reel];

    public short GameId => Gid;

    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, TheLines.Length) ? stake * lines.Count : null;

    public IReadOnlyList<short> Draw(IRandomSource random) => LineGrid.Draw(Reels, random);

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(Reels, random);
        var line = TheLines[lines[random.NextBelow(lines.Count)]];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            symbols[line[reel] * ReelCount + reel] = Wild;
        }

        return symbols;
    }

    public bool Accepts(IReadOnlyList<short> symbols) => LineGrid.Accepts(Reels, symbols);

    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        var wins = new List<LineWin>();
        long won = 0;
        var popped = false;
        foreach (var id in lines.Order())
        {
            var line = TheLines[id];
            var a = LineGrid.Cell(symbols, ReelCount, 0, line[0]);
            var b = LineGrid.Cell(symbols, ReelCount, 1, line[1]);
            var c = LineGrid.Cell(symbols, ReelCount, 2, line[2]);
            if (a == Wild && b == Wild && c == Wild && !popped)
            {
                // One pop a spin; a further line of three Wilds reads as the best the Wilds stand for.
                popped = true;
                wins.Add(new LineWin(id, 0, Jackpot: true));
                continue;
            }

            var rate = BestRate(a, b, c);
            if (rate > 0)
            {
                var amount = PayRates.Pay(stake, rate);
                won += amount;
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        return new SpinOutcome(wins, won, popped);
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The grid as in <c>sbs</c>: the detail lays it as the machine did (seen on the real client, 2026-11-05).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    // The Wild stands for any symbol; a line takes the best row of the table it can read as. Two of a kind count from the left.
    private static int BestRate(short a, short b, short c)
    {
        foreach (var (symbol, count, rate) in Pays)
        {
            if (Stands(a, symbol) && Stands(b, symbol) && (count == 2 || Stands(c, symbol)))
            {
                return rate;
            }
        }

        return 0;
    }

    private static bool Stands(short cell, short symbol) => cell == symbol || cell == Wild;
}
