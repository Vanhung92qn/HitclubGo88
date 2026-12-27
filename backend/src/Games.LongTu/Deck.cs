using System.Security.Cryptography;

namespace Games.LongTu;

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
/// The one deck a round is dealt from: 52 cards, coded as the client reads them — suit <c>code % 4 + 1</c>, rank
/// <c>⌊code / 4⌋ + 1</c> (T604/GameCardSprite.ts:126-142, asked with <c>GAME.BINH</c> at T595/LongTuEntryButton.ts:70-76). A card's SCORE
/// is its rank, the ace counting one: <c>getCardValue</c> (T595/LongTuData.ts:91-93) — the client sums the same way for the totals it shows
/// (T595/LongTuController.ts:429-443; contract §1).
/// </summary>
public static class Deck
{
    /// <summary>How many cards the deck holds.</summary>
    public const int Cards = 52;

    /// <summary>How many cards a side gets.</summary>
    public const int PerSide = 4;

    /// <summary>How many ranks: ace (1) to king (13).</summary>
    public const int Ranks = 13;

    /// <summary>How many cards of each rank.</summary>
    public const int Suits = 4;

    /// <summary>The highest score a side can reach: four kings.</summary>
    public const int MostScore = PerSide * Ranks;

    public static bool IsCard(int code) => code is >= 0 and < Cards;

    /// <summary>What <paramref name="code"/> scores: 1 for an ace, 13 for a king.</summary>
    public static int ScoreOf(int code) => IsCard(code)
        ? (code / Suits) + 1
        : throw new ArgumentOutOfRangeException(nameof(code), code, "Not a card of the deck.");

    /// <summary>What <paramref name="cards"/> score together.</summary>
    public static int ScoreOf(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var score = 0;
        foreach (var card in cards)
        {
            score += ScoreOf(card);
        }

        return score;
    }

    /// <summary>
    /// <paramref name="count"/> cards of the deck, each distinct, drawn evenly: a partial Fisher-Yates shuffle, so every selection in every
    /// order is equally likely.
    /// </summary>
    public static int[] Draw(IRandomSource random, int count) => DrawFrom(random, All(), count);

    /// <summary>Every card of the deck, in order.</summary>
    public static int[] All()
    {
        var deck = new int[Cards];
        for (var card = 0; card < deck.Length; card++)
        {
            deck[card] = card;
        }

        return deck;
    }

    /// <summary>
    /// <paramref name="count"/> of <paramref name="pool"/>, each drawn evenly and distinct. <paramref name="pool"/> is shuffled in place:
    /// hand in a copy.
    /// </summary>
    public static int[] DrawFrom(IRandomSource random, int[] pool, int count)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(pool);
        if (count < 0 || count > pool.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, $"At most the {pool.Length} cards of the pool.");
        }

        var drawn = new int[count];
        for (var taken = 0; taken < count; taken++)
        {
            var pick = taken + random.NextBelow(pool.Length - taken);
            (pool[taken], pool[pick]) = (pool[pick], pool[taken]);
            drawn[taken] = pool[taken];
        }

        return drawn;
    }

    /// <summary>How many cards of each rank are left once <paramref name="shown"/> is out of the deck, rank 1 first.</summary>
    public static int[] RanksLeft(IEnumerable<int> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var left = new int[Ranks];
        Array.Fill(left, Suits);
        foreach (var card in shown)
        {
            left[ScoreOf(card) - 1]--;
        }

        if (Array.Exists(left, count => count < 0))
        {
            throw new ArgumentException("A card was shown more than four times of its rank.", nameof(shown));
        }

        return left;
    }
}

/// <summary>
/// One round's eight cards: four to the blue side, four to the red, all distinct, in the order they are turned over (contract §1). The
/// first three of each side are turned over one a betting turn; the fourth decides the round.
/// </summary>
public sealed record Deal
{
    private readonly int[] _blue;
    private readonly int[] _red;

    private Deal(int[] blue, int[] red)
    {
        (_blue, _red) = (blue, red);
    }

    /// <summary>The blue side's cards, the first turned over first.</summary>
    public IReadOnlyList<int> Blue => _blue;

    /// <summary>The red side's cards, the first turned over first.</summary>
    public IReadOnlyList<int> Red => _red;

    /// <summary>What the blue side's four cards score (the wire's <c>rs.bSS</c>).</summary>
    public int BlueScore => Deck.ScoreOf(_blue);

    /// <summary>What the red side's four cards score (the wire's <c>rs.rSS</c>).</summary>
    public int RedScore => Deck.ScoreOf(_red);

    /// <summary>Who won (the wire's <c>rs.wS</c>): the higher score, or a draw.</summary>
    public RoundOutcome Outcome => OutcomeOf(BlueScore, RedScore);

    /// <summary>Every card of the deal, blue's first.</summary>
    public IEnumerable<int> Cards => _blue.Concat(_red);

    public static RoundOutcome OutcomeOf(int blueScore, int redScore) => blueScore.CompareTo(redScore) switch
    {
        > 0 => RoundOutcome.Blue,
        < 0 => RoundOutcome.Red,
        _ => RoundOutcome.Draw,
    };

    /// <summary>A deal of <paramref name="blue"/> and <paramref name="red"/>: four cards each, all eight distinct.</summary>
    public static Deal Of(IReadOnlyList<int> blue, IReadOnlyList<int> red)
    {
        ArgumentNullException.ThrowIfNull(blue);
        ArgumentNullException.ThrowIfNull(red);
        if (blue.Count != Deck.PerSide || red.Count != Deck.PerSide)
        {
            throw new ArgumentException($"A side gets {Deck.PerSide} cards.", nameof(blue));
        }

        if (!blue.All(Deck.IsCard) || !red.All(Deck.IsCard))
        {
            throw new ArgumentOutOfRangeException(nameof(blue), "Every card is 0..51.");
        }

        if (blue.Concat(red).Distinct().Count() != 2 * Deck.PerSide)
        {
            throw new ArgumentException("The eight cards of a deal are all different: one deck, dealt once.", nameof(blue));
        }

        return new Deal([.. blue], [.. red]);
    }

    /// <summary>A fair round's deal: eight cards drawn evenly from the deck, blue's four first.</summary>
    public static Deal Draw(IRandomSource random)
    {
        var cards = Deck.Draw(random, 2 * Deck.PerSide);
        return new Deal([.. cards[..Deck.PerSide]], [.. cards[Deck.PerSide..]]);
    }

    /// <summary>This deal with the LAST card of each side replaced — what a lever lays at the close (contract §8.3).</summary>
    public Deal WithLastCards(int blue, int red)
    {
        var withBlue = (int[])_blue.Clone();
        var withRed = (int[])_red.Clone();
        withBlue[^1] = blue;
        withRed[^1] = red;
        return Of(withBlue, withRed);
    }

    /// <summary>The cards each side has turned over by the time betting turn <paramref name="turn"/> opens (0, 1, 2: one, two, three).</summary>
    public (IReadOnlyList<int> Blue, IReadOnlyList<int> Red) Shown(int turn) => turn is >= 0 and < RoundRules.Turns
        ? (_blue[..(turn + 1)], _red[..(turn + 1)])
        : throw new ArgumentOutOfRangeException(nameof(turn), turn, $"A betting turn is 0..{RoundRules.Turns - 1}.");

    public bool Equals(Deal? other) =>
        other is not null && _blue.AsSpan().SequenceEqual(other._blue) && _red.AsSpan().SequenceEqual(other._red);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var card in Cards)
        {
            hash.Add(card);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(",", _blue)}|{string.Join(",", _red)}]";
}
