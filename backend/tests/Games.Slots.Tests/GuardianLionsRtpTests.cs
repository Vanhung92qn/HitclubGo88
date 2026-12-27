using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Sư Tử Hộ Vệ's return (docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md: 94–96 % with the jackpot). The paid spin, the chain of
/// respins on the growing board, the free round with the Scatters it collects, the panel's multiplier and the GRAND the
/// twentieth Scatter pours out are all played through the game's own rules; the pool is kept as the store keeps it — seeded at
/// a thousand spins of the bet level, fed its share of every paid spin, paid out whole and reseeded on a pop.
/// <see cref="GuardianLionsRulesTests.The_game_itself_plays_what_this_measure_plays"/> holds the loop below to the real
/// <see cref="GuardianLionsGame.Spin"/> and <see cref="GuardianLionsGame.Advance"/>.
/// </summary>
public sealed class GuardianLionsRtpTests
{
    /// <summary>Enough that a point of return is several standard errors away; the heavy tail is a wide GigaBlox turned Wild under the panel's ×10.</summary>
    private const int Spins = 2_000_000;

    /// <summary>Any level measures the same: the odds do not read the bet, and the pool's seed is in coins of its own level.</summary>
    private const int BetLevel = 4;

    [Fact]
    public void The_return_is_94_to_96_percent_with_the_jackpot()
    {
        var measured = Measure(new Xoshiro(97_75_634), Spins);
        Assert.InRange(measured.Rtp, 0.94, 0.96);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum. The
        // measure is 0.3524 + 0.3561 + 0.2250 + 0.0149 on this seed; the ranges are what the shape is allowed to be.
        Assert.InRange(measured.Base, 0.30, 0.40);     // the forty lines of the paid spins
        Assert.InRange(measured.Respin, 0.30, 0.40);   // every respin of the growing board
        Assert.InRange(measured.Free, 0.18, 0.28);     // every free spin, the panel's multiplier in it, without the jackpot
        Assert.InRange(measured.Pool, 0.005, 0.030);   // the pools paid out: their share and their seeds

        // A free round every 67 paid spins, of about eight spins; a respin on two spins in three; the GRAND about once in
        // 200,000 paid spins, which a seed of a thousand bets needs if its share is to stay near one point.
        Assert.InRange(measured.FreeRounds / (double)Spins, 0.008, 0.025);
        Assert.InRange(measured.FreeSpins / (double)measured.FreeRounds, 5.0, 12.0);
        Assert.InRange(measured.Respins / (double)Spins, 0.4, 0.9);
        Assert.InRange(measured.Pops, 1, Spins / 50_000);
    }

    internal static CoinBet Bet() => GuardianLionsGame.Ladder.At(BetLevel, GuardianLionsGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// What <paramref name="spins"/> paid spins return, the pool played as the store plays it. The chain below is the one
    /// <see cref="GuardianLionsGame.Opened"/>, <see cref="GuardianLionsGame.Advance"/> and
    /// <see cref="GuardianLionsGame.FreeSpun"/> play, without their JSON.
    /// </summary>
    internal static Measured Measure(IRandomSource random, int spins)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bet = Bet();
        var pools = GuardianLionsGame.Pools;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long staked = 0;
        long paid = 0;
        long basePaid = 0;
        long respinPaid = 0;
        long freePaid = 0;
        long poolPaid = 0;
        var respins = 0;
        var freeRounds = 0;
        var freeSpins = 0L;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));

            var spin = GuardianLionsSpin.Draw(random, ShortBoard);
            paid = checked(paid + bet.Pay(spin.WonCoins));
            basePaid += bet.Pay(spin.WonCoins);
            var collected = spin.Scatters;
            var owed = spin.Scatters >= GuardianLionsSpin.ScattersForFreeGame;
            while (spin.EarnsRespin)
            {
                respins++;
                spin = GuardianLionsSpin.Draw(random, spin.RowSize + 1);
                paid = checked(paid + bet.Pay(spin.WonCoins));
                respinPaid += bet.Pay(spin.WonCoins);
                collected += spin.Scatters;
                owed |= spin.Scatters >= GuardianLionsSpin.ScattersForFreeGame;
            }

            if (!owed)
            {
                continue;
            }

            freeRounds++;
            var left = collected;
            var held = 0;
            var popped = false;
            while (left > 0)
            {
                left--;
                freeSpins++;
                var free = GuardianLionsSpin.DrawFree(random, held);
                held += free.Scatters;
                left += free.Scatters;
                paid = checked(paid + bet.Pay(free.WonCoins));
                freePaid += bet.Pay(free.WonCoins);
                if (popped || held < GuardianLionsSpin.ScattersForJackpot)
                {
                    continue;
                }

                popped = true;
                pops++;
                paid = checked(paid + pool);
                poolPaid += pool;
                pool = pools.Seed(JackpotTier.Grand, bet);
            }
        }

        return new Measured((double)paid / staked, freeRounds, pops, respins)
        {
            Base = basePaid / (double)staked,
            Respin = respinPaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            FreeSpins = freeSpins,
        };
    }

    internal sealed record Measured(double Rtp, int FreeRounds, int Pops, int Respins)
    {
        public double Base { get; init; }

        public double Respin { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public long FreeSpins { get; init; }
    }
}
