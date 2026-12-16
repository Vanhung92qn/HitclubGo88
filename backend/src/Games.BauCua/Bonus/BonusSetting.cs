namespace Games.BauCua.Bonus;

/// <summary>
/// Whether a Bầu Cua version draws bonus cells, and from what (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2, §8): a version that has a
/// setting is a Bonus version — its round is closed by drawing its cells, and a round of it is never paid without them. <see cref="Table"/>
/// is null until the owner approves one (A16): with none, the version opens no round (CLAUDE.md rule 16), however its switch stands.
/// </summary>
public sealed record BonusSetting(BonusTable? Table)
{
    /// <summary>A table is approved: rounds may open.</summary>
    public bool Plays => Table is not null;

    /// <summary>The most a coin staked can get back in this version: the table's, or the classic 4 while it has none.</summary>
    public int HighestReturn => Table?.HighestReturn ?? Paytable.HighestReturn;
}
