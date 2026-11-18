using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;

namespace Games.Slots.Tests;

/// <summary>
/// Momotaro's return (docs/THIET-KE-SLOT-CC30-RESPIN.md R2: ~93.5% with the jackpot), by simulation of the real draws through the game's own
/// steps: each paid spin at one bet level on the bar the last one left, its respin and its free game played out. The figures' skills, the bar
/// carried and the Oni King's fight reckon by no product over reels, so the reckoning is the simulation, run long once (20,000,000 paid spins,
/// MomotaroOdds.Approved) and short here. The GRAND counts at its seed, plus the 1% every paid spin feeds it. MOMOTARO_RTP_SPINS sets the paid
/// spins; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class MomotaroRtpTests
{
    private const int DefaultSpins = 300_000;

    // The long run of the approved odds (2026-11-19, 20,000,000 paid spins, seed 432): what a shorter run must not stray from.
    private const double Total = 0.9361;
    private const double PaidGame = 0.6092;
    private const double FreeGames = 0.3028;
    private const double FreeEvery = 149;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("MOMOTARO_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(432);
        var bet = MomotaroGame.Ladder.Of("10")!.Value;
        var spins = Spins;
        var all = new Moments();
        double paid = 0;
        double paidRespins = 0;
        double free = 0;
        long respun = 0;
        long games = 0;
        long freeSpins = 0;
        long grands = 0;
        var bar = 0;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, Carries(bar), Cc30SlotLevers.None, random);
            bar = BarAfter(step, bar);
            double won = step.Won / (double)bet.Coin;
            paid += won;
            var opened = false;
            while (step.Next is { } next)
            {
                var inFree = MomotaroGame.Read(step.State).Free is not null;
                step = game.Advance(step.State, next, 0, random)!;
                bar = BarAfter(step, bar);
                var coins = step.Won / (double)bet.Coin;
                won += coins;
                if (!inFree)
                {
                    paidRespins += coins;
                    respun++;
                }
                else
                {
                    free += coins;
                    freeSpins += next == PlayCommand.FreeSpin ? 1 : 0;
                    opened = true;
                }

                grands += step.Pop is null ? 0 : 1;
            }

            games += opened ? 1 : 0;
            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (grands * (double)MomotaroGame.Pools.SeedCoins(JackpotTier.Grand) / bets) + (MomotaroGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        var total = all.Mean + jackpot;
        Report(
            $"Momotaro simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P2} ± {1:P2} with the jackpot: paid spins {2:P2}, their respins {3:P2} (1 in {4:N1}), free game {5:P2} (1 in {6:N0}, {7:N2} spins), GRAND {8:P2} ({9} pops, 1 free game in {10:N1})",
                total,
                all.Deviation,
                paid / bets,
                paidRespins / bets,
                spins / (double)Math.Max(1, respun),
                free / bets,
                spins / (double)Math.Max(1, games),
                freeSpins / (double)Math.Max(1, games),
                jackpot,
                grands,
                games / (double)Math.Max(1, grands)));

        Assert.InRange(total, Total - (5 * all.Deviation), Total + (5 * all.Deviation));
        Assert.InRange((paid + paidRespins) / bets, PaidGame * 0.85, PaidGame * 1.15);
        Assert.InRange(free / bets, FreeGames * 0.6, FreeGames * 1.4);
        Assert.InRange(spins / (double)games, FreeEvery * 0.8, FreeEvery * 1.2);
    }

    private static Cc30SlotCarries Carries(int bar) => new(new Dictionary<int, string> { [1] = MomotaroGame.Write(new MomotaroCarry(bar)) });

    private static int BarAfter(Cc30SlotStep step, int bar) =>
        step.Carry is { } carry ? MomotaroGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [1] = carry }), 1).Progress : bar;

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

        public double Deviation => Math.Sqrt(Math.Max(0, (_squares / _count) - (Mean * Mean)) / _count);

        public void Add(double value)
        {
            _sum += value;
            _squares += value * value;
            _count++;
        }
    }
}
