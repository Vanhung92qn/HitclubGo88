using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.Lieng;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The operating system's cryptographic generator (CLAUDE.md rule 15), as the other card games' rules have it: what a bot
/// draws its choices from. <c>GetInt32</c> draws by rejection, so every value is exactly as likely as any other.
/// </summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat and the three cards it was dealt.</summary>
public readonly record struct SeatHand(int Seat, Hand Hand);

/// <summary>
/// Three cards for each of two to nine seats — "số người chơi tối thiểu là 2 và tối đa là 9 người", "mỗi người chơi sẽ
/// được chia 3 lá bài". It holds EVERY hand: it never leaves the server whole.
/// </summary>
public sealed class Deal
{
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 9;

    /// <param name="hands">One hand per seat, no seat twice, no card twice.</param>
    public Deal(IEnumerable<SeatHand> hands)
    {
        ArgumentNullException.ThrowIfNull(hands);
        Hands = [.. hands.OrderBy(h => h.Seat)];
        if (Hands.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        var dealt = new HashSet<Card>();
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, hand) = Hands[i];
            ArgumentNullException.ThrowIfNull(hand, nameof(hands));
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            foreach (var card in hand.Cards)
            {
                if (!dealt.Add(card))
                {
                    throw new ArgumentException($"Seat {seat} holds a card another seat holds.", nameof(hands));
                }
            }
        }
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>The seats dealt in, ascending.</summary>
    public IEnumerable<int> Seats => Hands.Select(h => h.Seat);

    public Hand HandOf(int seat)
    {
        foreach (var (s, hand) in Hands)
        {
            if (s == seat)
            {
                return hand;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the deal.", nameof(seat));
    }

    /// <summary>
    /// Deals three cards to each seat from a deck shuffled by <paramref name="source"/>: every one of the deck's orders is
    /// as likely as any other (Fisher–Yates, drawing only as many cards as are dealt).
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        var deck = Enumerable.Range(0, Card.DeckSize).ToArray();
        var needed = seats.Count * Hand.Size;
        if (needed > Card.DeckSize)
        {
            throw new ArgumentException($"{seats.Count} seats need more than a deck.", nameof(seats));
        }

        for (var i = 0; i < needed; i++)
        {
            var pick = i + source.NextBelow(Card.DeckSize - i);
            (deck[i], deck[pick]) = (deck[pick], deck[i]);
        }

        var at = 0;
        var hands = new List<SeatHand>(seats.Count);
        foreach (var seat in seats.Order())
        {
            hands.Add(new SeatHand(seat, Hand.Of(new Card(deck[at]), new Card(deck[at + 1]), new Card(deck[at + 2]))));
            at += Hand.Size;
        }

        return new Deal(hands);
    }

    /// <summary>
    /// Who bets first (decided by the owner, docs/THIET-KE-LIENG.md §3): the first seat of the deal after the seat that won
    /// the table's previous round, around the table; at the table's first round, or when nobody won one before, a seat
    /// drawn by <paramref name="source"/>.
    /// </summary>
    /// <param name="previousWinnerSeat">The seat that won the previous round at this table — dealt in again or not.</param>
    public static int ChooseFirstSeat(Deal deal, int? previousWinnerSeat, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(source);
        if (previousWinnerSeat is not { } winner)
        {
            return deal.Hands[source.NextBelow(deal.Hands.Length)].Seat;
        }

        foreach (var (seat, _) in deal.Hands)
        {
            if (seat > winner)
            {
                return seat;
            }
        }

        return deal.Hands[0].Seat;
    }
}
