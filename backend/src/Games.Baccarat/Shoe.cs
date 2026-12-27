using System.Security.Cryptography;

namespace Games.Baccarat;

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests
/// can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// A shoe of <see cref="Decks"/> decks, shuffled anew for every round (owner 2026-10-28, docs/THIET-KE-BACCARAT.md §4.1):
/// rounds are independent, so each round's MD5 stands alone, nothing carries over to count, and the odds are exactly those of
/// the first coup off a fresh shoe (docs/HOP-DONG-BACCARAT.md §9.2). Each card is drawn uniformly from those still in the shoe
/// — the same as dealing the top of a uniformly shuffled shoe.
/// <para>
/// 🔴 How many decks is a VERSION's (<see cref="BaccaratVariants.DecksOf"/>), and it moves the odds of every gate: a pair is
/// 7.47 % of coups out of eight decks but 5.88 % out of one, so the same rate on the pair gates returns 119.5 % at eight decks
/// and 94.1 % at one. Kim Tài deals eight, Classic deals one (lead 2026-12-27, docs/THIET-KE-BACCARAT.md §4.1).
/// </para>
/// </summary>
public sealed class Shoe
{
    /// <summary>The most decks a shoe may hold: what a casino deals at most, and what keeps every count in range.</summary>
    public const int MostDecks = 8;

    private readonly IRandomSource _random;
    private readonly int[] _left;
    private int _remaining;

    public Shoe(IRandomSource random, int decks)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(decks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decks, MostDecks);
        _random = random;
        Decks = decks;
        _left = [.. Enumerable.Repeat(decks, Card.Count)];
        _remaining = Size;
    }

    /// <summary>How many decks this shoe was built from.</summary>
    public int Decks { get; }

    /// <summary>How many cards it held when fresh: 52 a deck.</summary>
    public int Size => SizeOf(Decks);

    /// <summary>How many cards a fresh shoe of <paramref name="decks"/> decks holds.</summary>
    public static int SizeOf(int decks) => decks * Card.Count;

    /// <summary>A fresh shoe's coup, dealt by the tableau: Player, Banker, Player, Banker, then any third cards.</summary>
    public static Coup Deal(IRandomSource random, int decks) => new Shoe(random, decks).DealCoup();

    /// <summary>The next card off the shoe: one draw of the source.</summary>
    public Card Draw()
    {
        if (_remaining == 0)
        {
            throw new InvalidOperationException("The shoe is empty.");
        }

        var pick = _random.NextBelow(_remaining);
        if (pick < 0 || pick >= _remaining)
        {
            throw new InvalidOperationException($"The random source drew {pick}, outside [0, {_remaining}).");
        }

        for (var code = 0; code < Card.Count; code++)
        {
            if (pick < _left[code])
            {
                _left[code]--;
                _remaining--;
                return new Card(code);
            }

            pick -= _left[code];
        }

        throw new InvalidOperationException("The shoe's count of cards is wrong.");
    }

    private Coup DealCoup()
    {
        List<Card> player = [Draw()];
        List<Card> banker = [Draw()];
        player.Add(Draw());
        banker.Add(Draw());
        var playerTwo = ThirdCardRule.PointsOf(player);
        var bankerTwo = ThirdCardRule.PointsOf(banker);
        Card? playerThird = null;
        if (ThirdCardRule.PlayerDraws(playerTwo, bankerTwo))
        {
            playerThird = Draw();
            player.Add(playerThird.Value);
        }

        if (ThirdCardRule.BankerDraws(playerTwo, bankerTwo, playerThird))
        {
            banker.Add(Draw());
        }

        return new Coup(player, banker);
    }
}
