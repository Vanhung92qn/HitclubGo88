namespace Games.Slots.KimCuong.AnyTwo;

/// <summary>
/// Kim Cương as the Hitclub and Go88 clients play it (docs/cong/SO-LUAT-NHOM-A.md, Kim Cương): three reels of three rows,
/// the twenty lines of <see cref="KimCuongLines"/> picked by the player, paid per line (Help/luatCHoiKimCuong.png). It differs
/// from the Sunwin machine in three ways. It has a Coin, which is its top three of a kind. Every symbol pays three of a kind.
/// A pair of Purple or Red pays on any two of a line's three cells, not only from the left: the help reads
/// Purple–Wild–Red as Red Red plus Purple Purple, "positions may change", which only a count of the line's cells makes true
/// in all six orders. The owner approved that reading on 2026-12-13 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §1, A1).
/// </summary>
/// <param name="gameId">
/// The canonical id this version runs under, as <see cref="SlotMachines"/> gives it (<see cref="SlotMachines.KimCuongAnyTwoGid"/>),
/// never a gid a client sends: the wire of each portal maps its client's gid to it.
/// </param>
public sealed class KimCuongAnyTwoMachine(short gameId) : ISlotMachine
{
    /// <summary>The client's codes (kimcuong.plist frames icDiamondWild and icDiamond1..5; KimCuongController.ts:248-252 shows 0 as Wild).</summary>
    public const short Wild = 0;
    public const short Coin = 1;
    public const short Blue = 2;
    public const short Green = 3;
    public const short Purple = 4;
    public const short Red = 5;

    private const int ReelCount = 3;

    /// <summary>Three of a kind, highest first; parts of ten thousand of the stake (luatCHoiKimCuong.png). Three Wilds pop the jackpot.</summary>
    private static readonly (short Symbol, int Rate)[] Threes =
    [
        (Coin, 850_000),
        (Blue, 400_000),
        (Green, 200_000),
        (Purple, 80_000),
        (Red, 30_000),
    ];

    /// <summary>Two of a kind, on any two cells of a line; a line without three of a kind pays every pair it holds.</summary>
    private static readonly (short Symbol, int Rate)[] Twos =
    [
        (Purple, 8_000),
        (Red, 4_000),
    ];

    /// <summary>
    /// One table for the three reels, approved by the owner on 2026-12-13 (THIET-KE-SOCKET-MINI.md §1, A2): 91.99824% back on a
    /// line without the jackpot, exactly, and three Wilds once in a million lines (KimCuongAnyTwoRtpTests).
    /// </summary>
    public static readonly WeightedSymbols Reel = new((Wild, 1), (Coin, 1), (Blue, 8), (Green, 18), (Purple, 21), (Red, 51));

    private static readonly WeightedSymbols[] Reels = [Reel, Reel, Reel];

    public short GameId { get; } = gameId;

    /// <summary>KimCuongController.ts:53 <c>betArray</c>.</summary>
    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => KimCuongLines.Rows;

    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, KimCuongLines.Rows.Length) ? stake * lines.Count : null;

    public IReadOnlyList<short> Draw(IRandomSource random) => LineGrid.Draw(Reels, random);

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(Reels, random);
        var line = KimCuongLines.Rows[lines[random.NextBelow(lines.Count)]];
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
            var line = KimCuongLines.Rows[id];
            short[] cells =
            [
                LineGrid.Cell(symbols, ReelCount, 0, line[0]),
                LineGrid.Cell(symbols, ReelCount, 1, line[1]),
                LineGrid.Cell(symbols, ReelCount, 2, line[2]),
            ];
            if (!popped && cells.All(cell => cell == Wild))
            {
                // One pop a spin; a further line of three Wilds reads as the best three the Wilds stand for.
                popped = true;
                wins.Add(new LineWin(id, 0, Jackpot: true));
                continue;
            }

            var rate = Rate(cells);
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

    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    // The Wild stands for any symbol. Three of a kind pays its row alone (Coin–Wild–Wild is 85, not 85 and two pairs);
    // otherwise each pair symbol that two of the cells read as pays, the one Wild counting for both.
    private static int Rate(short[] cells)
    {
        foreach (var (symbol, rate) in Threes)
        {
            if (Reads(cells, symbol) == 3)
            {
                return rate;
            }
        }

        var sum = 0;
        foreach (var (symbol, rate) in Twos)
        {
            sum += Reads(cells, symbol) >= 2 ? rate : 0;
        }

        return sum;
    }

    private static int Reads(short[] cells, short symbol) => cells.Count(cell => cell == symbol || cell == Wild);
}
