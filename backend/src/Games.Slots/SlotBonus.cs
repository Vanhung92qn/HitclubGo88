namespace Games.Slots;

/// <summary>
/// A version's bonus round (docs/THIET-KE-SLOT-LON.md Q9, TC5): the client sends nothing while the player opens it, so the server
/// draws it whole with its spin and pays it in the spin's transaction. A round is told as <c>MG</c>: its multiplier, its items in
/// the order they open, and what each item holds (<see cref="TableOf"/>), all of it told again from the round alone.
/// </summary>
public interface ISlotBonus
{
    /// <summary>A round for the spin's bonus symbols: their count anywhere, or their run on a line, as the version reads them.</summary>
    PickBonusRound Draw(IRandomSource random, int bonusSymbols);

    /// <summary>What the round pays at this line stake on this many lines: the client's own sum.</summary>
    long Pays(PickBonusRound round, long stake, int lineCount);

    /// <summary>What each item of the round holds, as the client looks them up (<c>MG.stg</c>).</summary>
    IReadOnlyList<(short Item, int Prize)> TableOf(PickBonusRound round);

    /// <summary>Whether this round is one these bonus symbols open: what a stored round must be to be told again.</summary>
    bool Holds(PickBonusRound round, int bonusSymbols);
}
