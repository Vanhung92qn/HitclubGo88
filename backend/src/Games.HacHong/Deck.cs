using System.Security.Cryptography;

namespace Games.HacHong;

/// <summary>
/// Where every random choice of a round comes from: injected, so the rules hold no randomness of their own (CLAUDE.md §8).
/// </summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The four suits, by the client's own number: <c>suit = card % 4</c>, 0 spades, 1 clubs, 2 diamonds, 3 hearts
/// (assets/subgames/hachong/scripts/T120/HHCardResult.ts:118 names the reveal animations "Spade", "Club", "Diamond", "Heart" in that
/// order). Spades and clubs are the black ones (assets/scripts/T120/HHUtils.ts:101-105).
/// </summary>
public enum Suit
{
    Spade = 0,
    Club = 1,
    Diamond = 2,
    Heart = 3,
}

/// <summary>
/// The 52-card deck as the client indexes it: a card is 0..51, <c>rank = card / 4</c> (0 is the ace, 12 the king) and
/// <c>suit = card % 4</c> (assets/scripts/T120/HHUtils.ts:107-116, 137-142). Both numbers go on the wire as the card's index
/// (<c>rs.d</c>), so nothing here may be renumbered.
/// </summary>
public static class Deck
{
    /// <summary>How many cards.</summary>
    public const int Cards = 52;

    /// <summary>How many suits.</summary>
    public const int Suits = 4;

    /// <summary>How many ranks: ace (0) to king (12).</summary>
    public const int Ranks = 13;

    /// <summary>How many cards a round deals.</summary>
    public const int Dealt = 3;

    public static bool IsCard(int card) => card is >= 0 and < Cards;

    public static bool IsRank(int rank) => rank is >= 0 and < Ranks;

    public static bool IsSuit(int suit) => suit is >= 0 and < Suits;

    /// <summary>The card's rank, 0 the ace and 12 the king.</summary>
    public static int RankOf(int card) => IsCard(card)
        ? card / Suits
        : throw new ArgumentOutOfRangeException(nameof(card), card, "Not a card.");

    /// <summary>The card's suit.</summary>
    public static Suit SuitOf(int card) => IsCard(card)
        ? (Suit)(card % Suits)
        : throw new ArgumentOutOfRangeException(nameof(card), card, "Not a card.");

    /// <summary>The card of a rank and a suit.</summary>
    public static int CardOf(int rank, Suit suit) => IsRank(rank) && IsSuit((int)suit)
        ? (rank * Suits) + (int)suit
        : throw new ArgumentOutOfRangeException(nameof(rank), rank, "Not a rank and a suit.");

    /// <summary>Spades and clubs are black; diamonds and hearts are red (assets/scripts/T120/HHUtils.ts:101-105).</summary>
    public static bool IsBlack(Suit suit) => suit is Suit.Spade or Suit.Club;

    /// <summary>
    /// <see cref="Dealt"/> different cards, in the order they are dealt, each hand equally likely: a partial Fisher-Yates over the
    /// whole deck, every draw from <paramref name="random"/>.
    /// </summary>
    public static int[] DealWithout(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var deck = new int[Cards];
        for (var card = 0; card < deck.Length; card++)
        {
            deck[card] = card;
        }

        var hand = new int[Dealt];
        for (var at = 0; at < hand.Length; at++)
        {
            var pick = at + random.NextBelow(Cards - at);
            (deck[at], deck[pick]) = (deck[pick], deck[at]);
            hand[at] = deck[at];
        }

        return hand;
    }
}
