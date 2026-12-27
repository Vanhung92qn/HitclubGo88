using Games.Slots.Cc30;
using Games.Slots.KhungLong;

namespace Games.Slots.Tests;

/// <summary>
/// Khủng Long's return (docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md: 95 % at every bet level). The whole session is played
/// through the game's own <see cref="KhungLongGame.Spin"/> and <see cref="KhungLongGame.Advance"/> — the cascade, the food
/// levels, the growing board, the flower bar and the free round all come out of the rules themselves, so there is no second
/// reading of them here to drift from the first. It has no jackpot, so there is no pool in the measure either.
/// </summary>
public sealed class KhungLongRtpTests
{
    /// <summary>
    /// Enough that a point of return is several standard errors away; the heavy tails are the ×99 multiplier and the free
    /// round, which is one spin in sixty and a quarter of the return. The draws are a fixed seed's, so the number below is
    /// exact and the same on every machine: the band is there to catch a change in <see cref="KhungLongOdds"/>, not noise.
    /// </summary>
    private const int Spins = 400_000;

    [Fact]
    public void The_return_is_94_and_a_half_to_95_and_a_half_percent()
    {
        var measured = Measure(new Xoshiro(98_09_633), Spins, 7);
        Assert.InRange(measured.Rtp, 0.945, 0.955);
        Assert.InRange(measured.FreeRounds / (double)Spins, 0.012, 0.022);

        // 🔴 The two brakes are brakes, not rules: the longest session of the run stays well under the point where boards
        // stop being fed, so nothing in the measure above is a cascade that was cut short.
        Assert.True(
            measured.Longest < KhungLongOdds.CalmAfter,
            $"The longest session took {measured.Longest} respins, and feeding stops at {KhungLongOdds.CalmAfter}.");
    }

    /// <summary>
    /// Every bet level returns the same: nothing in the rules reads the bet, and a coin is a coin at every level. Fewer spins
    /// a level than the measure above, so the band is wider.
    /// </summary>
    [Fact]
    public void Every_bet_level_returns_the_same()
    {
        foreach (var betLevel in Enumerable.Range(1, KhungLongGame.Ladder.Coins.Count))
        {
            var measured = Measure(new Xoshiro((ulong)(9_809_000 + betLevel)), 20_000, betLevel);
            Assert.InRange(measured.Rtp, 0.85, 1.05);
        }
    }

    /// <summary>What a run of paid spins staked and what it paid back, with the pieces that make it up.</summary>
    internal sealed record Measured(
        long Staked, long Paid, long FoodPaid, long MultiplierPaid, long FreePaid, int FreeRounds, int Respins, int Grown, int Rewards, int Longest)
    {
        public double Rtp => Paid / (double)Staked;
    }

    internal static Measured Measure(IRandomSource random, int spins, int betLevel, bool detail = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var game = new KhungLongGame();
        var bet = KhungLongGame.Ladder.At(betLevel, KhungLongGame.Ladder.FirstExtraKey)!.Value;
        long staked = 0;
        long paid = 0;
        long food = 0;
        long multipliers = 0;
        long free = 0;
        var freeRounds = 0;
        var respins = 0;
        var grown = 0;
        var rewards = 0;
        var longest = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var opened = false;

            while (true)
            {
                // Reading the step's own JSON back is what the frames do, not what the store does; the measure only needs
                // what was paid. The pieces of the return are read only when a tuning run asks for them.
                paid = checked(paid + step.Won);
                if (detail)
                {
                    var shown = KhungLongGame.ReadShown(step.Shown);
                    food += bet.Pay(shown.Stage.Pays.Sum(pay => pay.Coins));
                    multipliers += bet.Pay(shown.Stage.MultiplierCoins);
                    if (shown.Stage.Free)
                    {
                        free = checked(free + step.Won);
                    }

                    rewards += shown.Stage.Rewards.Count;
                }

                if (step.Next is not { } next)
                {
                    var after = KhungLongGame.Read(step.State);
                    respins += after.Respins;
                    longest = Math.Max(longest, after.Respins);
                    grown += after.Size > KhungLongSymbols.FirstSize ? 1 : 0;
                    opened = after.FreeTotal > 0;
                    break;
                }

                step = game.Advance(step.State, next, 0, random)
                    ?? throw new InvalidOperationException($"A session of Khủng Long that would not take the {next} it asked for.");
            }

            if (opened)
            {
                freeRounds++;
            }
        }

        return new Measured(staked, paid, food, multipliers, free, freeRounds, respins, grown, rewards, longest);
    }
}
