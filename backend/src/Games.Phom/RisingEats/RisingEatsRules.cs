namespace Games.Phom.RisingEats;

/// <summary>
/// Phỏm as Hitclub and Go88 play it: their help images, read in docs/cong/SO-LUAT-NHOM-A.md §17.1 (the portal lead's decisions of
/// 2026-12-14, F1–F3):
/// <list type="bullet">
/// <item>a card eaten costs its owner by how many the EATER ate before it in the round: the first <see cref="FirstEatStakes"/>,
///   every later one <see cref="LaterEatStakes"/>; the card eaten in the eater's laying turn ("cây chốt") <see cref="FinalEatStakes"/>
///   (F1: "Ăn bài lần 1: X1", "lần 2: X2", "Ăn cây chốt: X4");</item>
/// <item>"Ù gửi": in its laying turn, a seat whose lay or send leaves it the one card it would throw wins, paid as a win (F2;
///   <see cref="RoundEnding.LaidWin"/>, <see cref="RoundEnding.SentWin"/>);</item>
/// <item>a win in the winner's own laying turn ("ù trong vòng cuối") is covered by the seat that ate the last final card of the round,
///   unless that seat is the winner; nobody covers when nobody ate a final card (F3);</item>
/// <item>"Ù tròn" <see cref="FullWinStakes"/>, every other win <see cref="WinStakes"/>.</item>
/// </list>
/// </summary>
public sealed class RisingEatsRules : PhomRuleSet
{
    /// <summary>The first card a seat eats in the round, in stakes.</summary>
    public const int FirstEatStakes = 1;

    /// <summary>Every later card a seat eats, not in its laying turn, in stakes.</summary>
    public const int LaterEatStakes = 2;

    /// <summary>The card eaten in the eater's laying turn ("ăn chốt"), in stakes: always its last.</summary>
    public const int FinalEatStakes = 4;

    /// <summary>What every other seat pays a win ("ù", "ù khan", "ù gửi"), in stakes.</summary>
    public const int WinStakes = 5;

    /// <summary>What every other seat pays a win with every card in a meld ("ù tròn"), in stakes.</summary>
    public const int FullWinStakes = 10;

    /// <summary>
    /// The most one seat's cards cost it to ONE eater: a seat eats three cards in a round at the most, the final card always its
    /// last (none once it has laid), so all three from one seat cost 1, 2 and then 4 at the most.
    /// </summary>
    public const int MostEatenStakesPerEater = FirstEatStakes + LaterEatStakes + FinalEatStakes;

    private RisingEatsRules()
    {
    }

    /// <summary>The rules every round of Hitclub's and Go88's Phỏm is played under.</summary>
    public static RisingEatsRules Rules { get; } = new();

    /// <summary>
    /// Seventeen: every other seat eats three of the seat's cards (<see cref="MostEatenStakesPerEater"/>), and the seat then pays a
    /// full win, <see cref="FullWinStakes"/> for each other seat, alone or not. An argument, not a search (§17.2): reached exactly at
    /// two seats (MaximumLossTests); at three and four seats a seat that covers lost no final card to the winner, so it owes 32 and
    /// 49 at the most, a margin the hold keeps.
    /// </summary>
    public override int MostOwedPerOtherSeat => MostEatenStakesPerEater + FullWinStakes;

    /// <summary>Yes, in the laying turn only: a turn the seat plays after it (its discard eaten) never wins so (§17.1).</summary>
    public override bool WinsWithOneCardLeft => true;

    public override int EatPriceInStakes(int eatenBefore, bool isFinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(eatenBefore);
        return isFinal ? FinalEatStakes : eatenBefore == 0 ? FirstEatStakes : LaterEatStakes;
    }

    public override int WinPriceInStakes(RoundEnding ending, bool fullWin) => ending switch
    {
        RoundEnding.Win => fullWin ? FullWinStakes : WinStakes,
        RoundEnding.DryWin or RoundEnding.LaidWin or RoundEnding.SentWin => WinStakes,
        _ => throw new ArgumentOutOfRangeException(nameof(ending), ending, "Only a win has a price."),
    };

    /// <summary>
    /// The seat that ate the last final card of the round, when the win is in the winner's own laying turn — the one turn it may eat a
    /// final card in — and the winner is not that seat. A dry win, at the deal, is never in a laying turn.
    /// </summary>
    internal override int? CoveringSeat(RoundState state, int winnerSeat)
    {
        if (state.TurnSeat != winnerSeat || !state.IsLayingTurn)
        {
            return null;
        }

        Eat? last = null;
        foreach (var eat in state.Eats)
        {
            if (eat.IsFinal)
            {
                last = eat;
            }
        }

        return last is { } final && final.EaterSeat != winnerSeat ? final.EaterSeat : null;
    }
}
