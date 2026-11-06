using System.Collections.Immutable;

namespace Games.Poker.Aof;

/// <summary>What an admin set for one seat's two cards at its next deal (docs/THIET-KE-POKER-AOF.md §11).</summary>
public enum AofHoleWish
{
    /// <summary>The strongest of many deals drawn, for this seat.</summary>
    Strongest = 1,

    /// <summary>The weakest of many deals drawn, for this seat.</summary>
    Weakest = 2,

    /// <summary>Exactly the two cards named.</summary>
    Named = 3,
}

/// <summary>An admin's order for one seat's cards at the deal.</summary>
public sealed record AofHoleOrder(int Seat, AofHoleWish Wish, Hole? Named = null);

/// <summary>
/// The holes of a deal with the admin's levers (docs/THIET-KE-POKER-AOF.md §11), pure: without a lever, exactly <see cref="AofDeck.Holes"/>;
/// with one seat's order, that seat's wish (the strongest or weakest of <see cref="Candidates"/> deals drawn, or the two cards named, the
/// others drawn from what is left); with ranks (the bias by label), the holes of the deal drawn handed out again — the strongest to the
/// highest rank, seats of one rank in the order they were drawn. Every draw comes from the source: the server's cryptographic one.
/// </summary>
public static class AofDealSteering
{
    /// <summary>How many deals are drawn to find a seat's strongest or weakest.</summary>
    public const int Candidates = 64;

    /// <summary>The holes, by seat, and whether a lever changed what the plain draw would have given.</summary>
    public static (ImmutableSortedDictionary<int, Hole> Holes, bool Steered) Holes(
        IReadOnlyCollection<int> seats, AofHoleOrder? order, IReadOnlyDictionary<int, int>? ranks, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (order is not null && seats.Contains(order.Seat))
        {
            return (Ordered(seats, order, source), true);
        }

        var drawn = AofDeck.Holes(seats, source);
        if (ranks is null || seats.Select(s => ranks.GetValueOrDefault(s)).Distinct().Count() < 2)
        {
            return (drawn, false);
        }

        // The bias: the strongest hole to the highest rank, and so on down.
        var strongestFirst = drawn.Values.OrderByDescending(HoleStrength.Preflop).ToList();
        var byRank = drawn.Keys.OrderByDescending(s => ranks.GetValueOrDefault(s)).ToList();
        var given = byRank.Select((seat, i) => (seat, Hole: strongestFirst[i])).ToImmutableSortedDictionary(p => p.seat, p => p.Hole);
        return (given, !given.SequenceEqual(drawn));
    }

    private static ImmutableSortedDictionary<int, Hole> Ordered(IReadOnlyCollection<int> seats, AofHoleOrder order, IShuffleSource source)
    {
        switch (order.Wish)
        {
            case AofHoleWish.Named when order.Named is { } named:
            {
                if (named.First == named.Second)
                {
                    throw new ArgumentException("Two different cards are named.", nameof(order));
                }

                var others = seats.Where(s => s != order.Seat).Order().ToArray();
                var rest = Draw([named.First, named.Second], others.Length * Deal.HoleSize, source);
                var builder = ImmutableSortedDictionary.CreateBuilder<int, Hole>();
                builder[order.Seat] = named;
                for (var i = 0; i < others.Length; i++)
                {
                    builder[others[i]] = new Hole(rest[2 * i], rest[(2 * i) + 1]);
                }

                return builder.ToImmutable();
            }

            case AofHoleWish.Strongest or AofHoleWish.Weakest:
            {
                var deals = Enumerable.Range(0, Candidates).Select(_ => AofDeck.Holes(seats, source)).ToList();
                return order.Wish == AofHoleWish.Strongest
                    ? deals.MaxBy(d => HoleStrength.Preflop(d[order.Seat]))!
                    : deals.MinBy(d => HoleStrength.Preflop(d[order.Seat]))!;
            }

            default:
                throw new ArgumentException($"No such wish {order.Wish}, or no cards named.", nameof(order));
        }
    }

    // A partial Fisher–Yates over the deck but the dead cards: every order of what is left as likely as any other.
    private static Card[] Draw(Card[] dead, int count, IShuffleSource source)
    {
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).Where(card => !dead.Contains(card)).ToArray();
        for (var i = 0; i < count; i++)
        {
            var pick = i + source.NextBelow(deck.Length - i);
            (deck[i], deck[pick]) = (deck[pick], deck[i]);
        }

        return deck[..count];
    }
}

/// <summary>
/// The board of a showdown with the admin's levers (docs/THIET-KE-POKER-AOF.md §11), pure. Only the board is chosen, once every seat has
/// decided: nobody's choice met a card the lever picked. A lever that cannot be met within <see cref="Candidates"/> boards leaves the board
/// drawn first — exactly the plain draw.
/// </summary>
public static class AofBoardSteering
{
    /// <summary>How many boards are drawn to meet a lever.</summary>
    public const int Candidates = 400;

    /// <summary>A board where <paramref name="seat"/>, a contender, wins every pot it is in alone; null when none of the boards drawn does.</summary>
    public static ImmutableArray<Card>? WonBy(AofHand hand, IReadOnlyDictionary<int, Hole> holes, int seat, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(holes);
        if (!hand.Showdown || !hand.Contenders.Contains(seat))
        {
            return null;
        }

        for (var i = 0; i < Candidates; i++)
        {
            var board = AofDeck.Board(holes.Values, source);
            var mine = Value(holes[seat], board);
            if (hand.Contenders.Where(s => s != seat).All(s => Value(holes[s], board).CompareTo(mine) < 0))
            {
                return board;
            }
        }

        return null;
    }

    /// <summary>
    /// Of <see cref="Candidates"/> boards drawn, the one after which <paramref name="favoured"/> (the bots' seats) hold the most — their nets
    /// summed; the first drawn of equals. Null when none of them contends.
    /// </summary>
    public static ImmutableArray<Card>? BestFor(AofHand hand, IReadOnlyDictionary<int, Hole> holes, IReadOnlySet<int> favoured, int rakeBasisPoints, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(holes);
        ArgumentNullException.ThrowIfNull(favoured);
        if (!hand.Showdown || !hand.Contenders.Any(favoured.Contains))
        {
            return null;
        }

        ImmutableArray<Card>? best = null;
        var most = long.MinValue;
        for (var i = 0; i < Candidates; i++)
        {
            var board = AofDeck.Board(holes.Values, source);
            var outcome = AofSettlement.Settle(hand, holes, board, rakeBasisPoints);
            var theirs = outcome.Seats.Where(s => favoured.Contains(s.Seat)).Sum(s => s.Net);
            if (theirs > most)
            {
                (best, most) = (board, theirs);
            }
        }

        return best;
    }

    private static HandValue Value(Hole hole, ImmutableArray<Card> board)
    {
        Span<Card> cards = stackalloc Card[Deal.BoardSize + Deal.HoleSize];
        board.AsSpan().CopyTo(cards);
        cards[Deal.BoardSize] = hole.First;
        cards[Deal.BoardSize + 1] = hole.Second;
        return HandEvaluator.Evaluate(cards);
    }
}
