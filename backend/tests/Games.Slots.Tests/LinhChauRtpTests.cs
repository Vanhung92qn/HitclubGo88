using Games.Slots.Cc30;
using Games.Slots.LinhChau;

namespace Games.Slots.Tests;

/// <summary>
/// Linh Châu Ất Tỵ's return (docs/cong/go88/THIET-KE-SLOT-LINH-CHAU.md §6: 95 % with the jackpot, as every Ktek slot of this
/// line pays). The paid spin, the pearl climbing from level to level, the round it lights, the scroll that upgrades inside it
/// and the pop of three money trees are all played through the game's own rules; the pool is kept as the store keeps it —
/// seeded at 10,000 coins of the bet level, fed 1 % of every paid spin, paid out whole and reseeded on a pop.
/// <see cref="LinhChauRulesTests.The_game_itself_plays_what_this_measure_plays"/> holds the loop below to the real
/// <see cref="LinhChauGame.Spin"/> and <see cref="LinhChauGame.Advance"/>, draw for draw.
/// </summary>
public sealed class LinhChauRtpTests
{
    /// <summary>
    /// Enough that the lines settle to a fraction of a point. The pops do not settle at this count — about twenty of them fall
    /// in a run — so they are banded by their own count and not only inside the sum.
    /// </summary>
    private const int Spins = 2_000_000;

    /// <summary>Any level measures the same: the odds do not read the bet, and the pool's seed is in coins of its own level.</summary>
    private const int BetLevel = 4;

    [Fact]
    public void The_return_is_94_to_96_percent_with_the_jackpot()
    {
        var measured = Measure(new Xoshiro(98_48_623), Spins);
        Assert.InRange(measured.Rtp, 0.94, 0.96);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum.
        Assert.InRange(measured.Base, 0.590, 0.615);   // the lines of the paid spins, the pearl's own multiplier in them
        Assert.InRange(measured.Free, 0.320, 0.345);   // every free spin's lines, without the jackpot
        Assert.InRange(measured.Pool, 0.005, 0.030);   // the pools paid out: their 1 % and their seeds

        // About one round in 74 paid spins, and the pearl sits at its top for most of them.
        Assert.InRange(measured.Rounds / (double)Spins, 0.0125, 0.0147);
        Assert.InRange(measured.AtLevel[2] / (double)Spins, 0.85, 0.91);
        Assert.InRange(measured.AtLevel[0] / (double)Spins, 0.04, 0.08);
        Assert.InRange(measured.AtLevel[1] / (double)Spins, 0.04, 0.08);
    }

    /// <summary>
    /// The jackpot is a rare one: about one pop in a hundred thousand paid spins of a bet level, which is three money trees
    /// once in about eleven thousand free spins. A count, not a rate: at two million spins the pops are still a handful.
    /// </summary>
    [Fact]
    public void The_jackpot_pops_about_once_in_a_hundred_thousand_paid_spins()
    {
        var measured = Measure(new Xoshiro(623_98_48), Spins);
        Assert.InRange(measured.Pops, 6, 40);
        Assert.InRange(measured.FreeSpins / (double)measured.Pops, 3_000, 40_000);
    }

    /// <summary>The bet the measure plays.</summary>
    internal static CoinBet Bet() => LinhChauGame.Ladder.At(BetLevel, LinhChauGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// What <paramref name="spins"/> paid spins return, the pool played as the store plays it. 🔴 Every draw below is the draw
    /// the game itself makes, in the game's own order — the free round's chance first, then the pearl's multipliers, then the
    /// fifteen cells, then the near-miss or the teaser — so that one seed gives this loop and
    /// <see cref="LinhChauGame.Spin"/> the very same play.
    /// </summary>
    internal static Measured Measure(IRandomSource random, int spins)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bet = Bet();
        var pools = LinhChauGame.Pools;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long staked = 0;
        long paid = 0;
        long basePaid = 0;
        long freePaid = 0;
        long poolPaid = 0;
        var pearl = LinhChauPearl.FirstLevel;
        var atLevel = new int[LinhChauPearl.Levels];
        var rounds = 0;
        var freeSpins = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            atLevel[pearl - 1]++;

            var lights = random.NextBelow(PayRates.Scale) < LinhChauPearl.TriggerBp[pearl - 1];
            var spin = LinhChauSpin.Draw(random, free: false);
            if (!lights)
            {
                // The near-miss the client plays when the pearl does not light: scenery, and a draw the game makes.
                random.NextBelow(PayRates.Scale);
            }

            paid = checked(paid + bet.Pay(spin.WonCoins));
            basePaid = checked(basePaid + bet.Pay(spin.WonCoins));
            if (!lights)
            {
                if (spin.Wins.Count == 0 && spin.HasWild && pearl < LinhChauPearl.Levels)
                {
                    pearl++;
                }

                continue;
            }

            pearl = LinhChauPearl.FirstLevel;
            rounds++;
            var expanded = false;
            for (var left = LinhChauPearl.FreeSpins; left > 0; left--)
            {
                freeSpins++;
                var free = LinhChauSpin.Draw(random, free: true, expanded);

                // The pearl's teaser: scenery, and a draw the game makes.
                random.NextBelow(PayRates.Scale);
                paid = checked(paid + bet.Pay(free.WonCoins));
                freePaid = checked(freePaid + bet.Pay(free.WonCoins));
                if (free.PopsJackpot)
                {
                    pops++;
                    paid = checked(paid + pool);
                    poolPaid = checked(poolPaid + pool);
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                expanded = free.Wins.Count == 0 && (expanded || free.HasWild);
            }
        }

        return new Measured((double)paid / staked, rounds, pops, pearl)
        {
            Base = basePaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            FreeSpins = freeSpins,
            AtLevel = atLevel,
        };
    }

    internal sealed record Measured(double Rtp, int Rounds, int Pops, int Pearl)
    {
        public double Base { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public int FreeSpins { get; init; }

        public IReadOnlyList<int> AtLevel { get; init; } = [];
    }
}
