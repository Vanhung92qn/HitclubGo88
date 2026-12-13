using System.Globalization;
using Games.Slots.DragonBall;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// The return of each version, two ways (docs/THIET-KE-MINI-SLOT.md §3): exactly, by walking every outcome through the real
/// <see cref="ISlotMachine.Evaluate"/>, and by simulation, spinning the real <see cref="ISlotMachine.Draw"/>. Base RTP is what the
/// lines pay over what is staked, without the jackpot; the pop rate is per spin at all lines. The seeded simulations are exact
/// repeats, so a test of the odds is never flaky. Set SLOTS_RTP_SPINS for a longer run and SLOTS_RTP_REPORT for a file of numbers.
/// </summary>
public sealed class RtpTests
{
    private const long Stake = 100;
    private const int DefaultSpins = 2_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void Mini_poker_returns_what_its_table_says_over_every_hand()
    {
        var machine = new MiniPokerMachine();
        int[] line = [0];
        long hands = 0;
        long won = 0;
        long pops = 0;
        foreach (var five in Fives.All())
        {
            var outcome = machine.Evaluate(five, Stake, line);
            hands++;
            won += outcome.Won;
            pops += outcome.Jackpot ? 1 : 0;
        }

        Assert.Equal(2_598_960, hands);
        Assert.Equal(16, pops);
        Report("MiniPoker exact", (double)won / (hands * Stake), (double)pops / hands);

        // 2,441,416 stakes back over 2,598,960 hands, the 16 pops paying no line money.
        Assert.Equal(2_441_416 * Stake, won);
    }

    [Fact]
    public void Kim_cuong_returns_the_approved_rate_over_every_line_reading()
    {
        var machine = new KimCuongClassicMachine();
        var table = KimCuongClassicMachine.Reel.Weights;
        var total = KimCuongClassicMachine.Reel.Total;
        decimal won = 0;
        decimal pop = 0;
        decimal ways = 0;
        foreach (var (a, wa) in table)
        {
            foreach (var (b, wb) in table)
            {
                foreach (var (c, wc) in table)
                {
                    decimal weight = (long)wa * wb * wc;
                    ways += weight;

                    // Line 1 is the middle row; the rows around it do not count on it.
                    short[] grid = [2, 2, 2, a, b, c, 2, 2, 2];
                    var outcome = machine.Evaluate(grid, Stake, [1]);
                    won += weight * outcome.Won;
                    pop += outcome.Jackpot ? weight : 0;
                }
            }
        }

        Assert.Equal((decimal)total * total * total, ways);
        var rtp = (double)(won / (ways * Stake));
        Report("KimCuong exact (each line)", rtp, (double)(pop / ways));
        Assert.Equal(0.9204, rtp, 4);
    }

    [Fact]
    public void Dragon_ball_returns_the_approved_rate_over_every_way_and_multiplier()
    {
        var machine = new DragonBallMachine();
        var pay = DragonBallMachine.PayReel;
        var multiply = DragonBallMachine.MultiplierReel;
        decimal lineRate = 0;
        foreach (var (a, wa) in pay.Weights)
        {
            foreach (var (b, wb) in pay.Weights)
            {
                foreach (var (c, wc) in pay.Weights)
                {
                    // Line 1 is the middle row; ×3 Frieza on the multiplier reels reads the bare rate times three.
                    short[] grid = [8, 8, 8, 8, 8, a, b, c, DragonBallMachine.Times3, DragonBallMachine.Frieza, 8, 8, 8, 8, 8];
                    lineRate += (long)wa * wb * wc * (decimal)machine.Evaluate(grid, Stake, [1]).Won / 3;
                }
            }
        }

        lineRate /= (decimal)pay.Total * pay.Total * pay.Total * Stake;
        decimal factor = 0;
        foreach (var (fourth, wf) in multiply.Weights)
        {
            foreach (var (fifth, wg) in multiply.Weights)
            {
                factor += (decimal)wf * wg * DragonBallMachine.Factor(fourth, fifth);
            }
        }

        factor /= (decimal)multiply.Total * multiply.Total;
        var rtp = (double)(27 * lineRate * factor);

        // A pop needs a Goku on each of the first three reels, and ×10 on both middle cells.
        var noGoku = 1 - (2.0 / pay.Total);
        var someGoku = 1 - (noGoku * noGoku * noGoku);
        var tens = 1.0 / multiply.Total;
        var pop = someGoku * someGoku * someGoku * tens * tens;
        Report("DragonBall exact", rtp, pop);
        Assert.Equal(0.9196, rtp, 4);
    }

    [Theory]
    [InlineData(MiniPokerMachine.Gid)]
    [InlineData(KimCuongClassicMachine.Gid)]
    [InlineData(DragonBallMachine.Gid)]
    public void A_simulation_of_the_real_draw_meets_the_exact_return(short gid)
    {
        var machine = SlotMachines.Of(gid)!;
        var lines = Enumerable.Range(0, machine.Lines.Count).ToArray();
        var cost = machine.TotalBet(Stake, lines)!.Value;
        var random = new SeededRandom(20261101 + gid);
        var spins = Spins;
        double sum = 0;
        double squares = 0;
        long pops = 0;
        long hits = 0;
        for (var spin = 0; spin < spins; spin++)
        {
            var outcome = machine.Evaluate(machine.Draw(random), Stake, lines);
            double back = outcome.Won / (double)cost;
            sum += back;
            squares += back * back;
            pops += outcome.Jackpot ? 1 : 0;
            hits += outcome.Won > 0 ? 1 : 0;
        }

        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        var exact = gid switch
        {
            MiniPokerMachine.Gid => 2_441_416.0 / 2_598_960,
            KimCuongClassicMachine.Gid => 0.9204,
            _ => 0.9196,
        };
        Report($"{machine.GetType().Name} simulated, {spins} spins", mean, (double)pops / spins, deviation, (double)hits / spins);

        // Five deviations: a seeded run does not wander; a table or a draw that changed does.
        Assert.InRange(mean, exact - (5 * deviation) - 0.0005, exact + (5 * deviation) + 0.0005);
    }

    private static void Report(string name, double rtp, double popRate, double deviation = 0, double hitRate = 0)
    {
        var line = string.Format(
            CultureInfo.InvariantCulture,
            "{0}: base RTP {1:P3} (± {2:P3}), pop rate {3:E3} ({4:N0} spins a pop), spins that pay {5:P2}",
            name,
            rtp,
            deviation,
            popRate,
            popRate > 0 ? 1 / popRate : 0,
            hitRate);
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(RtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }
}
