using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

public sealed class RoundTests
{
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";

    private static Round TwoSeats(out int[] dragon, out int[] other)
    {
        var first = Hand(Dragon);
        var used = first.Cards.ToHashSet();
        var rest = Enumerable.Range(0, 52).Select(c => new Card(c)).Where(c => !used.Contains(c)).Take(13).ToArray();
        dragon = [.. first.Codes];
        other = [.. rest.Select(c => c.Code)];
        return Round.Start(new Deal([new SeatHand(0, first.Cards), new SeatHand(2, [.. rest])]), FlatScoopsRules.Rules);
    }

    [Fact]
    public void A_seat_arranges_submits_takes_it_back_and_submits_again()
    {
        var round = TwoSeats(out _, out var other);
        var reordered = other.Reverse().ToArray();

        round = round.Update(2, reordered).Next;
        Assert.Equal(reordered, round.SeatOf(2).Current.Codes);
        Assert.False(round.SeatOf(2).Submitted);

        round = round.Submit(2, other).Next;
        Assert.True(round.SeatOf(2).Submitted);
        Assert.Equal(RoundRefusal.AlreadySubmitted, round.Update(2, reordered).Refusal);
        Assert.Equal(RoundRefusal.AlreadySubmitted, round.Submit(2, reordered).Refusal);

        round = round.Rearrange(2).Next;
        Assert.False(round.SeatOf(2).Submitted);
        Assert.Equal(other, round.SeatOf(2).Current.Codes); // rows kept as they were
        Assert.Equal(RoundRefusal.NotSubmitted, round.Rearrange(2).Refusal);
    }

    [Fact]
    public void A_step_never_changes_the_round_it_was_asked_of()
    {
        var round = TwoSeats(out var dragon, out var other);
        var before = round.SeatOf(2);

        var submitted = round.Submit(2, other.Reverse().ToArray()).Next;
        var declared = round.Declare(0, dragon).Next;

        Assert.Same(before, round.SeatOf(2));
        Assert.False(round.SeatOf(2).Submitted);
        Assert.Null(round.SeatOf(0).Natural);
        Assert.True(submitted.SeatOf(2).Submitted);
        Assert.Equal(NaturalKind.Dragon, declared.SeatOf(0).Natural);
        Assert.Same(round, round.Submit(2, dragon).Next); // a refusal answers the round itself
    }

    [Fact]
    public void A_declaration_is_accepted_only_for_a_mau_binh_and_is_final()
    {
        var round = TwoSeats(out var dragon, out var other);

        Assert.Equal(RoundRefusal.NotANatural, round.Declare(2, other).Refusal);

        var answer = round.Declare(0, dragon);
        Assert.True(answer.Accepted);
        Assert.Equal(NaturalKind.Dragon, answer.Natural);
        Assert.Equal(NaturalKind.Dragon, answer.Next.SeatOf(0).Natural);
        Assert.Equal(RoundRefusal.Declared, answer.Next.Rearrange(0).Refusal);
    }

    [Fact]
    public void Wrong_cards_and_strangers_change_nothing()
    {
        var round = TwoSeats(out var dragon, out var other);
        Assert.Equal(RoundRefusal.WrongCards, round.Submit(2, dragon).Refusal); // another seat's cards
        Assert.Equal(RoundRefusal.WrongCards, round.Submit(2, other[..12]).Refusal);
        Assert.Equal(RoundRefusal.WrongCards, round.Update(2, null).Refusal);
        Assert.Equal(RoundRefusal.NotDealt, round.Submit(1, other).Refusal);
        Assert.Equal(RoundRefusal.NotDealt, round.Rearrange(3).Refusal);
        Assert.False(round.SeatOf(2).Submitted);
        Assert.False(round.IsDealt(1));
    }

    [Fact]
    public void Closing_lays_out_whoever_is_still_arranging_and_leaves_the_round_as_it_was()
    {
        var round = TwoSeats(out var dragon, out _);
        round = round.Declare(0, dragon).Next;
        Assert.False(round.AllSubmitted);

        var closed = round.Close(100);

        Assert.Equal([2], closed.Arranged);
        var laidOut = closed.Plays.Single(p => p.Seat == 2).Arrangement;
        Assert.False(FlatScoopsRules.Rules.IsFouled(laidOut));
        Assert.Equal(50, closed.Settlement.Seats.Single(s => s.Seat == 0).Showdown);
        Assert.False(round.SeatOf(2).Submitted);
        Assert.Equal(closed.Settlement.Seats.Select(x => x.Net), round.Close(100).Settlement.Seats.Select(x => x.Net)); // the same round closes the same way
    }

    [Fact]
    public void A_shuffle_deals_thirteen_each_in_the_order_drawn()
    {
        var deal = Deal.Shuffle([3, 0, 1], new TestGenerator(7));
        Assert.Equal([0, 1, 3], deal.Hands.Select(h => h.Seat));
        Assert.All(deal.Hands, h => Assert.Equal(13, h.Cards.Length));
        Assert.Equal(39, deal.Hands.SelectMany(h => h.Cards).Distinct().Count());
        Assert.Equal(deal.Hands[0].Cards, Round.Start(deal, FlatScoopsRules.Rules).SeatOf(0).Current.Cards);

        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], new Broken()));
    }

    private sealed class Broken : IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound;
    }
}
