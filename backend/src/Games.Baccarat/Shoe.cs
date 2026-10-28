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
/// Eight decks, shuffled anew for every round (owner 2026-10-28, docs/THIET-KE-BACCARAT.md §4.1): rounds are independent, so
/// each round's MD5 stands alone, nothing carries over to count, and the odds are exactly the first coup of an eight-deck
/// shoe (docs/HOP-DONG-BACCARAT.md §9.2). Each card is drawn uniformly from those still in the shoe — the same as dealing
/// the top of a uniformly shuffled shoe.
/// </summary>
public sealed class Shoe
{
    public const int Decks = 8;

    /// <summary>416 cards.</summary>
    public const int Size = Decks * Card.Count;

    private readonly IRandomSource _random;
    private readonly int[] _left = [.. Enumerable.Repeat(Decks, Card.Count)];
    private int _remaining = Size;

    public Shoe(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        _random = random;
    }

    /// <summary>A fresh shoe's coup, dealt by the tableau: Player, Banker, Player, Banker, then any third cards.</summary>
    public static Coup Deal(IRandomSource random) => new Shoe(random).DealCoup();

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
