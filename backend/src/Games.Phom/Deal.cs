using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.Phom;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly as likely as any other.
/// </summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat and the cards it holds.</summary>
public readonly record struct SeatHand(int Seat, CardSet Hand);

/// <summary>
/// What a round starts from: nine cards for each of two to four seats and a tenth for the seat that plays first
/// (AlonePhomFullScreenGameView.ts:859-863: <c>_i = 9</c>, 10 for <c>tP.uid</c>), and the stock the seats draw from —
/// <c>4 × seats − 1</c> cards, the count the client shows when the cards are dealt (:290-292). The rest of the deck takes
/// no part in the round and is never shown.
/// </summary>
public sealed class Deal
{
    /// <summary>The cards each seat is dealt; the seat that plays first gets one more.</summary>
    public const int HandSize = 9;

    public const int MinimumPlayers = 2;

    /// <summary>The client's Phỏm table has four seats (CreateTablePopup.ts:177: <c>t = 4</c> for Phỏm).</summary>
    public const int MaximumPlayers = 4;

    /// <summary>How many times each seat draws, or eats, in a round no card of which is eaten: four.</summary>
    public const int TurnsPerSeat = 4;

    /// <param name="hands">One hand per seat — nine cards, ten for <paramref name="firstSeat"/> — no card twice.</param>
    /// <param name="firstSeat">The seat that plays first.</param>
    /// <param name="stock">The cards to draw, in the order they are drawn: <see cref="StockSize"/> of the seats.</param>
    public Deal(IEnumerable<SeatHand> hands, int firstSeat, IEnumerable<Card> stock)
    {
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(stock);
        Hands = [.. hands.OrderBy(h => h.Seat)];
        if (Hands.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        if (!Hands.Any(h => h.Seat == firstSeat))
        {
            throw new ArgumentException($"The first seat, {firstSeat}, is not in the round.", nameof(firstSeat));
        }

        var dealt = CardSet.Empty;
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, hand) = Hands[i];
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            var size = seat == firstSeat ? HandSize + 1 : HandSize;
            if (hand.Count != size)
            {
                throw new ArgumentException($"Seat {seat} holds {hand.Count} cards, not {size}.", nameof(hands));
            }

            if (hand.Overlaps(dealt))
            {
                throw new ArgumentException($"Seat {seat} holds a card another seat holds.", nameof(hands));
            }

            dealt = dealt.Union(hand);
        }

        Stock = [.. stock];
        if (Stock.Length != StockSize(Hands.Length))
        {
            throw new ArgumentException($"A stock of {Stock.Length} cards: {Hands.Length} seats draw {StockSize(Hands.Length)}.", nameof(stock));
        }

        foreach (var card in Stock)
        {
            if (dealt.Contains(card))
            {
                throw new ArgumentException($"{card} is in the stock twice, or in a hand and in the stock.", nameof(stock));
            }

            dealt = dealt.With(card);
        }

        FirstSeat = firstSeat;
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    public int FirstSeat { get; }

    /// <summary>The cards to draw, the next first.</summary>
    public ImmutableArray<Card> Stock { get; }

    /// <summary>
    /// <c>4 × seats − 1</c>: each seat draws four times, except that the first seat's first turn has its tenth card
    /// instead. A round uses exactly this many draws whatever is eaten — a card eaten gives its owner one turn more, and
    /// that turn's draw is the draw the eater did not make (docs/HOP-DONG-PHOM.md §8.2).
    /// </summary>
    public static int StockSize(int seats) => (TurnsPerSeat * seats) - 1;

    /// <summary>
    /// Shuffles the 52 cards (Fisher–Yates: every order equally likely when the source is uniform), gives nine to each
    /// seat in ascending order, the tenth to the seat that plays first, then lays the stock. The seat that plays first is
    /// <paramref name="firstSeat"/> when it is one of <paramref name="seats"/> — the winner of the table's last round —
    /// and drawn otherwise. The source is asked 51 times for the shuffle, then once more when the first seat is drawn.
    /// </summary>
    /// <param name="seats">The seats that play this round: two to four, each once.</param>
    /// <param name="firstSeat">The seat that should play first, or null to draw one.</param>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, int? firstSeat, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (seats.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {seats.Count}.", nameof(seats));
        }

        var ordered = seats.Order().ToArray();
        var deck = new Card[Card.DeckSize];
        for (var code = 0; code < deck.Length; code++)
        {
            deck[code] = new Card(code);
        }

        for (var last = deck.Length - 1; last > 0; last--)
        {
            var chosen = Draw(source, last + 1);
            (deck[last], deck[chosen]) = (deck[chosen], deck[last]);
        }

        var first = firstSeat is { } wanted && ordered.Contains(wanted) ? wanted : ordered[Draw(source, ordered.Length)];
        var hands = new List<SeatHand>(ordered.Length);
        var next = 0;
        foreach (var seat in ordered)
        {
            hands.Add(new SeatHand(seat, CardSet.Of(deck.AsSpan(next, HandSize))));
            next += HandSize;
        }

        var firstIndex = hands.FindIndex(h => h.Seat == first);
        hands[firstIndex] = hands[firstIndex] with { Hand = hands[firstIndex].Hand.With(deck[next++]) };
        return new Deal(hands, first, deck.AsSpan(next, StockSize(ordered.Length)).ToArray());
    }

    // A source that answers outside its bound is broken; a deal made from it would not be fair. Fail closed.
    private static int Draw(IShuffleSource source, int exclusiveUpperBound)
    {
        var value = source.NextBelow(exclusiveUpperBound);
        return value >= 0 && value < exclusiveUpperBound
            ? value
            : throw new InvalidOperationException($"The shuffle source answered {value} for a bound of {exclusiveUpperBound}.");
    }
}
