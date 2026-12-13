using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using Games.SamLoc.PairStraights;

namespace Games.SamLoc;

/// <summary>
/// A version of Sâm Lốc under its canonical game id (docs/cong/README.md §5): the rules its rounds are played, held, settled and
/// played again under, and its rake.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record SamLocVariant(int GameId, SamLocRules Rules, int RakeBasisPoints);

/// <summary>
/// The versions of Sâm Lốc by canonical game id — the ONE place a game id picks the rules. The table (hold, deal, settlement and
/// rake), its bots and the admin's replay of a round all ask here, so that a round is never held under one version and settled or
/// played again under another.
/// </summary>
public static class SamLocVariants
{
    /// <summary>Sunwin's Sâm Lốc: four of a kind the only bomb (<see cref="FoursOnlyRules"/>).</summary>
    public const int FoursOnlyGameId = 2;

    /// <summary>The Hitclub and Go88 Sâm Lốc: pairs in a row as bombs, a chain paid to its last chopper (<see cref="PairStraightsRules"/>). 2000 + 2.</summary>
    public const int PairStraightsGameId = 2002;

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<SamLocVariant> All { get; } =
    [
        new(FoursOnlyGameId, FoursOnlyRules.Rules, FoursOnlyRules.DefaultRakeBasisPoints),
        new(PairStraightsGameId, PairStraightsRules.Rules, PairStraightsRules.DefaultRakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Sâm Lốc has.</summary>
    public static SamLocVariant? Find(int gameId)
    {
        foreach (var variant in All)
        {
            if (variant.GameId == gameId)
            {
                return variant;
            }
        }

        return null;
    }

    /// <summary>The version of a canonical game id. An id no version has THROWS: no version is assumed.</summary>
    public static SamLocVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sâm Lốc has this game id.");
}
