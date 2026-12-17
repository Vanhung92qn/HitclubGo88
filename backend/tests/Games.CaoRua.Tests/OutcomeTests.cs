using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>Who wins a round (HOP-DONG-CAO-RUA.md §4.2, §4.3): the best rank alone, or the seats that draw until one is alone.</summary>
public sealed class OutcomeTests
{
    [Fact]
    public void The_best_rank_alone_wins_and_nobody_draws()
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [0] = "9h 9s Ac", [3] = "8h 9d Kc", [5] = "2c 2d 2h" }));
        Assert.Equal([0], outcome.Winners);
        Assert.Empty(outcome.ExtraRounds);
        Assert.Null(outcome.JqkHeartsSeat);
        Assert.Equal(9, outcome.ScoreOf(0).Points);
    }

    [Fact]
    public void Ba_Tay_beats_nine()
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [1] = "9h 9s Ac", [2] = "Js Qd Kc" }));
        Assert.Equal([2], outcome.Winners);
    }

    [Fact]
    public void Seats_tied_at_the_best_draw_from_the_stock_in_the_deals_order_and_only_the_drawn_cards_are_compared()
    {
        // Seats 1 and 4 tie at 7; seat 6 has 3. Seat 1 draws 3s, seat 4 draws 2c: 3 beats 2. Were the drawn card added to the
        // hand (the units alone), seat 1 would have 0 and seat 4 9 — the other winner.
        var outcome = RoundOutcome.Of(DealOf(
            new Dictionary<int, string> { [4] = "3h 4h Kh", [1] = "5d 2d Kd", [6] = "As 2s Ks" },
            stockFirst: "3s 2c"));
        var round = Assert.Single(outcome.ExtraRounds);
        Assert.Equal([new ExtraDraw(1, C("3s")), new ExtraDraw(4, C("2c"))], round);
        Assert.Equal([1], outcome.Winners);
    }

    [Fact]
    public void Ten_and_faces_drawn_are_the_lowest_draw_and_a_tie_draws_again_among_those_still_tied()
    {
        // Three seats tie at Ba Tây. Round 1: 9c 9d Kc — the king is a zero, seats 0 and 2 tie at 9. Round 2: A beats nothing, 2 wins.
        var outcome = RoundOutcome.Of(DealOf(
            new Dictionary<int, string> { [0] = "Js Jd Jc", [2] = "Qs Qd Qc", [8] = "Ks Kd Kh" },
            stockFirst: "9c 9d Kc As 2h"));
        Assert.Equal(2, outcome.ExtraRounds.Length);
        Assert.Equal([new ExtraDraw(0, C("9c")), new ExtraDraw(2, C("9d")), new ExtraDraw(8, C("Kc"))], outcome.ExtraRounds[0]);
        Assert.Equal([new ExtraDraw(0, C("As")), new ExtraDraw(2, C("2h"))], outcome.ExtraRounds[1]);
        Assert.Equal([2], outcome.Winners);
    }

    [Fact]
    public void A_tie_the_stock_runs_out_on_is_shared_by_the_seats_still_tied()
    {
        // Seats 0 and 1 tie at 6, seat 2 has 4: 21 rounds of drawing, every one tied, and one card left for two seats.
        var deal = TiedToTheEnd();
        var outcome = RoundOutcome.Of(deal);
        Assert.Equal([0, 1], outcome.Winners);
        Assert.Equal(21, outcome.ExtraRounds.Length);
        Assert.All(outcome.ExtraRounds, round => Assert.Equal(round[0].Card.Points, round[1].Card.Points));
        Assert.Equal(deal.Stock.Length - 1, outcome.ExtraRounds.Sum(round => round.Length));
    }

    [Fact]
    public void The_seat_dealt_J_Q_K_of_hearts_is_named_whether_it_wins_or_not()
    {
        // Seat 3 holds J♥ Q♥ K♥, ties seat 5's Ba Tây and loses the draw.
        var outcome = RoundOutcome.Of(DealOf(
            new Dictionary<int, string> { [3] = "Jh Qh Kh", [5] = "Js Qs Ks" },
            stockFirst: "Kd 9s"));
        Assert.Equal(3, outcome.JqkHeartsSeat);
        Assert.Equal([5], outcome.Winners);

        var almost = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [3] = "Jh Qh Ks", [5] = "9s 9c 9d" }));
        Assert.Null(almost.JqkHeartsSeat);
    }
}
