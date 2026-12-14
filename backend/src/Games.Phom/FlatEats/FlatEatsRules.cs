namespace Games.Phom.FlatEats;

/// <summary>
/// Phỏm as Sunwin plays it — the owner's rules of 2026-10-26 (docs/HOP-DONG-PHOM.md §8.3); the client has no rule sheet:
/// <list type="bullet">
/// <item>a card eaten costs its owner <see cref="EatStakes"/>, whatever the eater ate before; the card eaten in the eater's
///   laying turn ("cây chốt") <see cref="FinalEatStakes"/>;</item>
/// <item>a win ("ù", "ù tròn", "ù khan"): every other seat pays the winner <see cref="WinStakes"/>, a full hand or not;</item>
/// <item>the seat <see cref="EatsThatCover"/> of whose cards the winner ate pays the whole table's share ("đền làng").</item>
/// </list>
/// </summary>
public sealed class FlatEatsRules : PhomRuleSet
{
    /// <summary>What every other seat pays a seat that declares ("ù"), in stakes.</summary>
    public const int WinStakes = 5;

    /// <summary>The price of a card eaten, in stakes.</summary>
    public const int EatStakes = 1;

    /// <summary>The price of the card eaten in the eater's laying turn ("ăn chốt"), in stakes.</summary>
    public const int FinalEatStakes = 4;

    /// <summary>How many of one seat's cards the winner must have eaten for that seat to cover the table ("đền").</summary>
    public const int EatsThatCover = 3;

    /// <summary>
    /// The most one seat's cards cost it to ONE eater: a seat eats three cards in a round at the most — each in a meld of its
    /// own, three melds of three in its ten cards, and none once it has laid — and one of them at the most is the final card,
    /// eaten in the laying turn in which the eater then lays.
    /// </summary>
    public const int MostEatenStakesPerEater = (2 * EatStakes) + FinalEatStakes;

    private FlatEatsRules()
    {
    }

    /// <summary>The rules every round of Sunwin's Phỏm is played under.</summary>
    public static FlatEatsRules Rules { get; } = new();

    /// <summary>
    /// Eleven: every other seat eats three of the seat's cards, one of them the final card (<see cref="MostEatenStakesPerEater"/>),
    /// and the seat then covers the table for a win, <see cref="WinStakes"/> for each other seat — more than the four of a seat that
    /// never laid. The bound is an argument, not a search: a seat eats at most three cards (one per meld), never after it laid, and
    /// at most one of them final; the winner ate at most three, so one seat at most covers. MaximumLossTests reaches it exactly at
    /// two seats; no random round of RoundPropertyTests goes beyond it.
    /// </summary>
    public override int MostOwedPerOtherSeat => MostEatenStakesPerEater + WinStakes;

    /// <summary>No: a lay or a send never ends the round; the seat throws its last card (docs/HOP-DONG-PHOM.md §8.1).</summary>
    public override bool WinsWithOneCardLeft => false;

    public override int EatPriceInStakes(int eatenBefore, bool isFinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(eatenBefore);
        return isFinal ? FinalEatStakes : EatStakes;
    }

    public override int WinPriceInStakes(RoundEnding ending, bool fullWin) => ending switch
    {
        RoundEnding.Win or RoundEnding.DryWin => WinStakes,
        _ => throw new ArgumentOutOfRangeException(nameof(ending), ending, "Only a win has a price."),
    };

    /// <summary>
    /// The seat three of whose cards the winner ate. A seat eats three cards at the most (three melds of their own in ten cards),
    /// so at most one seat covers.
    /// </summary>
    internal override int? CoveringSeat(RoundState state, int winnerSeat)
    {
        int? covering = null;
        foreach (var victim in state.Eats.Where(e => e.EaterSeat == winnerSeat).GroupBy(e => e.VictimSeat))
        {
            if (victim.Count() >= EatsThatCover)
            {
                covering = victim.Key;
            }
        }

        return covering;
    }
}
