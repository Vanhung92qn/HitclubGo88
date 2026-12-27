using Games.Slots.Cc30;
using Games.Slots.CungHyPhatTai;

namespace Games.Slots.Tests;

/// <summary>
/// Cung Hỷ Phát Tài's return (docs/cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md: 95 % with the jackpots). The paid spin, the
/// bonus bar, the free round with its retriggers and the spins of the jackpot wheel it owes are all played through the game's
/// own draws; the twenty-four pools are kept as the store keeps them — seeded in coins of the bet level, fed their share of
/// every paid spin, paid out whole and reseeded on a pop.
/// <see cref="The_game_itself_plays_what_this_measure_plays"/> holds the loop below to the real
/// <see cref="CungHyPhatTaiGame.Spin"/>, <see cref="CungHyPhatTaiGame.FreeSpun(CungHyPhatTaiState, IRandomSource)"/> and
/// <see cref="CungHyPhatTaiGame.Turned"/>.
/// </summary>
public sealed class CungHyPhatTaiRtpTests
{
    /// <summary>Enough that a point of return is many standard errors away; the heavy tail is the Grand, one pop in a hundred thousand spins.</summary>
    private const int Spins = 2_000_000;

    /// <summary>
    /// Any level measures the same, and <see cref="CungHyPhatTaiRulesTests.Every_bet_level_feeds_and_seeds_its_pools_in_the_same_proportion"/>
    /// is what says so: every pay, every seed and every share is a whole number of coins at every one of the six.
    /// </summary>
    private const int BetLevel = 4;

    [Fact]
    public void The_return_is_95_percent_with_the_jackpots()
    {
        var measured = Measure(new Xoshiro(99_68_629), Spins);
        Assert.InRange(measured.Rtp, 0.945, 0.955);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum.
        Assert.InRange(measured.Base, 0.49, 0.53);      // the fifty lines of the paid spins
        Assert.InRange(measured.Cash, 0.19, 0.23);      // the credits a paid spin's Gong collects off the bar
        Assert.InRange(measured.Free, 0.15, 0.20);      // the free round: its lines and its credits, the multiplier in them
        Assert.InRange(measured.Pool, 0.025, 0.065);    // the pools paid out: their shares and their seeds
        Assert.InRange(measured.FreeRounds / (double)Spins, 1 / 130.0, 1 / 75.0);
        Assert.InRange(measured.Pops / (double)Spins, 1 / 5_000.0, 1 / 2_200.0);

        // Every tier is reached, and the Grand is the rarest of the four.
        Assert.All(CungHyPhatTaiGame.Pools.Tiers, tier => Assert.True(measured.PopsOf[tier] > 0, $"No {tier} in {Spins} spins."));
        Assert.True(measured.PopsOf[JackpotTier.Grand] < measured.PopsOf[JackpotTier.Mini]);
    }

    /// <summary>
    /// 🔴 The measure is not a second set of rules: the same draws, fed to <see cref="CungHyPhatTaiGame"/> itself, pay the same
    /// coins and reach the same jackpots. Two sources of random that start from the same seed take exactly the same draws, so
    /// anything the game does that the loop does not — or the other way round — pulls them apart at once.
    /// </summary>
    [Fact]
    public void The_game_itself_plays_what_this_measure_plays()
    {
        const int Rounds = 20_000;
        var measured = Measure(new Xoshiro(629_77), Rounds);

        var game = new CungHyPhatTaiGame();
        var random = new Xoshiro(629_77);
        var bet = Bet();
        var pools = CungHyPhatTaiGame.Pools;
        var pool = CungHyPhatTaiGame.Pools.Tiers.ToDictionary(tier => tier, tier => pools.Seed(tier, bet));
        long staked = 0;
        long paid = 0;
        var pops = 0;
        for (var at = 0; at < Rounds; at++)
        {
            staked = checked(staked + bet.TotalBet);
            foreach (var tier in pools.Tiers)
            {
                pool[tier] = checked(pool[tier] + pools.Contribution(tier, bet));
            }

            var step = game.Spin(bet, Cc30SlotLevers.None, random);
            while (true)
            {
                paid = checked(paid + step.Won);
                if (step.Pop is { } pop)
                {
                    pops++;
                    paid = checked(paid + pool[pop.Tier]);
                    pool[pop.Tier] = pools.Seed(pop.Tier, bet);
                }

                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 1, random)!;
                Assert.NotNull(step);
            }
        }

