using System.Globalization;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// Bí Ngô's return (docs/THIET-KE-SLOT-CC30-RESPIN.md R2: ~93.5% with the jackpot), by simulation of the real draws through the
/// game's own steps: each paid spin at one bet level under the moon the last one left, its respins and its free game played out.
/// Respins chain and hold Wilds, the moon is carried, the free game's Wilds stay and fill reels: no product over reels reckons it,
/// so the reckoning is the simulation, run long once (20,000,000 paid spins, BiNgoOdds.Approved) and short here. The GRAND counts at
/// its seed, plus the 1% every paid spin feeds it. BINGO_RTP_SPINS sets the paid spins; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class BiNgoRtpTests
{
    private const int DefaultSpins = 300_000;

    // The long run of the approved odds (2026-11-19, 20,000,000 paid spins, seed 429): what a shorter run must not stray from.
    private const double Total = 0.9299;
    private const double PaidLines = 0.1413;
    private const double Respins = 0.4567;
    private const double FreeGames = 0.3069;
    private const double ChainEvery = 9.2;
    private const double FreeEvery = 123;
    private const double SpinsAFreeGame = 8.37;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("BINGO_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var game = new BiNgoGame();
        var random = new Xoshiro(429);
        var bet = BiNgoGame.Ladder.Of("10")!.Value;
        var spins = Spins;
        var all = new Moments();
        var paid = new Moments();
        double respins = 0;
        double free = 0;
        long chains = 0;
        long chained = 0;
        long games = 0;
        long freeSpins = 0;
        long grands = 0;
        var moon = 0;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, Carries(moon), Cc30SlotLevers.None, random);
            moon = MoonAfter(step, moon);
            double won = step.Won / (double)bet.Coin;
            paid.Add(won / bet.Coins);
            var chain = 0;
            var opened = false;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                moon = MoonAfter(step, moon);
                var coins = step.Won / (double)bet.Coin;
                won += coins;
                if (next == PlayCommand.Respin)
                {
                    respins += coins;
                    chain++;
                }
                else
                {
                    free += coins;
                    freeSpins++;
                    opened = true;
                }

                grands += step.Pop is null ? 0 : 1;
            }

            chains += chain > 0 ? 1 : 0;
            chained += chain;
            games += opened ? 1 : 0;
            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (grands * (double)BiNgoGame.Pools.SeedCoins(JackpotTier.Grand) / bets) + (BiNgoGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        var total = all.Mean + jackpot;
        Report(
            $"BiNgo simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P2} ± {1:P2} with the jackpot: paid lines {2:P2}, respins {3:P2} (a chain 1 in {4:N1}, {5:N2} respins), free game {6:P2} (1 in {7:N0}, {8:N2} spins), GRAND {9:P2} ({10} pops)",
                total,
                all.Deviation,
                paid.Mean,
                respins / bets,
                spins / (double)Math.Max(1, chains),
                chained / (double)Math.Max(1, chains),
                free / bets,
                spins / (double)Math.Max(1, games),
                freeSpins / (double)Math.Max(1, games),
                jackpot,
                grands));

        // Five deviations of this run from the long one: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(total, Total - (5 * all.Deviation), Total + (5 * all.Deviation));
        Assert.InRange(paid.Mean, PaidLines - (5 * paid.Deviation), PaidLines + (5 * paid.Deviation));
        Assert.InRange(respins / bets, Respins * 0.85, Respins * 1.15);
        Assert.InRange(free / bets, FreeGames * 0.5, FreeGames * 1.5);
        Assert.InRange(spins / (double)chains, ChainEvery * 0.95, ChainEvery * 1.05);
        Assert.InRange(spins / (double)games, FreeEvery * 0.85, FreeEvery * 1.15);
        Assert.InRange(freeSpins / (double)games, SpinsAFreeGame * 0.95, SpinsAFreeGame * 1.05);
    }

    private static Cc30SlotCarries Carries(int moon) => new(new Dictionary<int, string> { [1] = BiNgoGame.Write(new BiNgoCarry(moon)) });

    private static int MoonAfter(Cc30SlotStep step, int moon) =>
        step.Carry is { } carry ? BiNgoGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [1] = carry }), 1).Moon : moon;

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            File.AppendAllText(file, line + Environment.NewLine);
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
