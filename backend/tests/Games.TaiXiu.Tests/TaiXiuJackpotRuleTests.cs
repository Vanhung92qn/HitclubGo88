using System.Globalization;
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

    /// <summary>
    /// The rules image, every case: all 216 dice against every count of bets from 0 to 5 on each side. 1-1-1 pops Xỉu when Xỉu's bets
    /// are even and more than none, 6-6-6 pops Tài on the same terms, whatever the other side holds; nothing else ever pops.
    /// </summary>
    [Fact]
    public void A_round_pops_only_on_one_one_one_with_xiu_bets_even_or_six_six_six_with_tai_bets_even()
    {
        var checkedCases = 0;
        var pops = new Dictionary<int, int>();
        foreach (var dice in from a in Enumerable.Range(1, 6) from b in Enumerable.Range(1, 6) from c in Enumerable.Range(1, 6) select new Dice(a, b, c))
        {
            for (var tai = 0; tai <= 5; tai++)
            {
                for (var xiu = 0; xiu <= 5; xiu++)
                {
                    int? expected = (dice.First, dice.Second, dice.Third) switch
                    {
                        (1, 1, 1) when xiu is 2 or 4 => 2,
                        (6, 6, 6) when tai is 2 or 4 => 1,
                        _ => null,
                    };
                    var gate = TaiXiuClassicJackpotRule.GateByRule(dice, tai, xiu);
                    Assert.True(expected == gate, $"{dice.First}-{dice.Second}-{dice.Third}, Tài {tai}, Xỉu {xiu}: {gate?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
                    if (gate is { } popped)
                    {
                        Assert.Equal(TaiXiuClassicJackpotRule.DiceFor(popped), dice);
                        pops[popped] = pops.GetValueOrDefault(popped) + 1;
                    }

                    checkedCases++;
                }
            }
        }

        Assert.Equal(216 * 36, checkedCases);
        // Each pattern pops on 2 Xỉu (or Tài) counts of the 6, whatever the other side's 6: 12 cases each.
        Assert.Equal(12, pops[1]);
        Assert.Equal(12, pops[2]);
    }

    [Theory]
    [InlineData(1, 1, 1, 0, 1_000, 2)]
    [InlineData(1, 1, 1, 1, 9_998, 2)]
    [InlineData(1, 1, 1, 7, 9_999, null)]
    [InlineData(6, 6, 6, 20_000, 3, 1)]
    [InlineData(6, 6, 6, 19_999, 0, null)]
    [InlineData(2, 2, 2, 2, 2, null)]
    [InlineData(5, 5, 5, 4, 4, null)]
    [InlineData(1, 1, 6, 2, 2, null)]
    public void Large_counts_pop_by_their_parity_alone(int first, int second, int third, int taiBets, int xiuBets, int? gate) =>
        Assert.Equal(gate, TaiXiuClassicJackpotRule.GateByRule(new Dice(first, second, third), taiBets, xiuBets));

    [Fact]
    public void A_negative_count_is_a_fault()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicJackpotRule.GateByRule(new Dice(1, 1, 1), -1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicJackpotRule.GateByRule(new Dice(1, 1, 1), 2, -2));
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
