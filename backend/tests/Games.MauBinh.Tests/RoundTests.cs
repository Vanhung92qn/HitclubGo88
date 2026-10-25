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
        return Round.Start(new Deal([new SeatHand(0, first.Cards), new SeatHand(2, [.. rest])]));
    }

    [Fact]
    public void A_seat_arranges_submits_takes_it_back_and_submits_again()
    {
        var round = TwoSeats(out _, out var other);
        var reordered = other.Reverse().ToArray();

        Assert.True(round.Update(2, reordered).Accepted);
        Assert.Equal(reordered, round.ArrangementOf(2).Codes);
        Assert.False(round.IsSubmitted(2));

        Assert.True(round.Submit(2, other).Accepted);
        Assert.True(round.IsSubmitted(2));
        Assert.Equal(RoundRefusal.AlreadySubmitted, round.Update(2, reordered).Refusal);
        Assert.Equal(RoundRefusal.AlreadySubmitted, round.Submit(2, reordered).Refusal);

        Assert.True(round.Rearrange(2).Accepted);
        Assert.False(round.IsSubmitted(2));
        Assert.Equal(other, round.ArrangementOf(2).Codes); // rows kept as they were
        Assert.Equal(RoundRefusal.NotSubmitted, round.Rearrange(2).Refusal);
    }

    [Fact]
    public void A_declaration_is_accepted_only_for_a_mau_binh_and_is_final()
    {
        var round = TwoSeats(out var dragon, out var other);

        Assert.Equal(RoundRefusal.NotANatural, round.Declare(2, other).Refusal);
        Assert.False(round.IsSubmitted(2));

        var answer = round.Declare(0, dragon);
        Assert.Equal(new RoundAnswer(null, NaturalKind.Dragon), answer);
        Assert.Equal(NaturalKind.Dragon, round.DeclaredOf(0));
        Assert.Equal(RoundRefusal.Declared, round.Rearrange(0).Refusal);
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
        Assert.False(round.IsSubmitted(2));
    }

    [Fact]
    public void Closing_lays_out_whoever_is_still_arranging_and_settles_once()
    {
        var round = TwoSeats(out var dragon, out _);
        Assert.True(round.Declare(0, dragon).Accepted);
        Assert.False(round.AllSubmitted);

        var settlement = round.Close(100);

        Assert.Equal([2], round.Arranged);
        Assert.False(round.ArrangementOf(2).IsFouled);
        Assert.Equal(round.ArrangementOf(2), round.Plays!.Value.Single(p => p.Seat == 2).Arrangement);
        Assert.Equal(50, settlement.Seats.Single(s => s.Seat == 0).Showdown);
        Assert.Equal(RoundRefusal.Closed, round.Submit(2, [.. round.ArrangementOf(2).Codes]).Refusal);
        Assert.Throws<InvalidOperationException>(() => round.Close(100));
    }

    [Fact]
    public void A_shuffle_deals_thirteen_each_in_the_order_drawn()
    {
        var deal = Deal.Shuffle([3, 0, 1], new TestGenerator(7));
        Assert.Equal([0, 1, 3], deal.Hands.Select(h => h.Seat));
        Assert.All(deal.Hands, h => Assert.Equal(13, h.Cards.Length));
        Assert.Equal(39, deal.Hands.SelectMany(h => h.Cards).Distinct().Count());
        Assert.Equal(deal.Hands[0].Cards, Round.Start(deal).ArrangementOf(0).Cards);

        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], new Broken()));
    }

    private sealed class Broken : IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound;
    }
}
