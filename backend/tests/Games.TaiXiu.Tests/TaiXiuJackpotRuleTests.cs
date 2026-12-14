using Games.TaiXiu.Classic;

namespace Games.TaiXiu.Tests;

/// <summary>
/// Tài Xỉu's virtual jackpot rule (docs/THIET-KE-HU.md §13.8): the pattern a pop lays on each side, the one number a round adds to
/// the pool from, and the property the close's jackpot step stands on — balancing (each bet's refund, each player's matched part)
/// does not depend on the dice, so the step may share a pop by what was matched before the dice are known.
/// </summary>
public sealed class TaiXiuJackpotRuleTests
{
    private const int TwoPercent = 200;

    [Fact]
    public void A_pop_on_tai_lays_six_six_six_and_on_xiu_one_one_one()
    {
        Assert.Equal(new Dice(6, 6, 6), TaiXiuClassicJackpotRule.DiceFor(1));
        Assert.Equal(new Dice(1, 1, 1), TaiXiuClassicJackpotRule.DiceFor(2));
        Assert.Equal(Side.Tai, TaiXiuClassicJackpotRule.DiceFor(1).Winner);
        Assert.Equal(Side.Xiu, TaiXiuClassicJackpotRule.DiceFor(2).Winner);
        Assert.Equal([6, 6, 6], TaiXiuClassicJackpotRule.ResultsFor(1));
        Assert.Equal([1, 1, 1], TaiXiuClassicJackpotRule.ResultsFor(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void Any_other_gate_is_a_fault(int gate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicJackpotRule.DiceFor(gate));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicJackpotRule.ResultsFor(gate));
    }

    [Fact]
    public void The_contribution_base_is_every_matched_coin_of_both_sides()
    {
        // Tài 100,000 against Xỉu 60,000 + 50,000: the last Xỉu bet gets 10,000 back; 100,000 matched each side — 200,000 in all.
        var outcome = RoundRules.Resolve(
            [new PlacedBet(1, 11, Side.Tai, 100_000), new PlacedBet(2, 12, Side.Xiu, 60_000), new PlacedBet(3, 13, Side.Xiu, 50_000)],
            new Dice(2, 5, 6),
            TwoPercent);

        Assert.Equal(200_000, TaiXiuClassicJackpotRule.ContributionBase(outcome));
        // Nobody on one side: nothing matched, nothing added.
        Assert.Equal(0, TaiXiuClassicJackpotRule.ContributionBase(RoundRules.Resolve([new PlacedBet(1, 11, Side.Tai, 100_000)], new Dice(2, 5, 6), TwoPercent)));
        Assert.Equal(0, TaiXiuClassicJackpotRule.ContributionBase(RoundRules.Resolve([], new Dice(2, 5, 6), TwoPercent)));
    }

    /// <summary>
    /// For random rounds (a fixed seed), every one of the 216 dice gives the same refunds, the same matched part to every player, and
    /// the same contribution base — twice the round's matched total — as any other.
    /// </summary>
    [Fact]
    public void Balancing_gives_every_bet_the_same_refund_and_every_player_the_same_match_whatever_the_dice()
    {
        var random = new Random(20261214);
        var allDice = (from a in Enumerable.Range(1, 6) from b in Enumerable.Range(1, 6) from c in Enumerable.Range(1, 6) select new Dice(a, b, c)).ToList();
        Assert.Equal(216, allDice.Count);
        var roundsWithRefunds = 0;
        for (var round = 0; round < 300; round++)
        {
            var bets = new List<PlacedBet>();
            var sides = new Dictionary<long, Side>();
            var count = random.Next(0, 25);
            for (var i = 0; i < count; i++)
            {
                var player = random.Next(1, 12);
                var side = sides.TryGetValue(player, out var taken) ? taken : sides[player] = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
                bets.Add(new PlacedBet(i + 1, player, side, random.Next(1, 500) * 1_000L));
            }

            var first = RoundRules.Resolve(bets, allDice[0], TwoPercent);
            roundsWithRefunds += first.Refunds.Count > 0 ? 1 : 0;
            Assert.Equal(2 * first.Matched, TaiXiuClassicJackpotRule.ContributionBase(first));
            foreach (var dice in allDice)
            {
                var outcome = RoundRules.Resolve(bets, dice, TwoPercent);
                Assert.Equal(first.Refunds, outcome.Refunds);
                Assert.Equal(first.Matched, outcome.Matched);
                Assert.Equal(
                    first.Players.Select(p => (p.PlayerId, p.Side, p.Stake, p.Refund, p.Matched)),
                    outcome.Players.Select(p => (p.PlayerId, p.Side, p.Stake, p.Refund, p.Matched)));
                Assert.Equal(TaiXiuClassicJackpotRule.ContributionBase(first), TaiXiuClassicJackpotRule.ContributionBase(outcome));
            }
        }

        // The rounds did balance something: refunds were there to compare.
        Assert.True(roundsWithRefunds > 100, $"{roundsWithRefunds} round(s) with refunds.");
    }
}
