using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;

namespace Games.Slots.Tests;

/// <summary>
/// Frankenstein's return (docs/THIET-KE-SLOT-CC30-RESPIN.md R2: ~93.5% with the jackpot), by simulation of the real draws through the
/// game's own steps: each paid spin, its free game and its chains of respins played out. Respins chain and hold their pins: no product
/// over reels reckons it, so the reckoning is the simulation, run long once (20,000,000 paid spins, FrankensteinOdds.Approved) and short
/// here. The GRAND counts at its seed, plus the 1% every paid spin feeds it. FRANKENSTEIN_RTP_SPINS sets the paid spins; SLOTS_RTP_REPORT
/// names a file for the numbers.
/// </summary>
public sealed class FrankensteinRtpTests
{
    private const int DefaultSpins = 300_000;

    // The long run of the approved odds (2026-11-19, 20,000,000 paid spins, seed 433): what a shorter run must not stray from.
    private const double Total = 0.9357;
    private const double PaidLines = 0.5677;
    private const double PaidCash = 0.0533;
    private const double FreeGames = 0.3025;
    private const double FreeEvery = 147;
    private const double ChainsAFreeGame = 1.90;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("FRANKENSTEIN_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(433);
        var bet = FrankensteinGame.Ladder.Of("10")!.Value;
        var spins = Spins;
        var all = new Moments();
        var lines = new Moments();
        double cash = 0;
        long cashSpins = 0;
        double freeLines = 0;
        double freeCash = 0;
        long games = 0;
        long chains = 0;
        long respins = 0;
        long grands = 0;
        long freeGrands = 0;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var shown = FrankensteinGame.ReadShown(step.Shown);
            lines.Add(shown.LineCoins / (double)bet.Coins);
            cash += shown.CashCoins;
            cashSpins += shown.CashCoins > 0 ? 1 : 0;
            double won = shown.WonCoins;
            grands += step.Pop is null ? 0 : 1;
            games += step.Next is null ? 0 : 1;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                shown = FrankensteinGame.ReadShown(step.Shown);
                won += shown.WonCoins;
                freeLines += shown.LineCoins;
                freeCash += shown.CashCoins;
                respins += next == PlayCommand.Respin ? 1 : 0;
                chains += next == PlayCommand.FreeSpin && step.Next == PlayCommand.Respin ? 1 : 0;
                grands += step.Pop is null ? 0 : 1;
                freeGrands += step.Pop is null ? 0 : 1;
            }

            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (grands * (double)FrankensteinGame.Pools.SeedCoins(JackpotTier.Grand) / bets)
            + (FrankensteinGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        var total = all.Mean + jackpot;
        Report(
            $"Frankenstein simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P2} ± {1:P2} with the jackpot: paid lines {2:P2}, paid cash {3:P2} (1 in {13:N0}), free game {4:P2} (1 in {5:N0}; lines {6:P2}, respins' cash {7:P2}; {8:N2} chains a game, {9:N2} respins a chain), GRAND {10:P2} ({11} pops, {12} in free games)",
                total,
                all.Deviation,
                lines.Mean,
                cash / bets,
                (freeLines + freeCash) / bets,
                spins / (double)Math.Max(1, games),
                freeLines / bets,
                freeCash / bets,
                chains / (double)Math.Max(1, games),
                respins / (double)Math.Max(1, chains),
                jackpot,
                grands,
                freeGrands,
                spins / (double)Math.Max(1, cashSpins)));

        // Five deviations of this run from the long one: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(total, Total - (5 * all.Deviation), Total + (5 * all.Deviation));
        Assert.InRange(lines.Mean, PaidLines - (5 * lines.Deviation), PaidLines + (5 * lines.Deviation));
        Assert.InRange(cash / bets, PaidCash * 0.85, PaidCash * 1.15);
        Assert.InRange((freeLines + freeCash) / bets, FreeGames * 0.7, FreeGames * 1.3);
        Assert.InRange(spins / (double)games, FreeEvery * 0.85, FreeEvery * 1.15);
        Assert.InRange(chains / (double)games, ChainsAFreeGame * 0.9, ChainsAFreeGame * 1.1);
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
