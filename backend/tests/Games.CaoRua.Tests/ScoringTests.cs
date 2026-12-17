using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>The points of a card and the worth of a hand, as the rule sheet and the client's own scoring say (HOP-DONG-CAO-RUA.md §3, §4.2).</summary>
public sealed class ScoringTests
{
    [Fact]
    public void Every_card_has_the_points_the_client_gives_it_and_only_J_Q_K_are_faces()
    {
        var faces = 0;
        for (var code = 0; code < Card.DeckSize; code++)
        {
            var card = new Card(code);
            Assert.Equal(ClientScoring.GetScoreOfCard(code), card.Points);
            Assert.Equal(ClientScoring.N(code) is > 10 and <= 13, card.IsFaceCard);
            faces += card.IsFaceCard ? 1 : 0;
        }

        // Twelve faces: J, Q, K of four suits — the ten is not one.
        Assert.Equal(12, faces);
    }

    [Fact]
    public void Every_hand_of_three_scores_exactly_as_the_clients_getTotalScore()
    {
        var hands = 0;
        var threeFaces = 0;
        for (var a = 0; a < Card.DeckSize; a++)
        {
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                for (var c = b + 1; c < Card.DeckSize; c++)
                {
                    var score = HandScore.Of([new Card(a), new Card(b), new Card(c)]);
                    Assert.Equal(ClientScoring.GetTotalScore([a, b, c]), score.WireValue);
                    hands++;
                    threeFaces += score.IsThreeFaces ? 1 : 0;
                }
            }
        }

        // A check that looked at nothing proves nothing: every hand of the deck, and the 220 of three faces (12 choose 3).
        Assert.Equal(22_100, hands);
        Assert.Equal(220, threeFaces);
    }

    [Theory]
    [InlineData("9h 9s Ac", 9)]
    [InlineData("10h Jh Qh", 0)]
    [InlineData("10s 10c 10d", 0)]
    [InlineData("As 2s 3s", 6)]
    [InlineData("7d 8d Kd", 5)]
    [InlineData("5c 5d Js", 0)]
    public void A_hand_is_worth_its_points_summed_the_units_alone(string hand, int points)
    {
        var score = HandScore.Of(H(hand));
        Assert.False(score.IsThreeFaces);
        Assert.Equal(points, score.Points);
        Assert.Equal(points, score.Rank);
    }

    [Fact]
    public void Three_faces_of_any_suits_are_Ba_Tay_above_nine_and_a_ten_makes_none()
    {
        var baTay = HandScore.Of(H("Js Qd Kc"));
        Assert.True(baTay.IsThreeFaces);
        Assert.Equal(HandScore.ThreeFacesOnTheWire, baTay.WireValue);
        Assert.True(baTay.CompareTo(HandScore.Of(H("9h 9s Ac"))) > 0);
        Assert.True(HandScore.Of(H("Jh Jd Js")).IsThreeFaces);
        Assert.False(HandScore.Of(H("10h Qd Kc")).IsThreeFaces);
    }

    [Fact]
    public void Zero_is_the_lowest_and_two_hands_of_one_rank_tie_whatever_their_cards()
    {
        Assert.True(HandScore.Of(H("10h Qd Kc")).CompareTo(HandScore.Of(H("As 10s 10d"))) < 0);
        Assert.Equal(0, HandScore.Of(H("9h 8h Ac")).CompareTo(HandScore.Of(H("4s 4c Kd"))));
    }
}
