using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.XiTo;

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

/// <summary>
/// A seat and the five cards it gets in a round, in the order it gets them: two at the deal (<see cref="Deal.DealtFirst"/>),
/// then one in each later street.
/// </summary>
public readonly record struct SeatCards(int Seat, ImmutableArray<Card> Cards)
{
    public Hand Hand => new(Cards);
}

/// <summary>
/// Five cards for each of two to five seats, drawn at once: the cards of the later streets are set at the deal and stay
/// in the server until their street — "Xì Tố" in a table of five seats (AloneCreateTableView.ts:97), 32 cards for 25. It
/// holds EVERY card of the round: it never leaves the server whole.
/// </summary>
public sealed class Deal
{
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 5;

    /// <summary>The cards a seat gets at the deal, before the first street: one of them it turns face up, the other is its hole card.</summary>
    public const int DealtFirst = 2;

    /// <param name="seats">Five cards per seat, no seat twice, no card twice.</param>
    public Deal(IEnumerable<SeatCards> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        Seats = [.. seats.OrderBy(s => s.Seat)];
        if (Seats.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Seats.Length}.", nameof(seats));
        }

        var dealt = new HashSet<Card>();
        for (var i = 0; i < Seats.Length; i++)
        {
            var (seat, cards) = Seats[i];
            if (seat < 0 || (i > 0 && seat == Seats[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(seats));
            }

            if (cards.IsDefault || cards.Length != Hand.Size)
            {
                throw new ArgumentException($"Seat {seat} gets {Hand.Size} cards.", nameof(seats));
            }

            foreach (var card in cards)
            {
                if (!dealt.Add(card))
                {
                    throw new ArgumentException($"Seat {seat} holds a card another seat holds, or one card twice.", nameof(seats));
                }
            }
        }
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatCards> Seats { get; }

    /// <summary>The seats dealt in, ascending.</summary>
    public IEnumerable<int> SeatNumbers => Seats.Select(s => s.Seat);

    public ImmutableArray<Card> CardsOf(int seat)
    {
        foreach (var (s, cards) in Seats)
        {
            if (s == seat)
            {
                return cards;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the deal.", nameof(seat));
    }

    /// <summary>
    /// Deals five cards to each seat from the 32 shuffled by <paramref name="source"/>: every one of the deck's orders is as
    /// likely as any other (Fisher–Yates, drawing only as many cards as are dealt). A seat's cards are five in a row of the
    /// shuffled deck — as fair as dealing them round the table, and a fold changes nobody's later cards.
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        var deck = Card.Deck.ToArray();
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
        var dealt = new List<SeatCards>(seats.Count);
        foreach (var seat in seats.Order())
        {
            dealt.Add(new SeatCards(seat, [.. deck.AsSpan(at, Hand.Size)]));
            at += Hand.Size;
        }

        return new Deal(dealt);
    }
}
