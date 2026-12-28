using Games.Slots.Aztec;
using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// Kho Báu Aztec's return (docs/cong/go88/THIET-KE-SLOT-AZTEC.md: 95 % at every bet level, bought spins included). The whole
/// session is played through the game's own <see cref="AztecGame.Spin"/> and <see cref="AztecGame.Advance"/> — the cascade,
/// the tall boxes, the multiplier and the free round all come out of the rules themselves, so there is no second reading of
/// them here to drift from the first. It has no jackpot, so there is no pool in the measure either.
/// </summary>
public sealed class AztecRtpTests
{
    /// <summary>
    /// 🔴 Many more spins than the other slots of the family measure with, and the band below is still a POINT wide rather
    /// than half of one: the free round is worth some fifty times the bet and comes one spin in a hundred and forty, so one
    /// round's standard deviation is about 155 × bet and the mean of a million spins still carries ±0.6 of a point. A band
    /// of ±0.5 at any sample this side of fifty million would be the seed's luck, not a measurement. The draws are a fixed
    /// seed's, so the number is the same on every machine: the band catches a change in <see cref="AztecOdds"/>, and the
    /// pieces below it — each far quieter than the total — say which way one moved. What the runs of the record measured:
    /// docs/cong/go88/THIET-KE-SLOT-AZTEC.md §4.
    /// </summary>
    private const int Spins = 1_000_000;

    /// <summary>A bought session is a whole free round, some eighteen times the work of a spin — but every one of them opens the round, so far fewer are needed.</summary>
    private const int BoughtSpins = 100_000;

    [Fact]
    public void The_return_is_ninety_four_to_ninety_six_percent()
    {
        var measured = Measure(new Xoshiro(63_5_001), Spins, 7);
        Assert.True(measured.Rtp is >= 0.94 and <= 0.96, measured.Report("plain"));

        // The two pieces the total is made of, each in a band of its own and each measured far more sharply than it: what a
        // spin pays on its own is two thirds of the return and barely moves, and how often a round opens is a count of some
        // seven thousand. A change in AztecOdds then says WHICH of the two it moved.
        Assert.InRange(measured.Base, 0.58, 0.62);
        Assert.InRange(measured.Trigger, 0.0066, 0.0074);

        // 🔴 Both brakes are brakes, not rules: no session of the run was cut short by either, so nothing in the numbers
        // above is a cascade or a payment that was clipped.
        Assert.True(measured.Longest < AztecOdds.MostCascades, measured.Report("plain: the cascade brake fired"));
        Assert.Equal(0, measured.Capped);
    }

    /// <summary>
    /// The bought round returns the same 95 %. 🔴 Unlike Khủng Long's, this price is NOT measured — the client shows the
    /// player <c>50 × bet</c> and refuses the purchase against it (T785/C6_AZTEC_PopupFeatureBuy.ts:43, :56) — so the odds
    /// are what had to be chosen to make 50 a fair price. The failure message carries the price the measure asks for, which
    /// is how far <see cref="AztecOdds"/> has to move. A bought run needs no composite: every spin of it opens a round, so
    /// what the round pays IS what the run pays.
    /// </summary>
    [Fact]
    public void A_bought_round_returns_ninety_five_percent()
    {
        var measured = Measure(new Xoshiro(63_5_002), BoughtSpins, 7, AztecGame.BuyExtraLevel);

        // Every bought session opens its round: that is what was paid for, and nothing in the rules may take it away.
        Assert.Equal(BoughtSpins, measured.FreeRounds);
        Assert.True(measured.Rtp is >= 0.94 and <= 0.96, measured.Report("bought"));

        // 🔴 The price the measure asks for, worked out here and compared with the 50 the client charges: a round pays this
        // much, 95 % of it costs that much, and the two must be the same number. A band of a bet either way, which is about
        // two standard errors of a round's mean at this many of them.
        var priced = (measured.Base + measured.FreeValue) / 0.95;
        Assert.True(Math.Abs(priced - AztecGame.BuyPrice) <= 1.0, measured.Report("bought: the price has moved"));
    }

