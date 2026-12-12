using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>Deals and rounds as the tests set them up.</summary>
internal static class TestRounds
{
    /// <summary>The word a scripted move uses for a pass.</summary>
    public const string Pass = "pass";

    /// <summary>A deal for seats 0, 1, 2… with every hand written out in full.</summary>
    public static Deal DealOf(int firstSeat, params string[] hands) =>
        new(hands.Select((cards, seat) => new SeatHand(seat, Cards(cards))), firstSeat);

    /// <summary>
    /// A deal for seats 0, 1, 2… where each hand is given only the cards the test cares about; it is completed to thirteen
    /// with the weakest cards no hand names, the lowest seat served first. For rounds whose point is a few cards.
    /// </summary>
    public static Deal DealWith(int firstSeat, params string[] namedCards) =>
        DealWith(firstSeat, [.. namedCards.Select((cards, seat) => (seat, cards))]);

    /// <summary>The same, for seats of any number.</summary>
    public static Deal DealWith(int firstSeat, params (int Seat, string Cards)[] namedCards)
    {
        var named = namedCards.OrderBy(n => n.Seat).Select(n => (n.Seat, Hand: Cards(n.Cards))).ToArray();
        var free = new Queue<Card>(named.Aggregate(CardSet.FullDeck, (deck, n) => deck.Except(n.Hand)));
        var hands = new List<SeatHand>();
        foreach (var (seat, namedHand) in named)
        {
            var hand = namedHand;
            while (hand.Count < Deal.HandSize)
            {
                hand = hand.Union(CardSet.Of(free.Dequeue()));
            }

            hands.Add(new SeatHand(seat, hand));
        }

        return new Deal(hands, firstSeat);
    }

    public static Move Play(string cards) => Games.TienLen.Move.Play(Cards(cards));

    /// <summary>LightBombs with no instant win in force: for rounds that are about play.</summary>
    public static TienLenRules NoInstantWins { get; } = new([], LightBombsRules.Prices, ChainedChopPayee.EachChopper);

    /// <summary>The round of a deal with no instant win in force: these rounds are about play.</summary>
    public static RoundState Started(Deal deal) => Round.Start(deal, NoInstantWins).State;

    /// <summary>A move as a client sends it: card codes for a play, or <see cref="Pass"/>.</summary>
    public static MoveResult Move(this RoundState state, int seat, string move) =>
        move == Pass ? Round.Pass(state, seat) : Round.Play(state, seat, Codes(move));

    /// <summary>The state after these moves, each of which must be accepted.</summary>
    public static RoundState After(this RoundState state, params (int Seat, string Move)[] moves)
    {
        foreach (var (seat, move) in moves)
        {
            var result = state.Move(seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: refused with {result.Refusal}");
            state = result.State;
        }

        return state;
    }
}
