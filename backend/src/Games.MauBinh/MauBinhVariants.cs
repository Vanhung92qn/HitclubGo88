using System.Collections.Immutable;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;

namespace Games.MauBinh;

/// <summary>
/// A version of Mậu Binh under its canonical game id (docs/cong/README.md §5): the rules its rounds are played, held, settled and
/// played again under, and its rake.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record MauBinhVariant(int GameId, IMauBinhRules Rules, int RakeBasisPoints);

/// <summary>
/// The versions of Mậu Binh by canonical game id — the ONE place a game id picks the rules. The table (hold, deal, settlement and
/// rake), its bots and the admin's replay of a round all ask here, so that a round is never held under one version and settled or
/// played again under another.
/// </summary>
public static class MauBinhVariants
{
    /// <summary>Sunwin's Mậu Binh: scoops and fouls at a flat price (<see cref="FlatScoopsRules"/>).</summary>
    public const int FlatScoopsGameId = 4;

    /// <summary>The Hitclub and Go88 Mậu Binh: scoops and fouls priced by the rows (<see cref="ScaledScoopsRules"/>). 2000 + 4.</summary>
    public const int ScaledScoopsGameId = 2004;

    /// <summary>
    /// Every version, each id once. Both take 2% of what a seat wins: Sunwin's L7, and what a capture of Go88's tables measured
    /// (7 of 7 results; docs/cong/SO-LUAT-NHOM-A.md §13.1).
    /// </summary>
    public static ImmutableArray<MauBinhVariant> All { get; } =
    [
        new(FlatScoopsGameId, FlatScoopsRules.Rules, Settlement.DefaultRakeBasisPoints),
        new(ScaledScoopsGameId, ScaledScoopsRules.Rules, Settlement.DefaultRakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Mậu Binh has.</summary>
    public static MauBinhVariant? Find(int gameId)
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
    public static MauBinhVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Mậu Binh has this game id.");
}
