namespace Games.Slots.DragonBall;

/// <summary>
/// Dragon Ball (gid 219, bundle dragonball): five reels of three rows. The first three pay on 27 lines, every way across
/// them, all included in the stake; the middle row of the last two multiplies the lot
/// (dragonball/data/sprites/help-portrait/tut_{0,1,2}.png). The sample of its history popup: stake 500, 27 lines, total 500.
/// </summary>
public sealed class DragonBallMachine : ISlotMachine
{
    public const short Gid = 219;

    public const short Goku = 0;
    public const short Vegeta = 1;
    public const short Piccolo = 2;
    public const short Gohan = 3;
    public const short Times3 = 4;
    public const short Times5 = 5;
    public const short Times10 = 6;
    public const short Wild = 7;
    public const short Frieza = 8;

    private const int ReelCount = 5;
    private const int MultiplierRow = 1;

    /// <summary>tut_1.png; parts of ten thousand of the stake.</summary>
    private const int GokuRate = 100_000;

    /// <summary>
    /// The client's twenty (DragonBall_SlotMachineCmp.ts:161) under the ids it knows, then the seven ways they leave out.
    /// The client takes them from this server (1300's <c>ls</c>, DragonBallGameView.ts:293-300).
    /// </summary>
    private static readonly int[][] TheLines =
    [
        [2, 2, 2], [1, 1, 1], [0, 0, 0], [2, 0, 2], [0, 2, 0], [2, 1, 2], [2, 1, 0], [0, 1, 2], [1, 0, 1], [1, 2, 1],
        [0, 1, 0], [2, 2, 1], [1, 1, 0], [1, 1, 2], [0, 0, 1], [1, 2, 2], [0, 1, 1], [2, 1, 1], [1, 0, 0], [2, 0, 1],
        [2, 2, 0], [2, 0, 0], [1, 0, 2], [1, 2, 0], [0, 2, 2], [0, 2, 1], [0, 0, 2],
    ];

    /// <summary>The rows a Wild can stand in, highest first: it stands for all but Goku (tut_2.png).</summary>
    private static readonly (short Symbol, int Rate)[] WildPays =
    [
        (Vegeta, 10_000),
        (Piccolo, 3_500),
        (Gohan, 1_000),
    ];

    /// <summary>Reels 1–3: the weights the owner approved (docs/THIET-KE-MINI-SLOT.md §3).</summary>
    public static readonly WeightedSymbols PayReel = new((Goku, 2), (Vegeta, 2), (Piccolo, 4), (Gohan, 14), (Wild, 1), (Frieza, 8));

    /// <summary>
    /// Reels 4–5 hold only these: the multiplier reels of the help (tut_2.png) and of the approved design (docs/THIET-KE-MINI-SLOT.md §3).
    /// The client has the same set as <c>limited_random_symbols</c> (DragonBall_SlotMachineItemView.ts:56), but draws it only with
    /// <c>is_limit_random</c> on, which no prefab turns on: while spinning, any symbol shows on any reel.
    /// </summary>
    public static readonly WeightedSymbols MultiplierReel = new((Frieza, 60), (Times3, 10), (Times5, 4), (Times10, 1));

    private static readonly WeightedSymbols[] Reels = [PayReel, PayReel, PayReel, MultiplierReel, MultiplierReel];

    public short GameId => Gid;

    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    /// <summary>The stake alone: the 27 lines come with it, and all of them are always named.</summary>
    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, TheLines.Length) && lines.Count == TheLines.Length ? stake : null;

    public IReadOnlyList<short> Draw(IRandomSource random) => LineGrid.Draw(Reels, random);

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        var symbols = LineGrid.Draw(Reels, random);
        var line = TheLines[random.NextBelow(TheLines.Length)];
        for (var reel = 0; reel < line.Length; reel++)
        {
            symbols[line[reel] * ReelCount + reel] = Goku;
        }

        symbols[MultiplierRow * ReelCount + 3] = Times10;
        symbols[MultiplierRow * ReelCount + 4] = Times10;
        return symbols;
    }

    public bool Accepts(IReadOnlyList<short> symbols) => LineGrid.Accepts(Reels, symbols);

    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        var fourth = LineGrid.Cell(symbols, ReelCount, 3, MultiplierRow);
        var fifth = LineGrid.Cell(symbols, ReelCount, 4, MultiplierRow);
        var factor = Factor(fourth, fifth);
        var bothTens = fourth == Times10 && fifth == Times10;
        var wins = new List<LineWin>();
        long won = 0;
        var popped = false;
        foreach (var id in lines.Order())
        {
            var line = TheLines[id];
            var a = LineGrid.Cell(symbols, ReelCount, 0, line[0]);
            var b = LineGrid.Cell(symbols, ReelCount, 1, line[1]);
            var c = LineGrid.Cell(symbols, ReelCount, 2, line[2]);
            var threeGoku = a == Goku && b == Goku && c == Goku;
            if (threeGoku && bothTens && !popped)
            {
                popped = true;
                wins.Add(new LineWin(id, 0, Jackpot: true));
                continue;
            }

            var rate = threeGoku ? GokuRate : BestRate(a, b, c);
            if (rate > 0)
            {
                var amount = PayRates.Pay(stake, (long)rate * factor);
                won += amount;
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        return new SpinOutcome(wins, won, popped);
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>
    /// Reel by reel, bottom row first: the detail puts symbol n in <c>dragonBall_SlotMachineItemView[n]</c>
    /// (DragonBallBetHistoryDetail.ts:51-60), and the prefab orders those cells reel × 3 + row (read off the real client,
    /// 2026-11-05), while a spin's <c>sbs</c> runs row by row (DragonBall_SlotMachineCmp.ts:58). Sent as <c>sbs</c>, the detail
    /// showed another grid than the one the player saw.
    /// </summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        if (symbols.Count != LineGrid.Rows * ReelCount)
        {
            throw new ArgumentException($"A Dragon Ball grid has {LineGrid.Rows * ReelCount} symbols, not {symbols.Count}.", nameof(symbols));
        }

        var laid = new short[symbols.Count];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            for (var row = 0; row < LineGrid.Rows; row++)
            {
                laid[reel * LineGrid.Rows + row] = LineGrid.Cell(symbols, ReelCount, reel, row);
            }
        }

        return laid;
    }

    /// <summary>
    /// The two multipliers of the middle row. "Hệ số nhân sẽ mất giá trị nếu Frieza đứng trước" (tut_2.png): Frieza on the
    /// fourth reel leaves nothing to multiply; on the fifth, the fourth still counts (docs/THIET-KE-MINI-SLOT.md Q5).
    /// </summary>
    public static int Factor(short fourth, short fifth)
    {
        if (fourth == Frieza)
        {
            return 1;
        }

        return Multiplier(fourth) * (fifth == Frieza ? 1 : Multiplier(fifth));
    }

    private static int Multiplier(short symbol) => symbol switch
    {
        Times3 => 3,
        Times5 => 5,
        Times10 => 10,
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a multiplier."),
    };

    private static int BestRate(short a, short b, short c)
    {
        foreach (var (symbol, rate) in WildPays)
        {
            if (Stands(a, symbol) && Stands(b, symbol) && Stands(c, symbol))
            {
                return rate;
            }
        }

        return 0;
    }

    private static bool Stands(short cell, short symbol) => cell == symbol || cell == Wild;
}
