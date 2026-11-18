using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Santa;

namespace Games.Slots.Tests;

/// <summary>
/// Santa's return (docs/THIET-KE-SLOT-CC30-CASCADE.md C3, SA1: ~93.5% with the jackpot, the paid spin and the bought free game alike), by
/// simulation of the real draws through the game's own steps: each paid spin with its tumbles, gifts, Elves and free game played out; each
/// bought free game likewise, its price 100 total bets. Run long once (SantaOdds.Approved) and short here. The GRAND counts at its seed, plus
/// the 1% every paid spin (and every bought one, on its price) feeds it. SANTA_RTP_SPINS and SANTA_RTP_BUYS set the runs; SLOTS_RTP_REPORT
/// names a file for the numbers.
/// </summary>
public sealed class SantaRtpTests
{
    private const int DefaultSpins = 100_000;
    private const int DefaultBuys = 4_000;

    // The long runs of the approved odds (2026-11-19, Elves first, seed 431 / 432: 20 million paid spins, 500,000 bought free games): what a
    // shorter run must not stray from.
    private const double Total = 0.9327;
    private const double Bought = 0.9291;
    private const double FreeEvery = 322;

    // The default run's own figures: the same seeds draw the same, so a change of the odds, the reading or the draws moves them.
    private const double ShortTotal = 0.8722;
    private const double ShortBought = 0.8634;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SANTA_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    private static int Buys => int.TryParse(Environment.GetEnvironmentVariable("SANTA_RTP_BUYS"), out var buys) ? buys : DefaultBuys;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate_paid_and_bought()
    {
        var game = new SantaGame();
        var paid = Play(game, SantaGame.Ladder.Of("10")!.Value, Spins, 431);
        var bought = Play(game, SantaGame.Ladder.Of("11")!.Value, Buys, 432);
        Report(
            $"Santa simulated, {Spins} paid spins and {Buys} bought free games",
            string.Format(
                CultureInfo.InvariantCulture,
                "paid {0:P2} ± {1:P2} with the jackpot (lines and gifts of the paid game {2:P2}, free game {3:P2} 1 in {4:N0}, {5:N2} spins, GRAND {6:P2} {7} pops, longest {8} tumbles) · bought {9:P2} ± {10:P2} (GRAND {11:P2} {12} pops)",
                paid.Total,
                paid.Deviation,
                paid.PaidGame,
                paid.FreeGame,
                Spins / (double)Math.Max(1, paid.Games),
                paid.FreeSpins / (double)Math.Max(1, paid.Games),
                paid.Jackpot,
                paid.Pops,
                paid.Longest,
                bought.Total,
                bought.Deviation,
                bought.Jackpot,
                bought.Pops));

        // Five deviations of these runs from the long ones: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(paid.Total, Total - (5 * paid.Deviation), Total + (5 * paid.Deviation));
        Assert.InRange(bought.Total, Bought - (5 * bought.Deviation), Bought + (5 * bought.Deviation));
        Assert.InRange(Spins / (double)paid.Games, FreeEvery * 0.85, FreeEvery * 1.15);
        if (Spins == DefaultSpins && Buys == DefaultBuys)
        {
            Assert.InRange(paid.Total, ShortTotal - 0.0005, ShortTotal + 0.0005);
            Assert.InRange(bought.Total, ShortBought - 0.0005, ShortBought + 0.0005);
        }
    }

    private static Result Play(SantaGame game, CoinBet bet, int spins, ulong seed)
    {
        var random = new Xoshiro(seed);
        var all = new Moments();
        double paidGame = 0;
        double freeGame = 0;
        long games = 0;
        long freeSpins = 0;
        long pops = 0;
        var longest = 0;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            double won = step.Won / (double)bet.Coin;
            paidGame += won;
            var opened = false;
            var tumbles = 0;
            while (step.Next is { } next)
            {
                var free = SantaGame.Read(step.State).Phase == SantaPhase.Free;
                step = game.Advance(step.State, next, 0, random)!;
                var coins = step.Won / (double)bet.Coin;
                won += coins;
                if (free)
                {
                    freeGame += coins;
                    opened = true;
                    freeSpins += next == PlayCommand.FreeSpin ? 1 : 0;
                }
                else
                {
                    paidGame += coins;
                }

                tumbles = next == PlayCommand.Respin ? tumbles + 1 : 0;
                longest = Math.Max(longest, tumbles);
                pops += step.Pop is null ? 0 : 1;
            }

            games += opened ? 1 : 0;
            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (pops * (double)SantaGame.Pools.SeedCoins(JackpotTier.Grand) / bets) + (SantaGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        return new Result(all.Mean + jackpot, all.Deviation, paidGame / bets, freeGame / bets, jackpot, games, freeSpins, pops, longest);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
    }

    private sealed record Result(double Total, double Deviation, double PaidGame, double FreeGame, double Jackpot, long Games, long FreeSpins, long Pops, int Longest);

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
