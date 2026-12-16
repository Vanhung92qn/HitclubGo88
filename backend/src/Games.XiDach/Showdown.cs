namespace Games.XiDach;

/// <summary>
/// A hand's result against the dealer, as the client's <c>winLose</c> writes it (Config3966.ts:227-240: "2" win x2 … "-2" lose x2).
/// </summary>
public enum HandResult
{
    /// <summary>The player pays the stake and once more: the dealer has a Xì Bàng or a Ngũ Linh (the rules image).</summary>
    LoseDouble = -2,

    Lose = -1,

    /// <summary>The stake comes back.</summary>
    Tie = 0,

    /// <summary>One eats one: a Xì Dách, or the better hand.</summary>
    Win = 1,

    /// <summary>One eats two: a Xì Bàng or a Ngũ Linh (the rules image).</summary>
    WinDouble = 2,
}

/// <summary>
/// The rules image's comparisons (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §11.3) with the owner's answers to what it leaves open (Q4–Q6,
/// 2026-11-06) — the table of docs/THIET-KE-XI-HOANG-GIA.md §4.2. Pure.
/// </summary>
public static class Showdown
{
    /// <summary>
    /// The result of <paramref name="player"/> against <paramref name="dealer"/> — the dealer's cards at the moment its result was
    /// fixed: the deal for a natural on either side, the dealer's check otherwise. A dealer that busts after checking a hand does not
    /// change that hand's result (THIET-KE §4.4).
    /// </summary>
    public static HandResult Of(Hand player, Hand dealer)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(dealer);

        // A natural ends the dealer's round at the deal; Xì Bàng above Xì Dách, two of a kind tie. Every other hand loses — twice to a
        // Xì Bàng, even one under age: nobody had a turn to draw (Q5).
        if (dealer.IsNatural)
        {
            if (player.IsNatural)
            {
                return player.Kind == dealer.Kind
                    ? HandResult.Tie
                    : player.Kind == HandKind.DoubleAces ? HandResult.WinDouble : HandResult.LoseDouble;
            }

            return dealer.Kind == HandKind.DoubleAces ? HandResult.LoseDouble : HandResult.Lose;
        }

        // A player's natural wins at the deal: one eats two for a Xì Bàng, one for a Xì Dách.
        if (player.IsNatural)
        {
            return player.Kind == HandKind.DoubleAces ? HandResult.WinDouble : HandResult.Win;
        }

        // Past the deal the dealer checks only from 15 — or with five cards (the rules image). A plan that checks earlier is a bug:
        // refuse rather than pay by it (rule 16).
        if (dealer.IsUnderage(Hand.DealerAge))
        {
            throw new InvalidOperationException(
                $"The dealer checked at {dealer.Total} with {dealer.Cards.Count} cards: it needs {Hand.DealerAge} (the rules image).");
        }

        // A Ngũ Linh beats everything but a natural and another Ngũ Linh, twice; two of them: the lower total wins, a tie when equal.
        if (player.Kind == HandKind.FiveCards)
        {
            if (dealer.Kind != HandKind.FiveCards)
            {
                return HandResult.WinDouble;
            }

            return player.Total == dealer.Total
                ? HandResult.Tie
                : player.Total < dealer.Total ? HandResult.WinDouble : HandResult.LoseDouble;
        }

        // Under 16, or 28 and over: lost whatever the dealer does, and only once (Q5).
        if (LosesWhateverTheDealer(player))
        {
            return HandResult.Lose;
        }

        // The dealer's Ngũ Linh takes every other open hand twice.
        if (dealer.Kind == HandKind.FiveCards)
        {
            return HandResult.LoseDouble;
        }

        // A busted dealer pays every hand not above 21 and ties every busted one (Q4).
        if (dealer.IsBusted)
        {
            return player.IsBusted ? HandResult.Tie : HandResult.Win;
        }

        if (player.IsBusted)
        {
            return HandResult.Lose;
        }

        return player.Total == dealer.Total
            ? HandResult.Tie
            : player.Total > dealer.Total ? HandResult.Win : HandResult.Lose;
    }

    /// <summary>
    /// A hand that has lost once its turn is over, whatever the dealer does: under 16 ("non") or 28 and over (the rules image, Q5).
    /// </summary>
    public static bool LosesWhateverTheDealer(Hand player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Kind == HandKind.OverPoint || player.IsUnderage(Hand.PlayerAge);
    }

    /// <summary>The side bets' pair: the first two cards of one rank — a ten and a king are not one (Q8: by points it would pay back 210 %).</summary>
    public static bool IsPair(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Count >= 2 && cards[0].Rank == cards[1].Rank;
    }
}
