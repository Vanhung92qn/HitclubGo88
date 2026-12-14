using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Tài Xỉu bots' betting plan (P7a, driven by the room's settings since P7c): the bots are their few per cent of the
/// room's names at the hour — as many as are in Tài Xỉu at most — one, two or three stakes each, a side kept for the round,
/// all landing inside the betting window; and a regular bot stakes what a crowd name does on average, a whale ten times
/// that, every stake shaped like a person's.
/// </summary>
public sealed class TaiXiuBotPlanTests
{
    private static readonly RoundParameters Round = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

    private static CrowdSettings Settings(int peakBettors = 2_500, long peakStake = 750_000_000, short[]? hours = null) =>
        new(100, true, peakBettors, peakStake, hours ?? [.. Enumerable.Repeat((short)100, 24)], 8, 2_500, 10_000_000, 5_000_000_000,
            500_000_000, 40, 3_000, DateTimeOffset.UnixEpoch, "test");

    [Fact]
    public void The_bots_are_their_share_of_the_rooms_names_and_every_placement_obeys_the_rules()
    {
        var rng = new Random(20261011);
        for (var round = 0; round < 200; round++)
        {
            var plan = TaiXiuClassicBotPlan.ForRound(Round, rosterSize: 2_000, localHour: 21, Settings(), rng);

            // 5 % of 2,500 names, ± 8 %.
            var byBettor = plan.Placements.GroupBy(p => p.Bettor).ToList();
            Assert.InRange(byBettor.Count, 114, 136);
            foreach (var bettor in byBettor)
            {
                Assert.InRange(bettor.Count(), 1, 3);                 // one, two or three stakes
                Assert.Single(bettor.Select(p => p.Side).Distinct()); // one side for the whole round
            }

            Assert.All(plan.Placements, placement => Assert.InRange(placement.Delay, TimeSpan.Zero, Round.Betting));
            Assert.Equal(CrowdPlan.MeanShare(Settings()), plan.RegularMean);
        }
    }

    [Fact]
    public void The_bots_follow_the_rooms_day_and_never_outnumber_the_roster()
    {
        var hours = Enumerable.Repeat((short)100, 24).ToArray();
        hours[5] = 28;
        hours[3] = 0;

        Assert.InRange(TaiXiuClassicBotPlan.ForRound(Round, 2_000, 5, Settings(hours: hours), new Random(1)).Placements.Select(p => p.Bettor).Distinct().Count(), 30, 40);
        Assert.Empty(TaiXiuClassicBotPlan.ForRound(Round, 2_000, 3, Settings(hours: hours), new Random(1)).Placements);
        Assert.True(TaiXiuClassicBotPlan.ForRound(Round, rosterSize: 5, localHour: 20, Settings(), new Random(1)).Placements.Select(p => p.Bettor).Distinct().Count() <= 5);
        Assert.Empty(TaiXiuClassicBotPlan.ForRound(Round, rosterSize: 0, localHour: 20, Settings(), new Random(1)).Placements);
        Assert.Empty(TaiXiuClassicBotPlan.ForRound(Round, rosterSize: 100, localHour: 20, Settings(peakBettors: 0), new Random(1)).Placements);
    }

    [Fact]
    public void Both_sides_are_played_over_many_rounds()
    {
        var rng = new Random(7);
        var sides = Enumerable.Range(0, 20)
            .SelectMany(_ => TaiXiuClassicBotPlan.ForRound(Round, 2_000, 20, Settings(), rng).Placements)
            .Select(p => p.Side)
            .Distinct()
            .ToList();
        Assert.Contains(Side.Tai, sides);
        Assert.Contains(Side.Xiu, sides);
    }

    /// <summary>
    /// The room's money is one knob: a regular bot stakes about what a crowd name does, a mid ten times, a whale a hundred —
    /// ~50 million a bet at the owner's 750 million, so the day's top is a race of big players — each stake within the
    /// round's minimum and four times its tier's mean, odd to the coin about as often as a person's; and each tier's wallet
    /// holds what it stakes.
    /// </summary>
    [Fact]
    public void A_bots_stake_is_its_tiers_share_of_the_rooms_money_shaped_like_a_persons()
    {
        var random = new Random(3);
        var mean = CrowdPlan.MeanShare(Settings()); // 2 × 750M / (2,500 × 1.2) = 500K
        Assert.Equal(500_000, mean);

        foreach (var (persona, times) in new[] { (BotPersona.Regular, 1L), (BotPersona.Mid, 10L), (BotPersona.Whale, 100L) })
        {
            var stakes = Enumerable.Range(0, 20_000).Select(_ => BotPersonas.HumanStake(persona, mean, 1_000, random)).ToList();
            Assert.All(stakes, stake => Assert.InRange(stake, 1_000, mean * times * 4));
            Assert.InRange(stakes.Average(), mean * times * 0.6, mean * times * 1.2);
            // To the last coin (an all-in, a typed amount), nearly half the time: never all of them round thousands.
            Assert.InRange(stakes.Count(stake => stake % 1_000 != 0) * 100 / stakes.Count, 30, 50);
        }

        // A whale's wallet: under 400 million (twice its 200 million cap) it is topped up to 2 billion; a regular keeps the
        // host's 10 / 100 million.
        Assert.Equal((400_000_000L, 2_000_000_000L), BotPersonas.TaiXiuWallet(BotPersona.Whale, mean, 10_000_000, 100_000_000));
        Assert.Equal((10_000_000L, 100_000_000L), BotPersonas.TaiXiuWallet(BotPersona.Regular, mean, 10_000_000, 100_000_000));
        Assert.Equal((40_000_000L, 200_000_000L), BotPersonas.TaiXiuWallet(BotPersona.Mid, mean, 10_000_000, 100_000_000));
    }

    [Fact]
    public void Bots_are_disabled_unless_turned_on()
    {
        Assert.False(TaiXiuBotOptions.FromConfiguration(new ConfigurationBuilder().Build()).Enabled);
    }
}
