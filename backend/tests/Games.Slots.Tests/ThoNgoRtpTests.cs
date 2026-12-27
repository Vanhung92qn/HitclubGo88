using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Thỏ Ngố's return (docs/cong/go88/THIET-KE-SLOT-THO-NGO.md: 94.5–95.5 % with the jackpot). The paid spins run one after the
/// other on ONE board, because the gift boxes of the paid game are carried from spin to spin and from session to session — a
/// measure that started each spin from an empty board would never see a WILD column form there, which is where most of this
/// game's return is. The free round, its added spins, its ceiling and the Lucky Box's pop are played through the game's own
/// rules; the pool is kept as the store keeps it — seeded at 12,500 coins of the bet level, fed 1 % of every paid spin, paid
/// out whole and reseeded on a pop. <see cref="ThoNgoRulesTests.The_game_itself_plays_what_this_measure_plays"/> holds the loop
/// below to the real <see cref="ThoNgoGame.Spin"/> and <see cref="ThoNgoGame.Advance"/>.
/// </summary>
public sealed class ThoNgoRtpTests
{
    /// <summary>
    /// Enough that a point of return is several standard errors away. The heavy tail is a free round that fills the Lucky Box:
    /// it pays the pool, five hundred total bets, about once in forty thousand spins.
    /// </summary>
    private const int Spins = 2_000_000;

    /// <summary>Any level measures the same: the odds do not read the bet, and the pool's seed is in coins of its own level.</summary>
    private const int BetLevel = 7;

    [Fact]
    public void The_return_is_94_to_96_percent_with_the_jackpot()
    {
        var measured = Measure(new Xoshiro(96_97_632), Spins);
        Assert.InRange(measured.Rtp, 0.94, 0.96);

        // What the return is made of, so a change that moves one part is seen for what it is, and not only in the sum.
        Assert.InRange(measured.Lines, 0.83, 0.87);      // the lines of the paid spins, the WILD columns' multipliers in them
        Assert.InRange(measured.Cash, 0.070, 0.080);     // the Thập Cẩm mooncakes' hot bonus, on the grid and out of the boxes
        Assert.InRange(measured.Scatter, 0.0001, 0.001); // what four and five Scatters pay on top, which is almost nothing
        Assert.InRange(measured.Free, 0.006, 0.016);     // every free spin, the jackpot apart: 0.90 % over ten million, and noisy over two
        Assert.InRange(measured.Pool, 0.012, 0.025);     // the pools paid out: their 1 % and their seeds
        Assert.InRange(measured.FreeRounds / (double)Spins, 0.0016, 0.0025);   // three Scatters: about one spin in 500
        Assert.InRange(measured.Columns / (double)Spins, 0.068, 0.081);        // a WILD column about every fourteenth spin
        Assert.InRange(measured.Pops, 1, Spins / 20_000);
    }

    /// <summary>What the measure really came out at, printed so a tuning run reads every part at once.</summary>
    [Fact(Skip = "Reports the measure; drop the Skip by hand while the odds are being tuned.")]
    public void Report()
    {
        var measured = Measure(new Xoshiro(96_97_632), Spins);
        Assert.Fail(string.Create(
            CultureInfo.InvariantCulture,
            $"rtp {measured.Rtp:P3} | lines {measured.Lines:P3} | cash {measured.Cash:P3} | scatter {measured.Scatter:P3} | free {measured.Free:P3} | pool {measured.Pool:P3} | rounds {measured.FreeRounds} | columns {measured.Columns} | pops {measured.Pops} | maxed {measured.Maxed}"));
    }

    internal static CoinBet Bet() => ThoNgoGame.Ladder.At(BetLevel, ThoNgoGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// What <paramref name="spins"/> paid spins return, the pool played as the store plays it. The round below is the one
    /// <see cref="ThoNgoGame.Opened"/> and <see cref="ThoNgoGame.FreeSpun"/> play, without their JSON.
    /// </summary>
    internal static Measured Measure(IRandomSource random, int spins)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bet = Bet();
        var pools = ThoNgoGame.Pools;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        var ceiling = checked((long)ThoNgoSpin.MaxWinTotalBets * bet.TotalBet);
        var board = ThoNgoBoard.Empty;
        long staked = 0;
        long paid = 0;
        long linesPaid = 0;
        long cashPaid = 0;
        long scatterPaid = 0;
        long freePaid = 0;
        long poolPaid = 0;
        var columns = 0;
        var freeRounds = 0;
        var pops = 0;
        var maxed = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var spin = ThoNgoSpin.Draw(bet, board, free: false, luckyReel: -1, random);
            board = spin.After;
            columns += spin.Formed.Count;
            paid = checked(paid + spin.WonMoney);
            linesPaid += spin.LineMoney;
            cashPaid += spin.CashMoney;
            scatterPaid += spin.ScatterMoney;
            if (!spin.OpensFreeGame)
            {
                continue;
            }

            freeRounds++;
            var lucky = random.NextBelow(Reels);
            var free = ThoNgoBoard.FreeRound;
            var left = spin.FreeSpinsGiven;
            long won = 0;
            while (left > 0)
            {
                var played = ThoNgoSpin.Draw(bet, free, free: true, lucky, random);
                free = played.After;
                columns += played.Formed.Count;
                var credited = Math.Min(played.WonMoney, ceiling - won);
                won = checked(won + credited);
                paid = checked(paid + credited);
                freePaid += credited;
                left = won >= ceiling ? 0 : left - 1 + played.FreeSpinsGiven;
                if (played.PopsJackpot)
                {
                    pops++;
                    paid = checked(paid + pool);
                    poolPaid += pool;
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                if (won >= ceiling)
                {
                    maxed++;
                }
            }
        }

        return new Measured((double)paid / staked, freeRounds, pops)
        {
            Lines = linesPaid / (double)staked,
            Cash = cashPaid / (double)staked,
            Scatter = scatterPaid / (double)staked,
            Free = freePaid / (double)staked,
            Pool = poolPaid / (double)staked,
            Columns = columns,
            Maxed = maxed,
        };
    }

    internal sealed record Measured(double Rtp, int FreeRounds, int Pops)
    {
        public double Lines { get; init; }

        public double Cash { get; init; }

        public double Scatter { get; init; }

        public double Free { get; init; }

        public double Pool { get; init; }

        public int Columns { get; init; }

        public int Maxed { get; init; }
    }
}
