using System.Security.Cryptography;

namespace Games.Blackjack;

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator, drawing by rejection, so without modulo bias.</summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// Eight decks, fresh for every round (the rules image; owner 2026-11-01, Q5). There is no shuffled stack anywhere: each card is
/// drawn uniformly from those not yet out in the round, when it is needed — the same as dealing the top of a uniformly shuffled
/// shoe, with no future card in existence to leak. What is out is all a shoe needs to know, so a round read back from the
/// database goes on drawing as if it had never left memory.
/// </summary>
public static class Shoe
{
    public const int Decks = 8;

    /// <summary>416 cards.</summary>
    public const int Size = Decks * Card.Count;

    /// <summary>One card among those of the shoe that <paramref name="used"/> does not hold: one draw of the source.</summary>
    public static Card Draw(IEnumerable<Card> used, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(random);

        var left = new int[Card.Count];
        Array.Fill(left, Decks);
        var remaining = Size;
        foreach (var card in used)
        {
            if (--left[card.Code] < 0)
            {
                throw new InvalidOperationException($"Card {card.Code} is out more than {Decks} times.");
            }

            remaining--;
        }

        if (remaining == 0)
        {
            throw new InvalidOperationException("The shoe is empty.");
        }

        var pick = random.NextBelow(remaining);
        if (pick < 0 || pick >= remaining)
        {
            throw new InvalidOperationException($"The random source drew {pick}, outside [0, {remaining}).");
        }

        for (var code = 0; code < Card.Count; code++)
        {
            if (pick < left[code])
            {
                return new Card(code);
            }

            pick -= left[code];
        }

        throw new InvalidOperationException("The shoe's count of cards is wrong.");
    }
}
