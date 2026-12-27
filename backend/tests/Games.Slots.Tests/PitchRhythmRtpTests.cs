using Games.Slots.Cc30;
using Games.Slots.PitchRhythm;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Nhịp Điệu Sân Cỏ's return (docs/cong/go88/THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md: 94–96 % with the jackpot). The paid spin, the
/// scatter bar, the free round with its retriggers, and the pop that ends a free round where it stands are all played through
/// the game's own rules; the pool is kept as the store keeps it — seeded at 10,000 coins of the bet level, fed 1 % of every paid
/// spin, paid out whole and reseeded on a pop. <see cref="PitchRhythmRulesTests.The_game_itself_plays_what_this_measure_plays"/>
/// holds the loop below to the real <see cref="PitchRhythmGame.Spin"/> and <see cref="PitchRhythmGame.Advance"/>.
/// </summary>
public sealed class PitchRhythmRtpTests
{
    /// <summary>Enough that a point of return is five standard errors away; the heavy tail is the all-three-Mascot spin at ×7.</summary>
    private const int Spins = 2_000_000;

    /// <summary>Any level measures the same: the odds do not read the bet, and the pool's seed is in coins of its own level.</summary>
    private const int BetLevel = 7;

    [Fact]
    public void The_return_is_94_to_96_percent_with_the_jackpot()
    {
        var measured = Measure(new Xoshiro(97_10_631), Spins);
        Assert.InRange(measured.Rtp, 0.94, 0.96);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum.
        Assert.InRange(measured.Base, 0.48, 0.53);    // the lines of the paid spins, Maple's multiplier in them
        Assert.InRange(measured.Cash, 0.24, 0.27);    // Zayu's hot bonus
        Assert.InRange(measured.Free, 0.16, 0.20);    // every free spin, without the jackpot
        Assert.InRange(measured.Pool, 0.005, 0.02);   // the pools paid out: their 1 % and their seeds
        Assert.InRange(measured.FreeRounds / (double)Spins, 0.005, 0.02);
        Assert.InRange(measured.Pops, 1, Spins / 20_000);
        Assert.InRange(measured.Gifts / (double)Spins, 0.02, 0.05);
    }

    /// <summary>A free round that pops ends there: what the measure pays out for a pop is the pool, never the spins that were dropped.</summary>
    [Fact]
    public void A_pop_drops_the_free_spins_that_were_left()
    {
        var random = new Xoshiro(5_631);
        var bet = Bet();
        var session = Opened(bet, PitchRhythmSpin.DrawFreeGame(random), forced: true);
        var played = 0;
        while (session.Phase == PitchRhythmPhase.FreeGame)
        {
            var spin = PitchRhythmSpin.DrawFreeClimb(random, session.Levels);
            var step = PitchRhythmGame.FreeSpun(session, spin);
            played++;
            session = PitchRhythmGame.Read(step.State);
            if (spin.PopsJackpot)
            {
                Assert.Equal(JackpotTier.Grand, step.Pop!.Tier);
                Assert.Null(step.Next);
                Assert.Equal(PitchRhythmPhase.Finished, session.Phase);
                Assert.Equal(0, session.FreeLeft);
                break;
            }

            Assert.Null(step.Pop);
        }

        // Every Mascot climbs by the two Scatters of a forced spin, so the three stand at the top on the second of seven.
        Assert.Equal(2, played);
        Assert.True(session.FreeTotal >= PitchRhythmSpin.FreeSpins);
    }

    internal static CoinBet Bet() => PitchRhythmGame.Ladder.At(BetLevel, PitchRhythmGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// What <paramref name="spins"/> paid spins return, the pool played as the store plays it. The round below is the one
    /// <see cref="PitchRhythmGame.Opened"/> and <see cref="PitchRhythmGame.FreeSpun"/> play, without their JSON.
    /// </summary>
    internal static Measured Measure(IRandomSource random, int spins)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bet = Bet();
        var pools = PitchRhythmGame.Pools;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long staked = 0;
        long paid = 0;
        long basePaid = 0;
        long cashPaid = 0;
        long freePaid = 0;
        long poolPaid = 0;
        var gifts = 0;
        var bar = 0;
        var freeRounds = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var spin = PitchRhythmSpin.Draw(random);
            if (!spin.OpensFreeGame)
            {
                bar += spin.Scatters;
                if (bar >= PitchRhythmSpin.BarFull)
                {
                    bar -= PitchRhythmSpin.BarFull;
                    if (PitchRhythmReels.DrawGift(spin.Expanded, random) is { } gift)
                    {
                        gifts++;
                        spin = PitchRhythmSpin.ReadDrawn(PitchRhythmReels.Fill(spin.Expanded, gift), MascotLevels.Start, free: false, random);
                    }
                }
            }

            paid = checked(paid + bet.Pay(spin.WonCoins));
            basePaid += bet.Pay(spin.LineCoins * spin.Multiplier);
            cashPaid += bet.Pay(spin.CashCoins);
            if (!spin.OpensFreeGame)
            {
                continue;
            }

            freeRounds++;
            var left = PitchRhythmSpin.FreeSpins;
            var levels = MascotLevels.Start;
            while (left > 0)
            {
                left--;
                var free = PitchRhythmSpin.DrawFree(random, levels);
                levels = free.Levels;
                paid = checked(paid + bet.Pay(free.WonCoins));
                freePaid += bet.Pay(free.WonCoins);
                if (free.Retriggers)
                {
                    left += PitchRhythmSpin.Retrigger;
                }

                if (free.PopsJackpot)
                {
                    pops++;
                    paid = checked(paid + pool);
                    poolPaid += pool;
                    pool = pools.Seed(JackpotTier.Grand, bet);
                    break;
                }
            }
        }

        return new Measured((double)paid / staked, freeRounds, pops, bar)
        {
            Base = basePaid / (double)staked,
            Cash = cashPaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            Gifts = gifts,
        };
    }

    internal static PitchRhythmSession Opened(CoinBet bet, PitchRhythmSpin spin, bool forced) =>
        PitchRhythmGame.Read(PitchRhythmGame.Opened(bet, spin, 0, forced, OutcomeSource.Forced, new Xoshiro(1)).State);

    internal sealed record Measured(double Rtp, int FreeRounds, int Pops, int Bar)
    {
        public double Base { get; init; }

        public double Cash { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public int Gifts { get; init; }
    }
}
