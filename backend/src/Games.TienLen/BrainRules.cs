namespace Games.TienLen;

/// <summary>
/// The rules the brains weigh a move by, whatever table they sit at: <see cref="ExpertBrain"/> plays its rounds out under
/// <see cref="PlayedOut"/>, and <see cref="SightSearch"/> prices chops and held cards by <see cref="Prices"/>. A seat's memory
/// does not carry its table's rules, so every brain counts cards by these numbers; a table whose version prices otherwise needs
/// its rules handed to its brains first (docs/cong/SO-LUAT-NHOM-A.md §7).
/// </summary>
internal static class BrainRules
{
    /// <summary>
    /// Card counting with the bombs priced light: a red two held or chopped costs 6 cards, a black two 3, three pair-straights 6, a
    /// four of a kind 10, four pair-straights 10; a seat that never played pays 26, a loser of an instant win 26. A seat owes 100
    /// cards at most under these numbers (MaximumLossTests proves it): never played (26), the winner out on the 3♠ alone (26 more),
    /// and the four twos and three fours of a kind held (48).
    /// </summary>
    public static CardCountPrices Prices { get; } = new(
        redTwo: 6,
        blackTwo: 3,
        threePairStraight: 6,
        fourOfAKind: 10,
        fourPairStraight: 10,
        neverPlayed: 26,
        instantWin: 26,
        maximumBillInCards: 100);

    /// <summary>
    /// A round played out by a brain: <see cref="Prices"/>, every chop paid to its chopper. The instant wins are listed for a round
    /// that is dealt; a round played out is past its deal and never reads them.
    /// </summary>
    public static TienLenRules PlayedOut { get; } = new(
        [
            InstantWinKind.FourTwos,
            InstantWinKind.SixPairStraight,
            InstantWinKind.FivePairStraight,
            InstantWinKind.SixPairs,
            InstantWinKind.DragonStraight,
            InstantWinKind.SameColor,
        ],
        Prices,
        ChainedChopPayee.EachChopper);
}
