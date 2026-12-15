namespace Games.Lieng;

/// <summary>
/// The rules a round of Liêng is played under, where the versions differ: how many betting rounds it has. The cards, the
/// hands and their order, the ante, the squeeze, the raises within a betting round, the machine's move, the cards shown and
/// the settlement are the family's and the same in every version (<see cref="Round"/>, <see cref="Settlement"/>). A round is
/// dealt with them (<see cref="RoundSetup.Rules"/>) and carries them to its end, so a round cannot be started under one
/// version and go on under another. The versions are in their folders (OneBettingRound/OneBettingRoundRules.cs); this level
/// names none, and only this assembly makes one.
/// </summary>
public abstract class LiengRuleSet
{
    private protected LiengRuleSet()
    {
    }

    /// <summary>
    /// The betting rounds a round has at the most, 1 or more. A betting round is over when every seat that can still bet has
    /// acted in it and has the table's bet; while more are left, the next opens with the seat that bet first
    /// (<see cref="RoundSetup.FirstSeat"/>) or the next one after it that can still bet, every seat to act again, the bets
    /// as they stand. The round goes to the hands after the last one, or as soon as one seat or none can still bet.
    /// </summary>
    public abstract int BettingRounds { get; }
}
