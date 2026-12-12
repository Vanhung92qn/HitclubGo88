using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// The shapes and what beats what — the rule sheet (lc_sam.png) and the client's own answers (Sam_CardLib.ts); the corpus
/// of tools/sam-diff checks the same against the client's code itself, on far more cases.
/// </summary>
public sealed class CombinationTests
{
    [Theory]
    [InlineData("3s", CombinationKind.SingleCard, 3)]
    [InlineData("2h", CombinationKind.SingleCard, 15)]
    [InlineData("5s 5h", CombinationKind.Pair, 5)]
    [InlineData("2s 2d", CombinationKind.Pair, 15)]
    [InlineData("7s 7c 7d", CombinationKind.Triple, 7)]
    [InlineData("9s 9c 9d 9h", CombinationKind.FourOfAKind, 9)]
    [InlineData("As 2s 3s", CombinationKind.Straight, 1)]
    [InlineData("2s 3h 4c", CombinationKind.Straight, 2)]
    [InlineData("3s 4s 5s", CombinationKind.Straight, 3)]
    [InlineData("Js Qd Kc", CombinationKind.Straight, 11)]
    [InlineData("Qs Kh Ac", CombinationKind.Straight, 12)]
    [InlineData("10s Jh Qc Kd Ah", CombinationKind.Straight, 10)]
    [InlineData("As 2h 3c 4d 5h 6s 7c 8d 9h 10s", CombinationKind.Straight, 1)]
    [InlineData("5s 6h 7c 8d 9h 10s Jc Qd Kh As", CombinationKind.Straight, 5)]
    [InlineData("3s 3c 3d 3h 5s 5c 5d 5h", CombinationKind.TwoFoursOfAKind, 3)]
    [InlineData("Ks Kc Kd Kh 2s 2c 2d 2h", CombinationKind.TwoFoursOfAKind, 13)]
    public void A_shape_is_classified_with_the_value_it_is_compared_by(string cards, CombinationKind kind, int lowValue)
    {
        var combination = Combo(cards);
        Assert.Equal(kind, combination.Kind);
        Assert.Equal(lowValue, combination.LowValue);
        Assert.Equal(Cards(cards), combination.Cards);
    }

    [Theory]
    [InlineData("Ks Ah 2c")] // "K-A-2": the run never goes round.
    [InlineData("As 3s 4s")] // the ace read low needs the two after it
    [InlineData("Qs Ks As 2s")]
    [InlineData("5s 6h")] // two cards are no straight
    [InlineData("3s 3h 4c")]
    [InlineData("3s 4s 4h 5c")]
    [InlineData("3s 3c 3d 3h 5s")]
    [InlineData("3s 3c 3d 3h 5s 5c 5d")]
    [InlineData("3s 3c 4d 4h 5s 5c")] // no pair-straights in Sâm
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h 5s 5c 5d 5h")]
    public void Cards_that_make_no_shape_are_no_combination(string cards) =>
        Assert.Null(Combination.Classify(Cards(cards)));

    [Fact]
    public void The_sheets_order_of_straights_holds_A23_234_345_JQK_QKA()
    {
        string[] ladder = ["As 2s 3h", "2c 3c 4h", "3d 4d 5h", "Js Qs Kh", "Qc Kc Ah"];
        for (var i = 1; i < ladder.Length; i++)
        {
            Assert.True(FoursOnlyRules.Rules.Beats(Combo(ladder[i]), Combo(ladder[i - 1])), $"{ladder[i]} on {ladder[i - 1]}");
            Assert.False(FoursOnlyRules.Rules.Beats(Combo(ladder[i - 1]), Combo(ladder[i])), $"{ladder[i - 1]} on {ladder[i]}");
        }
    }

