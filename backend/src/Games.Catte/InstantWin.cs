namespace Games.Catte;

/// <summary>
/// "Ăn trắng": a dealt hand that wins the round before a card is played (the rule sheet's three kinds), numbered as the client
/// numbers them in <c>wcr</c> (CatteController.ts:1159-1192): the higher number is the stronger kind when two seats have one.
/// </summary>
public enum InstantWinKind
{
    /// <summary>All six cards below six: twos to fives (an ace is the highest card, never a low one).</summary>
    AllBelowSix = 1,

    /// <summary>All six cards of one suit.</summary>
    SameSuit = 2,

    /// <summary>Four cards of one face.</summary>
    FourOfAKind = 3,
}

/// <summary>Which instant win a dealt hand is, the strongest kind when it is two.</summary>
public static class InstantWins
{
    // "Nhỏ hơn 6": the highest rank a card of that kind may have.
    private const int HighestBelowSix = 5;

    /// <summary>The strongest kind of instant win of a six-card hand; null when it is none.</summary>
    public static InstantWinKind? KindOf(CardSet hand)
    {
        if (hand.Count != Deal.HandSize)
        {
            throw new ArgumentException($"An instant win is a dealt hand of {Deal.HandSize} cards, not {hand.Count}.", nameof(hand));
        }

        for (var face = Card.AceFace; face <= Card.KingFace; face++)
        {
            if (hand.CountOfFace(face) == Card.SuitCount)
            {
                return InstantWinKind.FourOfAKind;
            }
        }

        var suit = hand.First().Suit;
        if (hand.All(card => card.Suit == suit))
        {
            return InstantWinKind.SameSuit;
        }

        return hand.All(card => card.Rank <= HighestBelowSix) ? InstantWinKind.AllBelowSix : null;
    }
}
