using System.Globalization;
using Games.Slots.MeoTaiLoc;

namespace Games.Slots.Tests;

/// <summary>
/// Mèo Tài Lộc's return, by simulation of the real draws: there is no closed form for a tumble, whose pay depends on grids it has
/// not drawn yet. Each paid spin is played with every free spin it brings and every free spin those bring, at the ×2 to ×4 its own
/// draw carries; the pool takes 1% of each total bet, a pop empties it and the house puts it back at its seed of 5,000 stakes
/// (V<!---->860's <c>game.slot_pool</c>). The lead set the target on 2026-12-27: 95%, 94% to 96% accepted, free spins and the pool
/// counted in. Set SLOTS_RTP_SPINS for a longer run.
/// </summary>
public sealed class MeoTaiLocRtpTests
{
    private const short Gid = 605;
    private const long Stake = 100;
    private const long TotalBet = Stake * MeoTaiLocGrid.CellsBet;
    private const long PoolSeed = 5_000 * Stake;
    private const long Contribution = TotalBet * 100 / PayRates.Scale;
    private const int DefaultSpins = 400_000;

    private static readonly int[] TheLine = [0];

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_bet_is_the_stake_on_every_one_of_the_thirty_cells()
    {
        var machine = new MeoTaiLocMachine(Gid);
        foreach (var stake in machine.Stakes)
        {
            Assert.Equal(stake * 30, machine.TotalBet(stake, TheLine));
        }

        // The help page's own row (page 4): 100 -> 3,000 ... 10,000 -> 300,000.
        Assert.Equal([3_000L, 15_000L, 30_000L, 150_000L, 300_000L], [.. machine.Stakes.Select(stake => machine.TotalBet(stake, TheLine)!.Value)]);
        Assert.Null(machine.TotalBet(200, TheLine));
        Assert.Null(machine.TotalBet(Stake, [0, 1]));
        Assert.Null(machine.TotalBet(Stake, []));
    }

    [Fact]
    public void Every_rate_of_the_table_meets_every_stake_on_a_whole_amount()
    {
        var machine = new MeoTaiLocMachine(Gid);
        foreach (var stake in machine.Stakes)
        {
            var totalBet = machine.TotalBet(stake, TheLine)!.Value;
            foreach (var symbol in MeoTaiLocGrid.Paying)
            {
                for (var count = MeoTaiLocGrid.WinningCount; count <= MeoTaiLocGrid.Cells; count++)
                {
                    Assert.True(MeoTaiLocMachine.Pays.Pay(totalBet, symbol, count) > 0);
                }
            }

            for (var count = MeoTaiLocGrid.SpecialCount; count <= MeoTaiLocGrid.Cells; count++)
            {
                Assert.True(MeoTaiLocMachine.Pays.PayScatter(totalBet, count) > 0);
            }
        }

        // Help page 2 read at the smallest stake: the table is in TOTAL bets, so eight Jacks pay half of 3,000.
        Assert.Equal(1_500, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Jack, 8));
        Assert.Equal(4_500, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Jack, 10));
        Assert.Equal(12_000, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Jack, 12));
        Assert.Equal(12_000, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Jack, 30));
        Assert.Equal(60_000, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Gem, 8));
        Assert.Equal(300_000, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Gem, 12));
        Assert.Equal(4_800, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Ace, 8));
        Assert.Equal(0, MeoTaiLocMachine.Pays.Pay(3_000, MeoTaiLocGrid.Jack, 7));
        Assert.Equal(18_000, MeoTaiLocMachine.Pays.PayScatter(3_000, 4));
        Assert.Equal(30_000, MeoTaiLocMachine.Pays.PayScatter(3_000, 5));
        Assert.Equal(600_000, MeoTaiLocMachine.Pays.PayScatter(3_000, 6));
        Assert.Equal(600_000, MeoTaiLocMachine.Pays.PayScatter(3_000, 9));
        Assert.Equal(0, MeoTaiLocMachine.Pays.PayScatter(3_000, 3));
    }

    [Fact]
    public void The_simulated_return_is_the_ninety_five_per_cent_the_lead_set()
    {
        var machine = new MeoTaiLocMachine(Gid);
        var random = new SeededRandom(20261227);
        var spins = Spins;
        var pool = PoolSeed;
        double sum = 0;
        double squares = 0;
        double fromPool = 0;
        long pops = 0;
        long freeSpins = 0;
        long triggers = 0;
        long every = 0;
        var tiers = new long[MeoTaiLocMachine.MaxTiers + 1];
        for (var paid = 0; paid < spins; paid++)
        {
            long back = 0;
            long took = 0;
            var left = 1;
            var free = false;
            while (left > 0)
            {
                left--;
                var symbols = machine.Draw(random, free);
                var read = machine.Read(symbols, Stake);
                var outcome = machine.Evaluate(symbols, Stake, TheLine);
                every++;
                freeSpins += free ? 1 : 0;
                tiers[read.Tiers.Count]++;
                Assert.Equal(free ? read.Multiplier : 1, read.Multiplier);

                // As SlotSpinStore settles it: every spin feeds the pool, a pop takes all of it and the house seeds it again.
                pool += Contribution;
                back += outcome.Won;
                if (outcome.Jackpot)
                {
                    pops++;
                    took += pool;
                    pool = PoolSeed;
                }

                if (outcome.FreeSpins > 0)
                {
                    triggers++;
                }

                left += outcome.FreeSpins;
                free = true;
            }

            var ratio = (back + took) / (double)TotalBet;
            sum += ratio;
            squares += ratio * ratio;
            fromPool += took / (double)TotalBet;
        }

        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        Report(
            $"MeoTaiLoc simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} (± {1:P3}), of it the pool {2:P3} ({3} pops, 1 in {4:N0} spins), free spins {5:N4} a paid one ({6} triggers, 1 in {7:N0} spins), tiers {8}",
                mean,
                deviation,
                fromPool / spins,
                pops,
                pops == 0 ? 0 : every / (double)pops,
                freeSpins / (double)spins,
                triggers,
                triggers == 0 ? 0 : every / (double)triggers,
                string.Join(' ', tiers)));

        Assert.InRange(mean, 0.94, 0.96);

        // A tumble may in principle never stop (help page 1: "Tumble có khả năng diễn ra vô tận"), so the family draws again
        // past its ceiling. The deepest tumble these weights ever ran is well short of it, so nothing is ever drawn again and
        // the ceiling never bends the return.
        var deepest = Array.FindLastIndex(tiers, count => count > 0);
        Assert.True(deepest < MeoTaiLocMachine.MaxTiers, $"A tumble reached the ceiling of {MeoTaiLocMachine.MaxTiers} tiers.");
        Assert.InRange(deepest, 8, MeoTaiLocMachine.MaxTiers - 2);
        Assert.True(tiers[0] > 0 && tiers[1] > 0 && tiers[2] > 0);
    }

    /// <summary>As the other return tests report: a diagnostic message, and a file when SLOTS_RTP_REPORT names one.</summary>
    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(MeoTaiLocRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }
}