        Assert.Equal(measured.Staked, staked);
        Assert.Equal(measured.Paid, paid);
        Assert.Equal(measured.Pops, pops);
    }

    internal static CoinBet Bet() => CungHyPhatTaiGame.Ladder.At(BetLevel, CungHyPhatTaiGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// What <paramref name="spins"/> paid spins return, the pools played as the store plays them. The round below is the one
    /// <see cref="CungHyPhatTaiGame.Opened"/>, <see cref="CungHyPhatTaiGame.FreeSpun(CungHyPhatTaiState, IRandomSource)"/> and
    /// <see cref="CungHyPhatTaiGame.Turned"/> play, without their JSON.
    /// </summary>
    internal static Measured Measure(IRandomSource random, int spins)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bet = Bet();
        var pools = CungHyPhatTaiGame.Pools;
        var pool = pools.Tiers.ToDictionary(tier => tier, tier => pools.Seed(tier, bet));
        var popsOf = pools.Tiers.ToDictionary(tier => tier, _ => 0);
        long staked = 0;
        long basePaid = 0;
        long cashPaid = 0;
        long freePaid = 0;
        long poolPaid = 0;
        var freeRounds = 0;
        var freeSpins = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            foreach (var tier in pools.Tiers)
            {
                pool[tier] = checked(pool[tier] + pools.Contribution(tier, bet));
            }

            var spin = CungHyPhatTaiSpin.Read(
                CungHyPhatTaiReels.DrawPaid(random), CungHyPhatTaiReels.DrawPaidBar(random), CungHyPhatTaiReels.PaidMultiplier, free: false);
            basePaid = checked(basePaid + bet.Pay(spin.LineCoins));
            cashPaid = checked(cashPaid + bet.Pay(spin.CreditCoins));

            var left = spin.FreeSpinsWon;
            var wheels = spin.WheelsWon;
            if (left > 0)
            {
                freeRounds++;
            }

            while (left > 0)
            {
                left--;
                freeSpins++;
                var free = CungHyPhatTaiSpin.Read(
                    CungHyPhatTaiReels.DrawFree(random), CungHyPhatTaiReels.DrawFreeBar(random), CungHyPhatTaiReels.DrawMultiplier(random), free: true);
                freePaid = checked(freePaid + bet.Pay(free.WonCoins));
                left += free.FreeSpinsWon;
                wheels += free.WheelsWon;
            }

            // The wheel turns last, when the free spins are done (CungHyPhatTaiPhase.Wheel).
            while (wheels > 0)
            {
                wheels--;
                pops++;
                var tier = CungHyPhatTaiReels.DrawTier(random);
                popsOf[tier]++;
                poolPaid = checked(poolPaid + pool[tier]);
                pool[tier] = pools.Seed(tier, bet);
            }
        }

        var paid = basePaid + cashPaid + freePaid + poolPaid;
        return new Measured((double)paid / staked, freeRounds, pops)
        {
            Staked = staked,
            Paid = paid,
            Base = basePaid / (double)staked,
            Cash = cashPaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            FreeSpins = freeSpins,
            PopsOf = popsOf,
        };
    }

    internal sealed record Measured(double Rtp, int FreeRounds, int Pops)
    {
        public long Staked { get; init; }

        public long Paid { get; init; }

        public double Base { get; init; }

        public double Cash { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public int FreeSpins { get; init; }

        public IReadOnlyDictionary<JackpotTier, int> PopsOf { get; init; } = new Dictionary<JackpotTier, int>();
    }
}
