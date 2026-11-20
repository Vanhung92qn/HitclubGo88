using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;

namespace Games.Slots.Tests;

/// <summary>
/// Lộc Mã Như Ý's return (docs/THIET-KE-LOC-MA-NHU-Y.md Q8: ~93.5% with the jackpot), by simulation of the real draws through the game's own
/// steps: one long chain of paid spins at one bet level, each on the board the spin before left — the Horses walk from one paid spin to the
/// next, so the return is the chain's, never an independent spin's — and every free game played out. The GRAND counts at its seed, plus the
/// 1% every paid spin feeds it. LOCMANHUY_RTP_SPINS sets the paid spins; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class LocMaNhuYRtpTests
{
    private const int DefaultSpins = 300_000;

    // The long run of the approved odds (2026-11-20, 20,000,000 paid spins, seed 333: 92.77% ± 0.35%): what a shorter run must not stray from.
    private const double Total = 0.9277;
    private const double PaidLines = 0.5849;
    private const double PaidPrize = 0.0363;
    private const double FreeGames = 0.2864;
    private const double FreeEvery = 156;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("LOCMANHUY_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_chain_of_the_real_draws_returns_the_approved_rate()
    {
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(333);
        var bet = LocMaNhuYGame.Ladder.Of("a0")!.Value;
        var spins = Spins;
        var all = new Moments();
        var lines = new Moments();
        double prize = 0;
        double freeWon = 0;
        long games = 0;
        long freeSpins = 0;
        long grands = 0;
        long horses = 0;
        var carry = Cc30SlotCarries.None;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, carry, Cc30SlotLevers.None, random);
            carry = new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = step.Carry! });
            var shown = LocMaNhuYGame.ReadShown(step.Shown);
            lines.Add(shown.Play.LineCoins / (double)bet.Coins);
            prize += shown.Play.PrizeTimes * (double)LocMaNhuYSymbols.LineCount;
            horses += LocMaNhuYSymbols.HorsesOf(shown.Play.Matrix).Count(horse => horse is not null);
            double won = shown.WonCoins;
            games += step.Next is null ? 0 : 1;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                shown = LocMaNhuYGame.ReadShown(step.Shown);
                won += shown.WonCoins;
                freeWon += shown.WonCoins;
                freeSpins++;
                grands += step.Pop is null ? 0 : 1;
            }

            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (grands * (double)LocMaNhuYGame.Pools.SeedCoins(JackpotTier.Grand) / bets)
            + (LocMaNhuYGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        var total = all.Mean + jackpot;
        Report(
            $"Lộc Mã Như Ý simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P2} ± {1:P2} with the jackpot: paid lines {2:P2}, paid hot prize {3:P2}, {4:N2} Horses on a paid board, free game {5:P2} (1 in {6:N0}; {7:N1} spins a game), GRAND {8:P2} ({9} pops, 1 in {10:N0} free games)",
                total,
                all.Deviation,
                lines.Mean,
                prize / bets,
                horses / (double)spins,
                freeWon / bets,
                spins / (double)Math.Max(1, games),
                freeSpins / (double)Math.Max(1, games),
                jackpot,
                grands,
                games / (double)Math.Max(1, grands)));

        // Five deviations of this run from the long one: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(total, Total - (5 * all.Deviation), Total + (5 * all.Deviation));
        Assert.InRange(lines.Mean, PaidLines - (5 * lines.Deviation), PaidLines + (5 * lines.Deviation));
        Assert.InRange(prize / bets, PaidPrize * 0.8, PaidPrize * 1.2);
        Assert.InRange(freeWon / bets, FreeGames * 0.7, FreeGames * 1.3);
        Assert.InRange(spins / (double)games, FreeEvery * 0.85, FreeEvery * 1.15);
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
