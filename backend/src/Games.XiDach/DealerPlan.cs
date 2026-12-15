namespace Games.XiDach;

/// <summary>What the dealer does in one step of its turn, as the client shows it (HostPlayState3966.ts, docs/HOP-DONG-XI-HOANG-GIA.md §7).</summary>
public enum DealerStepKind
{
    /// <summary>Turns its two cards over.</summary>
    Reveal = 1,

    /// <summary>Takes one card — the client draws one card a frame.</summary>
    Draw = 2,

    /// <summary>"Xét" one hand: the spotlight, the hand turned over, its result.</summary>
    Check = 3,

    /// <summary>"Xét hết": every hand left at once (the next phase, <c>le.iPAPs</c>).</summary>
    CheckAll = 4,
}

/// <summary>One step: what, with how many dealer cards after it, the card drawn (a draw), the hands checked (a check).</summary>
public sealed record DealerStep(DealerStepKind Kind, int DealerCount, Card? Card, IReadOnlyList<HandKey> Hands);

/// <summary>A hand the dealer has to check, as the dealer sees it: whose, and how many cards — never which (THIET-KE §4.4).</summary>
public sealed record OpenHand(HandKey Key, int CardCount);

/// <summary>
/// The dealer's turn, decided once, when the players are done (docs/THIET-KE-XI-HOANG-GIA.md §4.4, owner 2026-11-06 Q9): turn the two cards
/// over; draw to 15; check one by one every hand of three cards or more — the hands most likely bust or under age; while hands are left,
/// the dealer is at most 16 and may draw, draw one more; check the rest at once. The dealer looks at nothing but the number of each
/// hand's cards, as a dealer at a real table would. The cards come from <c>nextCard</c> — a uniform draw of the deck, or later an admin's
/// lever — so the plan never knows a card before it asks for it.
/// </summary>
public sealed class DealerPlan
{
    /// <summary>Hands of this many cards or more are checked one by one, before the dealer risks another card.</summary>
    public const int ChecksAloneFrom = 3;

    /// <summary>Past its age, the dealer draws again while it has at most this, and hands are left to check.</summary>
    public const int DrawsOnAtMost = 16;

    private DealerPlan(IReadOnlyList<Card> dealerCards, IReadOnlyList<DealerStep> steps, IReadOnlyDictionary<HandKey, int> checkedAt)
    {
        DealerCards = dealerCards;
        Steps = steps;
        CheckedAt = checkedAt;
    }

    /// <summary>The dealer's cards at the end of its turn: its two, then every card it drew, in order.</summary>
    public IReadOnlyList<Card> DealerCards { get; }

    /// <summary>The turn, step by step: a reveal first, then draws and checks, a "check all" last when hands are left.</summary>
    public IReadOnlyList<DealerStep> Steps { get; }

    /// <summary>For each hand, how many of the dealer's cards there were when the dealer checked it: what its result is fixed against.</summary>
    public IReadOnlyDictionary<HandKey, int> CheckedAt { get; }

    public static DealerPlan Make(IReadOnlyList<Card> firstTwo, IReadOnlyList<OpenHand> hands, Func<IReadOnlyList<Card>, Card> nextCard)
    {
        ArgumentNullException.ThrowIfNull(firstTwo);
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(nextCard);
        if (firstTwo.Count != 2)
        {
            throw new ArgumentException("The dealer's turn starts from its two cards.", nameof(firstTwo));
        }

        var dealer = Hand.Of(firstTwo);
        if (dealer.IsNatural)
        {
            throw new ArgumentException("A dealer's natural ends the round at the deal: it has no turn.", nameof(firstTwo));
        }

        if (hands.Select(h => h.Key).Distinct().Count() != hands.Count || hands.Any(h => h.CardCount is < 2 or > Hand.MostCards))
        {
            throw new ArgumentException("Each open hand once, with 2 to 5 cards.", nameof(hands));
        }

        var steps = new List<DealerStep> { new(DealerStepKind.Reveal, 2, null, []) };
        var checkedAt = new Dictionary<HandKey, int>();
        if (hands.Count == 0)
        {
            return new DealerPlan([.. dealer.Cards], steps, checkedAt);
        }

        void Draw()
        {
            var card = nextCard(dealer.Cards);
            dealer = dealer.With(card);
            steps.Add(new DealerStep(DealerStepKind.Draw, dealer.Cards.Count, card, []));
        }

        while (dealer.CanDraw && dealer.Total < Hand.DealerAge)
        {
            Draw();
        }

        var left = hands.ToList();
        if (!dealer.IsBusted && dealer.Kind != HandKind.FiveCards)
        {
            foreach (var alone in left.Where(h => h.CardCount >= ChecksAloneFrom).ToList())
            {
                steps.Add(new DealerStep(DealerStepKind.Check, dealer.Cards.Count, null, [alone.Key]));
                checkedAt[alone.Key] = dealer.Cards.Count;
                left.Remove(alone);
            }

            while (left.Count > 0 && dealer.CanDraw && dealer.Total <= DrawsOnAtMost)
            {
                Draw();
            }
        }

        if (left.Count > 0)
        {
            steps.Add(new DealerStep(DealerStepKind.CheckAll, dealer.Cards.Count, null, [.. left.Select(h => h.Key)]));
            foreach (var hand in left)
            {
                checkedAt[hand.Key] = dealer.Cards.Count;
            }
        }

        return new DealerPlan([.. dealer.Cards], steps, checkedAt);
    }
}

/// <summary>
/// "Chống non": near the end of the time to draw, a hand under its target draws until it reaches it (the rules image; at a solo table
/// always, at a public table when the player turned it on — Q14). Sunwin's client always asks for 16 (PopupSetting3966.ts:88-97); how
/// high a target may go is the version's (<see cref="XiDachVariant.AutoDrawMost"/>: Hoàng Gia's setting allows up to 18,
/// Config3966.ts:271-274), never above <see cref="CeilingTarget"/>.
/// </summary>
public static class AutoDraw
{
    public const int LeastTarget = 16;

    /// <summary>No version's target goes higher: the database holds every version's setting under it (V593's CHECK).</summary>
    public const int CeilingTarget = 21;

    /// <summary>
    /// The cards the hand draws: none when it is at its target already or may not draw. A target above <paramref name="mostTarget"/>,
    /// the version's highest, THROWS: a setting another version allows never plays here.
    /// </summary>
    public static IReadOnlyList<Card> Draws(IReadOnlyList<Card> cards, int target, int mostTarget, Func<IReadOnlyList<Card>, Card> nextCard)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(nextCard);
        if (mostTarget is < LeastTarget or > CeilingTarget)
        {
            throw new ArgumentOutOfRangeException(nameof(mostTarget), mostTarget, $"A version's highest auto-draw target is {LeastTarget} to {CeilingTarget}.");
        }

        if (target < LeastTarget || target > mostTarget)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, $"An auto-draw target is {LeastTarget} to {mostTarget}.");
        }

        var hand = Hand.Of(cards);
        var drawn = new List<Card>();
        while (hand.CanDraw && hand.Total < target)
        {
            var card = nextCard(hand.Cards);
            drawn.Add(card);
            hand = hand.With(card);
        }

        return drawn;
    }
}
