namespace Games.XiTo;

/// <summary>
/// The rules a round of Xì Tố is played under, where the versions differ: the street its betting opens in, and the cap on a
/// raise. The deck, the hands and their order, the cards chosen to turn up, who bets first in a street, the moves within a
/// street, the machine's moves and the settlement are the family's and the same in every version (<see cref="Round"/>,
/// <see cref="Settlement"/>). A round is dealt with them (<see cref="RoundSetup.Rules"/>) and carries them to its end, so a
/// round cannot be started under one version and go on under another. The versions are in their folders
/// (CappedFourStreets/CappedFourStreetsRules.cs); this level names none, and only this assembly makes one.
/// </summary>
public abstract class XiToRuleSet
{
    private protected XiToRuleSet()
    {
    }

    /// <summary>
    /// The street the betting opens in, by the cards each seat has face up: 1, right after the cards chosen are turned; or 2,
    /// the cards chosen turned and the third card dealt face up in the same step, nobody betting in between — the ante then
    /// goes into the pots as a street's bets do. Every street from it to the last (<see cref="Round.Streets"/>) is bet.
    /// </summary>
    public abstract int FirstBettingStreet { get; }

    /// <summary>
    /// The most a raise puts in above the call, in stakes; null when there is no such cap. Either way a raise of everything
    /// anybody could answer ("Tố tất") is allowed, and nothing above it (<see cref="RaiseRange"/>).
    /// </summary>
    public abstract int? MostRaiseStakes { get; }
}
