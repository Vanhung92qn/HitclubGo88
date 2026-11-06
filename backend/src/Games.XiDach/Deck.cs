using System.Security.Cryptography;

namespace Games.XiDach;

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
/// One deck of 52, fresh for every round (the rules image: "bộ bài tây 52 lá"; owner 2026-11-06, Q18). There is no shuffled stack
/// anywhere: each card is drawn uniformly from those not yet out in the round, when it is needed — the same as dealing the top of a
/// uniformly shuffled deck, with no future card in existence to leak. What is out is all a deck needs to know, so a round read back
/// from the database goes on drawing as if it had never left memory (Blackjack's shoe, docs/THIET-KE-BLACKJACK.md §4).
/// </summary>
public static class Deck
{
    /// <summary>One card among those that <paramref name="used"/> does not hold: one draw of the source.</summary>
    public static Card Draw(IEnumerable<Card> used, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(random);

        var left = new bool[Card.Count];
        Array.Fill(left, true);
        var remaining = Card.Count;
        foreach (var card in used)
        {
            if (!left[card.Index])
            {
                throw new InvalidOperationException($"Card {card.Code} is out twice: one deck holds it once.");
            }

            left[card.Index] = false;
            remaining--;
        }

        if (remaining == 0)
        {
            throw new InvalidOperationException("The deck is empty.");
        }

        var pick = random.NextBelow(remaining);
        if (pick < 0 || pick >= remaining)
        {
            throw new InvalidOperationException($"The random source drew {pick}, outside [0, {remaining}).");
        }

        for (var index = 0; index < Card.Count; index++)
        {
            if (!left[index])
            {
                continue;
            }

            if (pick == 0)
            {
                return new Card(index);
            }

            pick--;
        }

        throw new InvalidOperationException("The deck's count of cards is wrong.");
    }

    /// <summary>
    /// A drawer that keeps <paramref name="used"/> up to date: each call draws one card not yet out — the round's cards so far, every
    /// hand's and the dealer's — and records it. The shape <see cref="DealerPlan"/> and <see cref="AutoDraw"/> ask for.
    /// </summary>
    public static Func<IReadOnlyList<Card>, Card> Drawer(ICollection<Card> used, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(random);
        return _ =>
        {
            var card = Draw(used, random);
            used.Add(card);
            return card;
        };
    }
}
