using System.Globalization;
using Games.Slots.KimCuong.AnyTwo;

namespace Games.Slots.Tests;

/// <summary>
/// The return of Kim Cương as Hitclub and Go88 play it, two ways (as <see cref="RtpTests"/> does for the Sunwin versions):
/// exactly, by walking every line reading through the real <see cref="ISlotMachine.Evaluate"/>, and by a seeded simulation
/// of the real <see cref="ISlotMachine.Draw"/>. Base RTP is what the lines pay over what is staked, without the jackpot.
/// </summary>
public sealed class KimCuongAnyTwoRtpTests
{
    private const long Stake = 100;
    private const int Spins = 1_000_000;

    /// <summary>The exact base return of the proposed reel table: 9,199,824 parts in ten million.</summary>
    private const decimal ExactReturn = 0.9199824m;

    private static readonly KimCuongAnyTwoMachine Machine = new(202);

    [Fact]
    public void A_line_returns_the_proposed_rate_over_every_reading()
    {
        var table = KimCuongAnyTwoMachine.Reel.Weights;
        var total = KimCuongAnyTwoMachine.Reel.Total;
        decimal won = 0;
        decimal pop = 0;
        decimal ways = 0;
        var readings = 0;
        foreach (var (a, wa) in table)
        {
            foreach (var (b, wb) in table)
            {
                foreach (var (c, wc) in table)
                {
                    decimal weight = (long)wa * wb * wc;
                    ways += weight;
                    readings++;

                    // Line 1 is the middle row; the rows around it do not count on it.
                    short[] grid = [3, 2, 3, a, b, c, 2, 3, 2];
                    var outcome = Machine.Evaluate(grid, Stake, [1]);
                    won += weight * outcome.Won;
                    pop += outcome.Jackpot ? weight : 0;
                }
            }
        }

        Assert.Equal(216, readings);
        Assert.Equal(100, total);
        Assert.Equal(1_000_000m, ways);
        Report("KimCuongAnyTwo exact (each line)", (double)(won / (ways * Stake)), (double)(pop / ways));

        // Three Wilds, once in a million lines, pay no line money: they pop.
        Assert.Equal(1m, pop);
        Assert.Equal(ExactReturn, won / (ways * Stake));
    }

    [Fact]
    public void A_simulation_of_the_real_draw_meets_the_exact_return()
    {
        var lines = Enumerable.Range(0, Machine.Lines.Count).ToArray();
        var cost = Machine.TotalBet(Stake, lines)!.Value;
        var random = new SeededRandom(20261212);
        double sum = 0;
        double squares = 0;
        long pops = 0;
        long hits = 0;
        for (var spin = 0; spin < Spins; spin++)
        {
            var outcome = Machine.Evaluate(Machine.Draw(random), Stake, lines);
            double back = outcome.Won / (double)cost;
            sum += back;
            squares += back * back;
            pops += outcome.Jackpot ? 1 : 0;
            hits += outcome.Won > 0 ? 1 : 0;
        }

        var mean = sum / Spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / Spins) - (mean * mean)) / Spins);
        Report($"KimCuongAnyTwo simulated, {Spins} spins", mean, (double)pops / Spins, deviation, (double)hits / Spins);

        // Five deviations: a seeded run does not wander; a table or a draw that changed does.
        var exact = (double)ExactReturn;
        Assert.InRange(mean, exact - (5 * deviation), exact + (5 * deviation));
    }

    private static void Report(string name, double rtp, double popRate, double deviation = 0, double hitRate = 0) =>
        TestContext.Current.SendDiagnosticMessage(string.Format(
            CultureInfo.InvariantCulture,
            "{0}: base RTP {1:P5} (± {2:P3}), pop rate {3:E3}, spins that pay {4:P2}",
            name,
            rtp,
            deviation,
            popRate,
            hitRate));
}