    [Theory]
    // A single: a higher rank, whatever the suits (Sam_CardLib.ts:163-168).
    [InlineData("6s", "5h", true)]
    [InlineData("5h", "5s", false)]
    [InlineData("5s", "5h", false)]
    [InlineData("As", "Kh", true)]
    [InlineData("2s", "Ah", true)]
    [InlineData("2h", "2s", false)]
    [InlineData("3s 3c 3d 3h", "2s", true)] // "Tứ quý bất kỳ có thể chặn được 2"
    [InlineData("3s 3c 3d 3h", "Ah", false)]
    [InlineData("3s 3c 3d 3h", "2s 2h", false)] // "Một tứ quý chỉ chặn được một quân 2"
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h", "2s 2h", true)]
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h", "As Ah", false)]
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h", "2s", false)]
    // The same shape of a higher rank.
    [InlineData("6s 6h", "5s 5h", true)]
    [InlineData("5c 5d", "5s 5h", false)]
    [InlineData("2s 2h", "As Ah", true)]
    [InlineData("8s 8c 8d", "7s 7c 7d", true)]
    [InlineData("8s 8c 8d", "7s 7c", false)]
    [InlineData("Ks Kc Kd Kh", "9s 9c 9d 9h", true)]
    [InlineData("9s 9c 9d 9h", "Ks Kc Kd Kh", false)]
    [InlineData("2s 2c 2d", "As Ac Ad", true)]
    [InlineData("3s 3c 3d 3h", "2s 2c 2d", false)]
    // Straights: the same length, a higher lowest card.
    [InlineData("4s 5h 6c", "3s 4h 5c", true)]
    [InlineData("4s 5h 6c 7d", "3s 4h 5c", false)]
    [InlineData("3s 4h 5c", "As 2h 3c", true)]
    [InlineData("As 2h 3c 4d", "Js Qh Kc Ad", false)]
    [InlineData("3s 4h 5c", "3h 4s 5d", false)]
    // Nothing else.
    [InlineData("6s 6h", "5s", false)]
    [InlineData("3s 3c 3d 3h", "5s 5h", false)]
    [InlineData("3s 4h 5c", "2s 2h", false)]
    public void What_beats_what(string play, string onTable, bool beats) =>
        Assert.Equal(beats, FoursOnlyRules.Rules.Beats(Combo(play), Combo(onTable)));

    [Theory]
    [InlineData("3s 3c 3d 3h", "2s", true)]
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h", "2s 2h", true)]
    [InlineData("Ks Kc Kd Kh", "9s 9c 9d 9h", false)] // a four of a kind on a lower one beats it and chops nothing
    [InlineData("2s", "As", false)]
    public void Only_fours_of_a_kind_on_twos_chop(string play, string onTable, bool chops) =>
        Assert.Equal(chops, FoursOnlyRules.Rules.IsChopOf(Combo(play), Combo(onTable)));

    [Fact]
    public void Two_fours_of_a_kind_never_open_a_trick_and_everything_else_does()
    {
        Assert.False(FoursOnlyRules.Rules.CanLead(Combo("3s 3c 3d 3h 4s 4c 4d 4h")));
        foreach (var cards in new[] { "3s", "5s 5h", "7s 7c 7d", "9s 9c 9d 9h", "As 2s 3s", "Qs Kh Ac" })
        {
            Assert.True(FoursOnlyRules.Rules.CanLead(Combo(cards)), cards);
        }
    }

    [Fact]
    public void Every_set_of_up_to_four_cards_has_one_shape_or_none_and_a_shape_beats_none_of_its_own_rank()
    {
        var deck = CardSet.FullDeck.ToArray();
        var seen = 0;
        foreach (var subset in Subsets(deck, 4))
        {
            var combination = Combination.Classify(subset);
            seen++;
            if (combination is null)
            {
                continue;
            }

            Assert.False(FoursOnlyRules.Rules.Beats(combination, combination), $"{subset} beats itself");
            Assert.Equal(subset, combination.Cards);
        }

        // 52 + C(52,2) + C(52,3) + C(52,4): the check looked at every one of them.
        Assert.Equal(52 + 1_326 + 22_100 + 270_725, seen);
    }

    private static IEnumerable<CardSet> Subsets(Card[] deck, int most)
    {
        for (var size = 1; size <= most; size++)
        {
            foreach (var subset in Of(0, size, CardSet.Empty))
            {
                yield return subset;
            }
        }

        IEnumerable<CardSet> Of(int from, int left, CardSet chosen)
        {
            if (left == 0)
            {
                yield return chosen;
                yield break;
            }

            for (var i = from; i <= deck.Length - left; i++)
            {
                foreach (var subset in Of(i + 1, left - 1, chosen.Union(CardSet.Of(deck[i]))))
                {
                    yield return subset;
                }
            }
        }
    }
}
