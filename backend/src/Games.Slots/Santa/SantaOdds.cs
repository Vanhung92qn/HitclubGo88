namespace Games.Slots.Santa;

/// <summary>
/// Santa's odds, as data (docs/THIET-KE-SLOT-CC30-CASCADE.md SA1–SA9, C9): what each reel draws in the paid game and in the free game — the
/// Wild never on reel 1, the Scatter only on reels 1, 3, 5 —, the Elf's multipliers, Santa's gifts and their worth in coins (a total bet is 20
/// coins), the sleigh of the free game and its red-nosed reindeer, the price of the bought free game, the soft cap of a spin's tumbles.
/// The client knows none of them.
/// </summary>
/// <param name="Paid">Each reel's cells in the paid game, reel 1 first.</param>
/// <param name="Free">Each reel's cells in the free game.</param>
/// <param name="ElfTimes">An Elf's multiplier, 1 to 5 (SA5).</param>
/// <param name="Gifts">What a gift cell is: gold coin, reindeer that pays, reindeer that multiplies (SA8).</param>
/// <param name="CoinCoins">A gold coin's coins: 0.1 to 8 total bets.</param>
/// <param name="ReindeerCoins">A paying reindeer's coins: up to 12 total bets.</param>
/// <param name="ReindeerTimes">A multiplying reindeer's multiplier, 2 to 5.</param>
/// <param name="SleighPpm">A free spin's chance, in parts of a million, that the sleigh drops Santas on it (SA9).</param>
/// <param name="SleighSantas">How many Santas the sleigh drops, each on a reel of its own.</param>
/// <param name="JackpotPpm">A sleigh spin's chance, in parts of a million, that one of its gifts is the red-nosed reindeer: the GRAND (SA9).</param>
/// <param name="BuyTimes">The bought free game's price, in total bets (SA1).</param>
/// <param name="StepCap">The tumbles of one spin from which the new cells are drawn again until nothing goes (C9).</param>
/// <param name="Tries">How many draws a steered or capped cell or grid tries before it takes the last.</param>
public sealed record SantaOdds(
    IReadOnlyList<WeightedSymbols> Paid,
    IReadOnlyList<WeightedSymbols> Free,
    WeightedSymbols ElfTimes,
    WeightedSymbols Gifts,
    WeightedSymbols CoinCoins,
    WeightedSymbols ReindeerCoins,
    WeightedSymbols ReindeerTimes,
    int SleighPpm,
    WeightedSymbols SleighSantas,
    int JackpotPpm,
    int BuyTimes,
    int StepCap,
    int Tries)
{
    /// <summary>The approved odds (step B): docs/THIET-KE-SLOT-CC30-CASCADE.md §8.1.</summary>
    public static SantaOdds Approved { get; } = new(
        Reels(wild: 19, scatter: 26, santa: 1, elf: 3),
        Reels(wild: 32, scatter: 20, santa: 9, elf: 8),
        new WeightedSymbols((1, 40), (2, 30), (3, 15), (4, 10), (5, 5)),
        new WeightedSymbols((SantaSymbols.Coin, 70), (SantaSymbols.Reindeer, 20), (SantaSymbols.Multiplier, 10)),
        new WeightedSymbols((2, 30), (4, 25), (6, 15), (10, 12), (20, 8), (40, 5), (80, 3), (160, 2)),
        new WeightedSymbols((20, 30), (40, 25), (60, 15), (100, 12), (160, 8), (200, 6), (240, 4)),
        new WeightedSymbols((2, 50), (3, 30), (4, 12), (5, 8)),
        SleighPpm: 60_000,
        new WeightedSymbols((2, 50), (3, 35), (4, 15)),
        JackpotPpm: 20_000,
        BuyTimes: 100,
        StepCap: 50,
        Tries: 2_000);

    /// <summary>Five reels of one table: the paying symbols, the Wild on reels 2 to 5, the Scatter on reels 1, 3, 5, Santa and the Elf on all.</summary>
    public static IReadOnlyList<WeightedSymbols> Reels(int wild, int scatter, int santa, int elf, IReadOnlyList<int>? paying = null)
    {
        var weights = paying ?? [30, 40, 50, 60, 70, 90, 90, 110, 110, 110];
        return
        [
            .. Enumerable.Range(0, SantaSymbols.Reels).Select(reel =>
            {
                var cells = SantaSymbols.Paying.Select((symbol, at) => (symbol, weights[at])).ToList();
                if (reel > 0)
                {
                    cells.Add((SantaSymbols.Wild, wild));
                }

                if (reel % 2 == 0)
                {
                    cells.Add((SantaSymbols.Scatter, scatter));
                }

                cells.Add((SantaSymbols.Santa, santa));
                cells.Add((SantaSymbols.Elf, elf));
                return new WeightedSymbols([.. cells]);
            }),
        ];
    }
}
