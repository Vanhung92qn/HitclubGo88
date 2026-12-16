using System.Globalization;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// The return of Mini Poker, two ways (docs/THIET-KE-MINI-SLOT.md §3): exactly, by walking every outcome through the real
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

    [Theory]
    [InlineData(MiniPokerMachine.Gid)]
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
            _ => throw new ArgumentOutOfRangeException(nameof(gid), gid, "No exact return for this version."),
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
