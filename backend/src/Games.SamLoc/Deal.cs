using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.SamLoc;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The operating system's cryptographic generator (CLAUDE.md rule 15), as Tiến Lên's and Phỏm's rules have it: what a bot
/// draws its choices from. <c>GetInt32</c> draws by rejection, so every value is exactly as likely as any other.
/// </summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat and the cards it holds.</summary>
public readonly record struct SeatHand(int Seat, CardSet Hand);

/// <summary>
/// What a round starts from: ten cards for each of two to five seats — "Quy định số người chơi trong mỗi ván từ 2 đến 5
/// người. Mỗi người chơi sẽ được chia 10 lá bài khi bắt đầu" (lc_sam.png) — and the seat that leads when nobody declares
/// Sâm. The 52 − 10 × seats cards left over are dealt to nobody.
/// </summary>
public sealed class Deal
{
    /// <summary>"Mỗi người chơi sẽ được chia 10 lá bài": the client starts the declaring when its tenth card has landed (SamFullScreenGameView.ts:1310).</summary>
    public const int HandSize = 10;

    /// <summary>"Số người chơi trong mỗi ván từ 2 đến 5 người."</summary>
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 5;

    /// <param name="hands">One hand of ten cards per seat, no card twice.</param>
    /// <param name="firstSeat">The seat that leads when nobody declares Sâm.</param>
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

    /// <summary>By ascending seat: the order of play.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>
    /// The seat that leads when nobody declares Sâm (a seat that declares leads instead), and the first seat asked when
    /// two seats win at the deal (<see cref="InstantWins.Winner"/>).
    /// </summary>
    public int FirstSeat { get; }

    /// <summary>
    /// Shuffles the 52 cards (Fisher–Yates: every order equally likely when the source is uniform), gives the first ten
    /// to the lowest seat, the next ten to the next seat and so on, then names the seat that leads when nobody declares:
    /// <paramref name="previousWinner"/> when it is dealt in — the seat that won this table's previous round (owner,
    /// answer S10) — and otherwise a seat drawn at random. The source is asked 51 times for the shuffle (bounds 52 down to
    /// 2) and ONCE more, whether the draw is used or not: every deal asks it the same questions.
    /// </summary>
    /// <param name="seats">The seats that play this round: two to five, each once.</param>
    /// <param name="previousWinner">The seat that won the table's previous round, or null (a table's first round).</param>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source, int? previousWinner)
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
        var drawn = ordered[Draw(source, ordered.Length)];
        var first = previousWinner is { } winner && ordered.Contains(winner) ? winner : drawn;
        return new Deal(hands, first);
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
