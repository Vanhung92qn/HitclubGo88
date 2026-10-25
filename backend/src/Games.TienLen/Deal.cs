using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.TienLen;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly as likely as any other. It takes no argument that could choose a result: nobody,
/// player or administrator, can force a deal.
/// </summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat and the cards it holds.</summary>
public readonly record struct SeatHand(int Seat, CardSet Hand);

/// <summary>
/// What a round starts from: thirteen cards for each of two to four seats, and the seat that plays first — "mỗi người
/// chơi được chia 13 lá bài", "Lượt đi trước sẽ là ngẫu nhiên kể cả khi bạn vừa thắng ván bài trước đó".
/// </summary>
public sealed class Deal
{
    /// <summary>"Mỗi người chơi được chia 13 lá bài."</summary>
    public const int HandSize = 13;

    /// <summary>"Số lượng người chơi tối đa là 4 người, tối thiểu 2 người."</summary>
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 4;

    /// <param name="hands">One hand of thirteen cards per seat, no card twice.</param>
    /// <param name="firstSeat">The seat that plays first.</param>
    public Deal(IEnumerable<SeatHand> hands, int firstSeat)
    {
        ArgumentNullException.ThrowIfNull(hands);
        Hands = [.. hands.OrderBy(h => h.Seat)];
        if (Hands.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        var dealt = CardSet.Empty;
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, hand) = Hands[i];
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            if (hand.Count != HandSize)
            {
                throw new ArgumentException($"Seat {seat} holds {hand.Count} cards, not {HandSize}.", nameof(hands));
            }

            if (hand.Overlaps(dealt))
            {
                throw new ArgumentException($"Seat {seat} holds a card another seat holds.", nameof(hands));
            }

            dealt = dealt.Union(hand);
        }

        if (!Hands.Any(h => h.Seat == firstSeat))
        {
            throw new ArgumentException($"The first seat, {firstSeat}, is not in the round.", nameof(firstSeat));
        }

        FirstSeat = firstSeat;
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    public int FirstSeat { get; }

    /// <summary>
    /// Shuffles the 52 cards (Fisher–Yates: every order equally likely when the source is uniform), gives the first
    /// thirteen to the lowest seat, the next thirteen to the next seat and so on, then draws the seat that plays first.
    /// The source is asked 51 times for the shuffle (bounds 52 down to 2) and once more for the first seat.
    /// </summary>
    /// <param name="seats">The seats that play this round: two to four, each once.</param>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source)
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

        var hands = ordered.Select((seat, index) => new SeatHand(seat, CardSet.Of(deck.AsSpan(index * HandSize, HandSize))));
        return new Deal(hands, ordered[Draw(source, ordered.Length)]);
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