    /// <summary>
    /// Every bet level returns the same: nothing in the rules reads the bet, and a coin is a coin at every level. Far fewer
    /// spins a level than the measure above, so the band is only wide enough to catch a level that is priced wrongly.
    /// </summary>
    [Fact]
    public void Every_bet_level_returns_the_same()
    {
        foreach (var betLevel in Enumerable.Range(1, AztecGame.Ladder.Coins.Count))
        {
            var measured = Measure(new Xoshiro((ulong)(635_000 + betLevel)), 20_000, betLevel);
            Assert.True(measured.Rtp is >= 0.70 and <= 1.30, measured.Report($"bet level {betLevel}"));
        }
    }

    /// <summary>What a run of paid spins staked and what it paid back, with the pieces that make it up.</summary>
    /// <param name="AwardedSpins">
    /// The free spins the rounds of the run were OPENED with, added up — what a retrigger went on to add is not in it, so
    /// dividing by <see cref="FreeRounds"/> gives the ten a bought round starts with, or the ten-and-a-bit a natural one does.
    /// </param>
    internal sealed record Measured(
        int Spins,
        long Staked,
        long Paid,
        long FreePaid,
        int FreeRounds,
        int AwardedSpins,
        int Steps,
        int WinningSteps,
        int Longest,
        int MostMultiplier,
        int Capped,
        long Bet)
    {
        public double Rtp => Paid / (double)Staked;

        /// <summary>What a spin pays on its own, the free round left out — the quiet half of the return.</summary>
        public double Base => (Paid - FreePaid) / (double)Staked;

        /// <summary>How often a spin opens a free round.</summary>
        public double Trigger => FreeRounds / (double)Spins;

        /// <summary>What one round pays, in bets.</summary>
        public double FreeValue => FreeRounds == 0 ? 0 : FreePaid / (double)FreeRounds / Bet;

        /// <summary>How many spins a round of this run was opened with.</summary>
        public double MeanAwarded => FreeRounds == 0 ? 0 : AwardedSpins / (double)FreeRounds;

        /// <summary>Everything a tuning run needs, in one line: what moved, and which way.</summary>
        public string Report(string what) =>
            $"{what}: RTP {Rtp:P3} over {Spins:N0} spins · base {Base:F4} × bet · free round {FreeValue:F2} × bet "
            + $"off {MeanAwarded:F2} spins · trigger 1 in {(Trigger > 0 ? 1 / Trigger : 0):N0} ({Trigger:P3}) "
            + $"· a fair buy would be {(Base + FreeValue) / 0.95:N1} × bet, the client charges {AztecGame.BuyPrice} "
            + $"· {Steps / (double)Spins:F2} steps a spin, {WinningSteps / (double)Steps:P1} of them paid "
            + $"· longest cascade {Longest}, highest multiplier {MostMultiplier}, {Capped} session(s) hit the ceiling";
    }

    internal static Measured Measure(IRandomSource random, int spins, int betLevel, int? extraLevel = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        var game = new AztecGame();
        var bet = AztecGame.Ladder.At(betLevel, extraLevel ?? AztecGame.PlainExtraLevel)!.Value;
        long staked = 0;
        long paid = 0;
        long freePaid = 0;
        var freeRounds = 0;
        var awarded = 0;
        var steps = 0;
        var winning = 0;
        var longest = 0;
        var most = 0;
        var capped = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var opened = 0;
            while (true)
            {
                var after = AztecGame.Read(step.State);
                steps++;
                paid = checked(paid + step.Won);
                if (step.Won > 0)
                {
                    winning++;
                }

                if (after.Free)
                {
                    freePaid = checked(freePaid + step.Won);
                }

                // The first step of the session that knows of a round is the one that opened it, and what it knows then is
                // what the Scatters bought; a retrigger raises FreeTotal later and must not be counted as an opening.
                if (opened == 0)
                {
                    opened = after.FreeTotal;
                }

                longest = Math.Max(longest, after.Cascades);
                most = Math.Max(most, after.Multiplier);
                if (step.Next is not { } next)
                {
                    if (opened > 0)
                    {
                        freeRounds++;
                        awarded += opened;
                    }

                    if (after.WonCoins >= AztecOdds.MostSessionCoins)
                    {
                        capped++;
                    }

                    break;
                }

                step = game.Advance(step.State, next, 0, random)
                    ?? throw new InvalidOperationException($"A session of Kho Báu Aztec that would not take the {next} it asked for.");
            }
        }

        return new Measured(
            spins, staked, paid, freePaid, freeRounds, awarded, steps, winning, longest, most, capped, bet.Coin * AztecGame.CoinsASpin);
    }
}
