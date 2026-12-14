namespace Games.Phom;

/// <summary>
/// The rules a round of Phỏm is played under, where the versions differ: what a card eaten costs, what a win costs, which seat
/// covers the table for a win, whether a lay or a send that leaves one card wins, and so what the server holds at the deal. Dealing, turns, eating, laying, sending, the places
/// of a round played out and "móm" are the family's and the same in every version (<see cref="Round"/>, <see cref="Settlement"/>).
/// A round is started with them (<see cref="Round.Start"/>), carries them to its end, and its outcome is settled by them
/// (<see cref="RoundOutcome.Rules"/>) — so a round cannot be played under one version's rules and paid by another's. The
/// versions are in their folders (FlatEats/FlatEatsRules.cs); this level names none, and only this assembly makes one.
/// </summary>
public abstract class PhomRuleSet
{
    private protected PhomRuleSet()
    {
    }

    /// <summary>
    /// The most a seat can owe for EACH other seat of a round, in stakes: what it pays that seat for its cards eaten, and its
    /// share of a win it covers. STATED, not derived: the version argues it and its tests reach it (MaximumLossTests).
    /// </summary>
    public abstract int MostOwedPerOtherSeat { get; }

    /// <summary>
    /// What a card eaten costs its owner, in stakes, above zero: the eater ate <paramref name="eatenBefore"/> cards earlier in
    /// the round, and eats this one in its laying turn when <paramref name="isFinal"/> ("cây chốt").
    /// </summary>
    public abstract int EatPriceInStakes(int eatenBefore, bool isFinal);

    /// <summary>
    /// What every other seat pays a seat that won the round by <paramref name="ending"/> — never <see cref="RoundEnding.Played"/>
    /// —, in stakes; <paramref name="fullWin"/>: every card of the winner's hand in a meld ("ù tròn").
    /// </summary>
    public abstract int WinPriceInStakes(RoundEnding ending, bool fullWin);

    /// <summary>
    /// Whether, in its laying turn, a lay or a send that leaves a seat exactly one card — the card it would throw — wins the round
    /// (<see cref="RoundEnding.LaidWin"/>, <see cref="RoundEnding.SentWin"/>: "ù gửi"). A lay or a send that leaves no card is
    /// refused in every version.
    /// </summary>
    public abstract bool WinsWithOneCardLeft { get; }

    /// <summary>
    /// The most a seat can OWE in a round of <paramref name="players"/> seats, in stakes: <see cref="MostOwedPerOtherSeat"/> for
    /// each other seat. The server holds it at the deal (<see cref="MaximumLoss"/>), and a seat that would owe more cannot be
    /// built (<see cref="SeatSettlement"/>): a number changed without its argument stops at the settlement, before any money moves.
    /// </summary>
    public int MaximumOwedInStakes(int players)
    {
        Settlement.RequirePlayers(players);
        return (players - 1) * MostOwedPerOtherSeat;
    }

    /// <summary>
    /// The most a player can lose in one round at this stake — what the server holds at the deal so that everything a seat
    /// owes is paid. What a seat RECEIVES (eat money) is not counted against it: the hold covers the worst case.
    /// </summary>
    public long MaximumLoss(long stake, int players)
    {
        Settlement.RequireStake(this, stake, players);
        return MaximumOwedInStakes(players) * stake;
    }

    /// <summary>
    /// The seat that pays the whole table's share of the win of <paramref name="winnerSeat"/> ("đền làng"), from the round as it
    /// stood when the seat won; null when nobody covers. Never the winner.
    /// </summary>
    internal abstract int? CoveringSeat(RoundState state, int winnerSeat);
}
