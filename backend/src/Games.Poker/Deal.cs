using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.Poker;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The operating system's cryptographic generator (CLAUDE.md rule 15), as the other card games' rules have it: what a bot draws its
/// choices from. <c>GetInt32</c> draws by rejection, so every value is exactly as likely as any other.
/// </summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>The two cards a seat is dealt face down, in the order they were dealt.</summary>
public readonly record struct Hole(Card First, Card Second)
{
    public ImmutableArray<Card> Cards => [First, Second];

    public bool Contains(Card card) => First == card || Second == card;
}

/// <summary>A seat and the two cards it was dealt.</summary>
public readonly record struct SeatHole(int Seat, Hole Hole);

/// <summary>
/// Two cards face down for each of two to nine seats, and the five cards of the board — all drawn at the deal, from one
/// shuffle. It holds EVERY card of the round: it never leaves the server whole, and a card of the board leaves it only
/// once its street has come (docs/HOP-DONG-POKER.md §8).
/// </summary>
public sealed class Deal
{
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 9;

    public const int HoleSize = 2;

    public const int BoardSize = 5;

    /// <param name="holes">One hole per seat, no seat twice.</param>
    /// <param name="board">Five cards, in the order the streets turn them: three on the flop, the turn, the river. No card of the deal twice.</param>
    public Deal(IEnumerable<SeatHole> holes, IEnumerable<Card> board)
    {
        ArgumentNullException.ThrowIfNull(holes);
        ArgumentNullException.ThrowIfNull(board);
        Holes = [.. holes.OrderBy(h => h.Seat)];
        Board = [.. board];
        if (Holes.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Holes.Length}.", nameof(holes));
        }

        if (Board.Length != BoardSize)
        {
            throw new ArgumentException($"A board has {BoardSize} cards, not {Board.Length}.", nameof(board));
        }

        var dealt = new HashSet<Card>(Board);
        if (dealt.Count != BoardSize)
        {
            throw new ArgumentException("The board holds a card twice.", nameof(board));
        }

        for (var i = 0; i < Holes.Length; i++)
        {
            var (seat, hole) = Holes[i];
            if (seat < 0 || (i > 0 && seat == Holes[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(holes));
            }

            if (!dealt.Add(hole.First) || !dealt.Add(hole.Second))
            {
                throw new ArgumentException($"Seat {seat} holds a card dealt elsewhere.", nameof(holes));
            }
        }
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHole> Holes { get; }

    /// <summary>The five cards of the board, flop first.</summary>
    public ImmutableArray<Card> Board { get; }

    /// <summary>The seats dealt in, ascending.</summary>
    public IEnumerable<int> Seats => Holes.Select(h => h.Seat);

    public Hole HoleOf(int seat)
    {
        foreach (var (s, hole) in Holes)
        {
            if (s == seat)
            {
                return hole;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the deal.", nameof(seat));
    }

    /// <summary>
    /// Deals two cards to each seat and five to the board from a deck shuffled by <paramref name="source"/>: every one of
    /// the deck's orders is as likely as any other (Fisher–Yates, drawing only as many cards as are dealt). The seats get
    /// the first cards drawn, two each in ascending seat order; the board the next five.
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        var deck = Enumerable.Range(0, Card.DeckSize).ToArray();
        var needed = (seats.Count * HoleSize) + BoardSize;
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
        var holes = new List<SeatHole>(seats.Count);
        foreach (var seat in seats.Order())
        {
            holes.Add(new SeatHole(seat, new Hole(new Card(deck[at]), new Card(deck[at + 1]))));
            at += HoleSize;
        }

        return new Deal(holes, deck.Skip(at).Take(BoardSize).Select(code => new Card(code)));
    }

    /// <summary>
    /// The seat of the dealer's button (docs/THIET-KE-POKER.md §3 R4): the first seat of the deal after the button of the
    /// table's previous round, around the table — dealt in again or not; at the table's first round a seat drawn by
    /// <paramref name="source"/>.
    /// </summary>
    public static int ChooseButton(Deal deal, int? previousButton, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(source);
        if (previousButton is not { } before)
        {
            return deal.Holes[source.NextBelow(deal.Holes.Length)].Seat;
        }

        foreach (var (seat, _) in deal.Holes)
        {
            if (seat > before)
            {
                return seat;
            }
        }

        return deal.Holes[0].Seat;
    }
}
