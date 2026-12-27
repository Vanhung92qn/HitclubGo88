using Games.RongHo;
using Platform.Core.Ledger;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What one round is dealt at its open, whole: the two cards, and whatever else the version publishes with them. Every part
/// comes from ONE draw off the cryptographic source, so a round is never half of one deal and half of another.
/// </summary>
/// <param name="Coup">The Dragon's card and the Tiger's.</param>
/// <param name="Gems">The Dual bundle's slot gems; none for a version whose client has no slot.</param>
/// <param name="Commitment">The hash the table shows before any bet, and the key that opens it; none for a version with no MD5.</param>
internal readonly record struct RongHoDealt(Coup Coup, SlotGems? Gems, RoundCommitment? Commitment);

/// <summary>
/// How a version deals a round at its open — the ONE place chance touches a Rồng Hổ round (CLAUDE.md rule 15: the source is
/// <see cref="IRandomSource"/>, never <c>Random</c>). The driver is the family's; what a round is made of is the version's.
/// </summary>
internal interface IRongHoDeal
{
    /// <summary>One round's deal. Called again for every attempt at opening: nothing dealt is ever kept or chosen between.</summary>
    RongHoDealt Deal(IRandomSource random);
}
