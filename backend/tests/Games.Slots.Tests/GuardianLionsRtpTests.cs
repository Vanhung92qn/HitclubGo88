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

    /// <summary>The one run both facts read: two million paid spins are four minutes, and the price of a purchase is measured on the same chains.</summary>
    private static readonly Lazy<Measured> Run = new(() => Measure(new Xoshiro(97_75_634), Spins));

    [Fact]
    public void The_return_is_94_to_96_percent_with_the_jackpot()
    {
        var measured = Run.Value;
        Assert.InRange(measured.Rtp, 0.94, 0.96);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum. The
        // measure is 0.2787 + 0.3632 + 0.2921 + 0.0176 on this seed; the ranges are what the shape is allowed to be.
        Assert.InRange(measured.Base, 0.24, 0.32);     // the forty lines of the paid spins
        Assert.InRange(measured.Respin, 0.32, 0.40);   // every respin of the growing board
        Assert.InRange(measured.Free, 0.25, 0.34);     // every free spin, the panel's multiplier in it, without the jackpot
        Assert.InRange(measured.Pool, 0.010, 0.028);   // the pools paid out: their share and their seeds

        // A free round every 31 paid chains, of about eight spins; a respin on four spins in five; the GRAND about once in
        // 125,000 paid spins, so a seed of a thousand bets adds about half a point to the pool's one.
        Assert.InRange(measured.FreeRounds / (double)Spins, 0.025, 0.042);
        Assert.InRange(measured.FreeSpins / (double)measured.FreeRounds, 6.0, 10.0);
        Assert.InRange(measured.Respins / (double)Spins, 0.65, 0.95);
        Assert.InRange(measured.Pops, 4, Spins / 50_000);
    }

    /// <summary>
    /// What the Buy Feature returns for its 360 coins: the round a purchase opens is the round the game opens by itself, so
    /// it is measured on the chains of the run above whose paid spin showed the five Scatters - 28,000 or so of two million -
    /// and the price was chosen from that mean (docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md section 5). The pool is counted as
    /// the store keeps it: a hundredth of the price staked, and the seed of each pop.
    /// </summary>
    [Fact]
    public void A_bought_round_returns_about_95_percent_for_its_nine_spins()
    {
        var measured = Run.Value;
        var bought = GuardianLionsGame.Ladder.At(BetLevel, GuardianLionsGame.BoughtLevel)!.Value;
        Assert.Equal(9 * Bet().TotalBet, bought.TotalBet);

        // Enough chains for the mean to mean something: about one paid spin in seventy-two opens the round.
        Assert.InRange(measured.BoughtChains, 20_000, 40_000);

        var mean = measured.BoughtCoins / (double)measured.BoughtChains;
        var seed = GuardianLionsGame.Pools.Seed(JackpotTier.Grand, bought) / (double)bought.Coin;
        var pool = (GuardianLionsGame.Pools.Contribution(JackpotTier.Grand, bought) / (double)bought.Coin)
            + (measured.BoughtPops / (double)measured.BoughtChains * seed);

        // 333.5 coins of lines, respins and free spins, and 8.4 of the pool, against the 360 the purchase costs: 0.9497 on
        // this seed. The band is wider than the measure because a purchase is one heavy-tailed draw, not two million.
        Assert.InRange(mean, 300.0, 370.0);
        Assert.InRange((mean + pool) / GuardianLionsGame.BoughtCoins, 0.93, 0.97);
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
        var boughtChains = 0;
        var boughtCoins = 0L;
        var boughtPops = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));

            var spin = GuardianLionsSpin.Draw(random, ShortBoard);
            paid = checked(paid + bet.Pay(spin.WonCoins));
            basePaid += bet.Pay(spin.WonCoins);
            var collected = spin.Scatters;
            var owed = spin.Scatters >= GuardianLionsSpin.ScattersForFreeGame;

            // A chain whose paid spin opened the round is exactly what a purchase draws
            // (GuardianLionsSpin.DrawBought), so the price is measured on these without a run of its own.
            var bought = owed;
            var chainCoins = spin.WonCoins;
            while (spin.EarnsRespin)
            {
                respins++;
                spin = GuardianLionsSpin.Draw(random, spin.RowSize + 1);
                paid = checked(paid + bet.Pay(spin.WonCoins));
                respinPaid += bet.Pay(spin.WonCoins);
                collected += spin.Scatters;
                chainCoins += spin.WonCoins;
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
                chainCoins += free.WonCoins;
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

            if (bought)
            {
                boughtChains++;
                boughtCoins = checked(boughtCoins + chainCoins);
                boughtPops += popped ? 1 : 0;
            }
        }

        return new Measured((double)paid / staked, freeRounds, pops, respins)
        {
            Base = basePaid / (double)staked,
            Respin = respinPaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            FreeSpins = freeSpins,
            BoughtChains = boughtChains,
            BoughtCoins = boughtCoins,
            BoughtPops = boughtPops,
        };
    }

    internal sealed record Measured(double Rtp, int FreeRounds, int Pops, int Respins)
    {
        public double Base { get; init; }

        public double Respin { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public long FreeSpins { get; init; }

        /// <summary>The chains whose paid spin opened the free round: what a bought spin draws.</summary>
        public int BoughtChains { get; init; }

        /// <summary>What those chains paid in coins, the pool left out.</summary>
        public long BoughtCoins { get; init; }

        /// <summary>How many of them poured the GRAND out.</summary>
        public int BoughtPops { get; init; }
    }
}
