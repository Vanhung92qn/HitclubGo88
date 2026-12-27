using System.Globalization;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Ăn Khế Trả Vàng's return (docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md §4: 95 % with the jackpots, at every bet level), two
/// ways. Exactly: every cell is drawn on its own, so a symbol's ways over a run are a product of expected counts reel by reel —
/// less the same product counting the wild alone, because the family never pays a run the symbol itself does not show — times the
/// chance the next reel breaks the run. The free game is the same reckoning at each multiplier of the chosen bird's band, over as
/// many spins as the bird gives and the Scatters add. The jackpots are the chance of the mini game at the average of the four
/// seeds, plus what every paid spin feeds the pools. And by simulation of the real draws, each paid spin played out through
/// whatever it opens. AKTV_RTP_SPINS sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class AnKheTraVangRtpTests
{
    private const int DefaultSpins = 1_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("AKTV_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <summary>
    /// The return is the same at every bet level, and that is the point of the design: a pool's seed is so many coins of its own
    /// level, so the jackpots are worth the same share of the bet whatever a spin stakes.
    /// </summary>
    /// <param name="betId">The bet staked, from the cheapest to the dearest.</param>
    [Theory]
    [InlineData("10")]
    [InlineData("20")]
    [InlineData("30")]
    [InlineData("40")]
    [InlineData("50")]
    public void The_return_reckoned_exactly_is_the_approved_rate(string betId)
    {
        var bet = AnKheTraVangGame.Ladder.Of(betId)!.Value;
        var exact = Reckoning.Of(bet);
        Report(
            "Ăn Khế Trả Vàng exact, bet " + betId,
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P4}: lines {1:P4}, free game {2:P4} (1 in {3:N0} paid spins, worth {4:N2} × the bet), jackpots {5:P4} (the mini game 1 in {6:N0}), fed to the pools {7:P2}",
                exact.Total,
                exact.Lines,
                exact.FreePart,
                1 / exact.FreeRate,
                exact.FreeRound,
                exact.JackpotPart,
                1 / exact.MiniRate,
                exact.Contribution));

        // Pinned: a weight, a pay or a chance that moves shows up here before it shows up in the band.
        Assert.Equal(0.5415, exact.Lines, 4);
        Assert.Equal(0.2747, exact.FreePart, 4);
        Assert.Equal(0.1370, exact.JackpotPart, 4);
        Assert.Equal(0.9532, exact.Total, 4);

        // The band the lane was given: 95 %, the jackpots counted in, within half a point — at every level of the ladder.
        Assert.InRange(exact.Total, 0.945, 0.955);
        Assert.Equal(0.02, exact.Contribution, 10);
    }

    /// <summary>
    /// The three birds are worth the same: the player's choice is a choice of how, not of how much. The bands are the client's
    /// (9998_Info_2.png), so what makes them meet is how often the wild lands in the free game and how evenly the multiplier is
    /// drawn inside each band.
    /// </summary>
    [Fact]
    public void The_three_birds_are_worth_the_same_within_a_few_parts_in_a_hundred()
    {
        var worth = AnKheTraVangFreeOptions.All.Select(option => Reckoning.Option(option)).ToList();
        Report(
            "Ăn Khế Trả Vàng birds",
            string.Join(
                "; ",
                AnKheTraVangFreeOptions.All.Select((option, at) => string.Create(
                    CultureInfo.InvariantCulture,
                    $"option {option}: {worth[at]:N0} coins a trigger ({worth[at] / 25:N1} × the bet)"))));

        Assert.InRange(worth.Max() / worth.Min(), 1.0, 1.05);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var bet = AnKheTraVangGame.Ladder.Of("30")!.Value;
        double total = bet.TotalBet;
        var random = new Xoshiro(9_998_624);
        var spins = Spins;
        var lines = new Moments();
        var whole = new Moments();
        long freeTriggers = 0;
        long freeSpins = 0;
        long miniGames = 0;
        var pops = new Dictionary<JackpotTier, long>();
        double freeWon = 0;
        double jackpotWon = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = AnKheTraVangSpin.Draw(random);
            double plain = bet.Pay(spin.WonCoins);
            double free = 0;
            if (spin.OpensFreeGame)
            {
                freeTriggers++;
                var option = AnKheTraVangFreeOptions.All[random.NextBelow(AnKheTraVangFreeOptions.All.Count)];
                var (granted, multiplier) = AnKheTraVangFreeOptions.Draw(option, random)!.Value;
                for (var left = granted - 1; left >= 0;)
                {
                    var played = AnKheTraVangFreeSpin.Draw(random, multiplier, left);
                    freeSpins++;
                    free += bet.Pay(played.WonCoins);
                    left = played.Left - 1;
                }
            }

            if (spin.OpensMiniGame)
            {
                miniGames++;
                var picks = new List<short>();
                while (AnKheTraVangMiniGame.Won(picks) is null)
                {
                    picks.Add(AnKheTraVangMiniGame.Next(picks, random));
                }

                var tier = AnKheTraVangMiniGame.Won(picks)!.Value;
                pops[tier] = pops.GetValueOrDefault(tier) + 1;
                jackpotWon += AnKheTraVangGame.Pools.Seed(tier, bet) / total;
                Assert.InRange(picks.Count, AnKheTraVangMiniGame.ForJackpot, AnKheTraVangMiniGame.MostPicks);
            }

            freeWon += free / total;
            lines.Add(plain / total);
            whole.Add((plain + free) / total);
        }

        var exact = Reckoning.Of(bet);
        Report(
            string.Create(CultureInfo.InvariantCulture, $"Ăn Khế Trả Vàng simulated, {spins:N0} paid spins"),
            string.Format(
                CultureInfo.InvariantCulture,
                "lines {0:P4} ± {1:P4} (exact {2:P4}); with the free game {3:P4} ± {4:P4} (exact {5:P4}); free {6:P4} (exact {7:P4}), 1 in {8:N0} (exact {9:N0}), {10:N2} spins a trigger; the mini game 1 in {11:N0} (exact {12:N0}), seeds won {13:P4} (exact {14:P4}); pops {15}",
                lines.Mean,
                lines.Deviation,
                exact.Lines,
                whole.Mean,
                whole.Deviation,
                exact.Lines + exact.FreePart,
                freeWon / spins,
                exact.FreePart,
                spins / (double)Math.Max(1, freeTriggers),
                1 / exact.FreeRate,
                freeSpins / (double)Math.Max(1, freeTriggers),
                spins / (double)Math.Max(1, miniGames),
                1 / exact.MiniRate,
                jackpotWon / spins,
                exact.JackpotPart - exact.Contribution,
                string.Join(", ", JackpotTiers.All.Select(tier => $"{JackpotTiers.Name(tier)} {pops.GetValueOrDefault(tier)}"))));

        // Five deviations: a seeded run does not wander, but a table, a reading or a draw that changed does.
        Assert.InRange(lines.Mean, exact.Lines - (5 * lines.Deviation) - 0.0002, exact.Lines + (5 * lines.Deviation) + 0.0002);
        Assert.InRange(
            whole.Mean,
            exact.Lines + exact.FreePart - (5 * whole.Deviation) - 0.002,
            exact.Lines + exact.FreePart + (5 * whole.Deviation) + 0.002);
        AssertRate(freeTriggers, spins, exact.FreeRate);
        AssertRate(miniGames, spins, exact.MiniRate);

        // Every jackpot is as likely as any other to be the one the board finishes on: the coins are drawn from what is left.
        foreach (var tier in JackpotTiers.All)
        {
            AssertRate(pops.GetValueOrDefault(tier), (int)miniGames, 1.0 / JackpotTiers.All.Count);
        }
    }

    private static void AssertRate(long count, int trials, double rate)
    {
        var expected = trials * rate;
        var deviation = Math.Sqrt(expected * (1 - rate));
        Assert.InRange(count, expected - (5 * deviation) - 2, expected + (5 * deviation) + 2);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(AnKheTraVangRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <param name="Lines">What the paid spins' ways return, as a share of the bet.</param>
    /// <param name="FreePart">What the free game returns over all paid spins.</param>
    /// <param name="FreeRound">What one free game returns, in bets.</param>
    /// <param name="FreeRate">The chance a paid spin opens the free game.</param>
    /// <param name="JackpotPart">The four seeds at the rate the mini game opens, plus what every paid spin feeds the pools.</param>
    /// <param name="MiniRate">The chance a paid spin opens the mini game.</param>
    /// <param name="Contribution">What a paid spin feeds the pools in all, as a share of the bet.</param>
    private readonly record struct Exact(
        double Lines, double FreePart, double FreeRound, double FreeRate, double JackpotPart, double MiniRate, double Contribution)
    {
        public double Total => Lines + FreePart + JackpotPart;
    }

    private static class Reckoning
    {
        /// <summary>What one spin costs, in coins (9998_Info_4.png).</summary>
        private const int Coins = 25;

        private static readonly double Scatter = (double)AnKheTraVangReels.ScatterOf / AnKheTraVangReels.SpecialIn;

        private static readonly double Bonus = (double)AnKheTraVangReels.BonusOf / AnKheTraVangReels.SpecialIn;

        private static readonly double FreeScatter = (double)AnKheTraVangReels.FreeScatterOf / AnKheTraVangReels.SpecialIn;

        public static Exact Of(CoinBet bet)
        {
            var freeRate = Math.Pow(Scatter, AnKheTraVangSpin.ScattersForFreeGame);
            var miniRate = Math.Pow(Bonus, AnKheTraVangSpin.BonusesForMiniGame);
            var contribution = JackpotTiers.All.Sum(tier => AnKheTraVangGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale;
            var seed = JackpotTiers.All.Average(tier => (double)AnKheTraVangGame.Pools.Seed(tier, bet)) / bet.TotalBet;
            var freeRound = AnKheTraVangFreeOptions.All.Average(Option) / Coins;
            return new Exact(
                Lines: Paid() / Coins,
                FreePart: freeRate * freeRound,
                FreeRound: freeRound,
                FreeRate: freeRate,
                JackpotPart: (miniRate * seed) + contribution,
                MiniRate: miniRate,
                Contribution: contribution);
        }

        /// <summary>What one free game of this bird returns, in coins: its spins, the Scatters' extra spins counted in, at the average of its band.</summary>
        public static double Option(int option)
        {
            var (spins, multipliers) = AnKheTraVangFreeOptions.Of(option)!.Value;
            var played = spins / (1 - (AnKheTraVangReels.SpecialReels.Count * FreeScatter * AnKheTraVangFreeSpin.SpinsPerScatter));
            return played * multipliers.Average(Free);
        }

        /// <summary>What a paid spin's ways pay, in coins.</summary>
        private static double Paid() => Ways(
            wild: (double)AnKheTraVangReels.PhoenixWeight / AnKheTraVangReels.PaidCells.Total,
            multiplier: 1,
            middle: [(Scatter, Rows - 1), (Bonus, Rows - 1), (1 - Scatter - Bonus, Rows)]);

        /// <summary>What one free spin's ways pay at this multiplier, in coins.</summary>
        private static double Free(int multiplier) => Ways(
            wild: (double)AnKheTraVangReels.FreePhoenixWeight / AnKheTraVangReels.FreeCells.Total,
            multiplier: multiplier,
            middle: [(FreeScatter, Rows - 1), (1 - FreeScatter, Rows)]);

        /// <summary>
        /// What the ways pay over one spin, in coins: symbol by symbol, run by run. <paramref name="middle"/> says how many cells
        /// reels 2, 3 and 4 leave to the paying symbols and the wild, and how often — a reel that takes a special leaves one fewer.
        /// </summary>
        private static double Ways(double wild, int multiplier, (double Chance, int Cells)[] middle)
        {
            var coins = 0.0;
            double paying = AnKheTraVangReels.Paying.Total;
            foreach (var (symbol, weight) in AnKheTraVangReels.Paying.Weights)
            {
                // The share of a cell that may hold the wild, and of a cell of reel 1, which may not.
                var share = (1 - wild) * (weight / paying);
                var bare = weight / paying;
                var reels = new (double Count, double Blank, double WildOnly)[Reels];
                reels[0] = (Rows * bare, Math.Pow(1 - bare, Rows), 0);
                var inner = Reel(share, wild, multiplier, middle);
                reels[1] = inner;
                reels[2] = inner;
                reels[3] = inner;
                reels[4] = Reel(share, wild, multiplier, [(1, Rows)]);
                for (var run = 3; run <= Reels; run++)
                {
                    var count = 1.0;
                    var wildOnly = 1.0;
                    for (var reel = 0; reel < run; reel++)
                    {
                        count *= reels[reel].Count;
                        wildOnly *= reels[reel].WildOnly;
                    }

                    var breaks = run < Reels ? reels[run].Blank : 1;
                    coins += Table.PayOf(symbol, run) * (count - wildOnly) * breaks;
                }
            }

            return coins;
        }

        /// <summary>
        /// One reel for one symbol: how many of it the reel is expected to show (a wild cell counting for the multiplier), how often
        /// it shows neither it nor a wild, and how many it shows when it shows no cell of the symbol itself — the runs carried by
        /// wilds alone, which the family does not pay.
        /// </summary>
        private static (double Count, double Blank, double WildOnly) Reel(double share, double wild, int multiplier, (double Chance, int Cells)[] mix)
        {
            var count = 0.0;
            var blank = 0.0;
            var wildOnly = 0.0;
            foreach (var (chance, cells) in mix)
            {
                count += chance * cells * (share + (multiplier * wild));
                blank += chance * Math.Pow(1 - share - wild, cells);
                wildOnly += chance * multiplier * cells * wild * Math.Pow(1 - share, cells - 1);
            }

            return (count, blank, wildOnly);
        }
    }

    private sealed class Moments
    {
        private double _sum;
        private double _squares;
        private long _count;

        public double Mean => _sum / _count;

        /// <summary>The deviation of the mean.</summary>
        public double Deviation => Math.Sqrt(Math.Max(0, (_squares / _count) - (Mean * Mean)) / _count);

        public void Add(double value)
        {
            _sum += value;
            _squares += value * value;
            _count++;
        }
    }
}
