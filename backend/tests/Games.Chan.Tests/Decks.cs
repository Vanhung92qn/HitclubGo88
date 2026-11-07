namespace Games.Chan.Tests;

/// <summary>
/// Stacks a deck so the deal gives each seat the faces a test asks for: the dealer is <c>dealer</c> (the drawer is found from the
/// rank of the dealer's first card), groups 1 (stock) and 2 (the flipped group) are chosen by <see cref="Open"/>, and the stock
/// draws <c>draws</c> first. Seats asked for nothing get the remaining cards spread by face.
/// </summary>
internal static class Decks
{
    public static RoundSetup Arrange(int seats, int dealer, int[]?[] hands, int[] draws, WinRule rule = WinRule.Free, bool[]? streak = null)
    {
        var copies = Enumerable.Range(0, Face.Count).Select(face => new Queue<Card>(Enumerable.Range(0, 4).Select(copy => Card.Of(new Face(face), copy)))).ToArray();
        Card Take(int face) => copies[face].Dequeue();

        var handCards = new List<Card>?[seats];
        for (var seat = 0; seat < seats; seat++)
        {
            handCards[seat] = hands[seat]?.Select(Take).ToList();
        }

        var drawCards = draws.Select(Take).ToList();
        // Spread by face (one card of each face before a second) so seats filled from the pool hold no accidental threes.
        var pool = new Queue<Card>(copies.SelectMany(queue => queue.Select((card, index) => (card, index))).OrderBy(pair => pair.index).ThenBy(pair => pair.card.Id).Select(pair => pair.card));
        for (var seat = 0; seat < seats; seat++)
        {
            handCards[seat] ??= Enumerable.Range(0, seat == dealer ? 20 : 19).Select(_ => pool.Dequeue()).ToList();
        }

        var dealerCards = handCards[dealer]!;
        Assert.Equal(20, dealerCards.Count);
        var flipped = dealerCards[0];
        var drawer = (dealer - ((flipped.Face.Rank - 1) % seats) + seats) % seats;

        var stockOrder = new List<Card> { dealerCards[19] };
        stockOrder.AddRange(drawCards);
        stockOrder.AddRange(pool);

        var groups = new List<Card>[6];
        groups[1] = stockOrder.Take(19).ToList();
        groups[2] = dealerCards.Take(19).ToList();
        var seatOf = dealer;
        for (var group = 3; group <= seats + 1; group++)
        {
            seatOf = (seatOf + 1) % seats;
            Assert.Equal(19, handCards[seatOf]!.Count);
            groups[group] = handCards[seatOf]!;
        }

        var spares = stockOrder.Skip(19).Take(5).ToList();
        var rest = stockOrder.Skip(24).ToList();
        for (var group = seats + 2; group <= 5; group++)
        {
            groups[group] = rest.Take(19).ToList();
            rest = rest.Skip(19).ToList();
        }

        var deck = groups.Skip(1).SelectMany(group => group).Concat(spares).ToList();
        Assert.Equal(100, deck.Distinct().Count());
        return new RoundSetup(seats, [.. deck], drawer, [.. streak ?? new bool[seats]], rule);
    }

    /// <summary>Starts the round, draws the dealer (stock group 1, flipped group 2) and ends the deal's animation.</summary>
    public static Round Open(RoundSetup setup, ref long now)
    {
        var round = Round.Start(setup, now).Round;
        round = Accept(Round.Apply(round, setup.Drawer, new Move.ChooseStock(1), now));
        round = Accept(Round.Apply(round, setup.Drawer, new Move.ChooseFlip(2), now));
        now = round.StageDeadline!.Value;
        return Round.Elapse(round, now).Round;
    }

    public static Round Accept(RoundChange change)
    {
        Assert.True(change.Accepted, $"refused: {change.Refused}");
        return change.Round;
    }
}
