using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

/// <summary>
/// The Mậu Binh bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.3): the Mậu Binh a hand holds and the layout that makes it
/// one (<see cref="NaturalSearch"/>); three ways of arranging that always lay out a sound hand of exactly the cards dealt;
/// and — through the real settlement — that the expert takes money from the baseline and the baseline from the novice: a
/// measurement that cannot tell them apart measures nothing.
/// </summary>
public sealed class BotArrangerTests(ITestOutputHelper output)
{
    [Fact]
    public void The_search_finds_a_mau_binh_of_the_cards_alone_and_one_that_needs_its_rows()
    {
        Assert.Equal(NaturalKind.SixPairs, NaturalSearch.Find(Row("As Ac Kd Kh Qs Qc Jd Jh Ts Tc 9d 9h 2s"), FlatScoopsRules.Rules)?.Natural);

        var flushes = NaturalSearch.Find(Row("2s 3h 4d 5s 6h Kd 7s 8h Ad 9s Th Js 9h"), FlatScoopsRules.Rules);
        Assert.Equal(NaturalKind.ThreeFlushes, flushes?.Natural);
        Assert.Equal(NaturalKind.ThreeFlushes, Naturals.Of(flushes!.Rows));
        Assert.False(FlatScoopsRules.Rules.IsFouled(flushes.Rows));

        var straights = NaturalSearch.Find(Row("8c 2d 3s 9d 4c Th 5d 3h Js 6h 4s Qc 7s"), FlatScoopsRules.Rules);
        Assert.Equal(NaturalKind.ThreeStraights, straights?.Natural);
        Assert.Equal(NaturalKind.ThreeStraights, Naturals.Of(straights!.Rows));

        Assert.Null(NaturalSearch.Find(Row("2s 2c 7d 9h Js Kc 3d 3h 8s Tc Qd Ah 5s"), FlatScoopsRules.Rules));
    }

    [Fact]
    public void Every_arranger_lays_out_a_sound_hand_of_exactly_the_cards_dealt()
    {
        var random = new TestGenerator(20261028);
        IArranger[] arrangers = [new NoviceArranger(FlatScoopsRules.Rules), new BaselineArranger(FlatScoopsRules.Rules), new ExpertArranger(FlatScoopsRules.Rules, samples: 8, candidates: 6)];
        for (var deal = 0; deal < 12; deal++)
        {
            var hand = Deal.Shuffle([0, 1], random).Hands[0].Cards;
            foreach (var arranger in arrangers)
            {
                var laid = arranger.Arrange(hand, 2, random);
                Assert.Equal(hand.Select(card => card.Code).Order(), laid.Rows.Codes.Order());
                Assert.True(laid.Natural is not null || !FlatScoopsRules.Rules.IsFouled(laid.Rows), $"{arranger.GetType().Name} fouled {laid.Rows}");
            }
        }
    }

    [Fact]
    public void The_expert_takes_money_from_the_baseline_and_the_baseline_from_the_novice_by_the_real_settlement()
    {
        var expert = Duel(new ExpertArranger(FlatScoopsRules.Rules), new BaselineArranger(FlatScoopsRules.Rules), deals: 60, seed: 1);
        var baseline = Duel(new BaselineArranger(FlatScoopsRules.Rules), new NoviceArranger(FlatScoopsRules.Rules), deals: 60, seed: 2);
        output.WriteLine($"expert against the baseline: {expert:+0;-0} chi over 60 deals; the baseline against the novice: {baseline:+0;-0}");

        Assert.True(expert > 0, $"The expert lost {expert} chi to the baseline");
        Assert.True(baseline > 0, $"The baseline lost {baseline} chi to the novice");
    }

    // Seat 0's chi over the deals, both seats arranging the same deal at once, as at the table.
    private static long Duel(IArranger first, IArranger second, int deals, int seed)
    {
        var random = new TestGenerator(seed);
        long chi = 0;
        for (var deal = 0; deal < deals; deal++)
        {
            var dealt = Deal.Shuffle([0, 1], random);
            var a = first.Arrange(dealt.Hands[0].Cards, 2, random);
            var b = second.Arrange(dealt.Hands[1].Cards, 2, random);
            var settled = Settlement.Settle([new SeatPlay(0, a.Rows, a.Natural), new SeatPlay(1, b.Rows, b.Natural)], FlatScoopsRules.Rules, stake: 1, rakeBasisPoints: 0);
            chi += settled.Seats[0].Total;
        }

        return chi;
    }
}
