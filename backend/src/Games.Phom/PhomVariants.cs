using System.Collections.Immutable;
using Games.Phom.FlatEats;
using Games.Phom.RisingEats;

namespace Games.Phom;

/// <summary>
/// A version of Phỏm under its canonical game id (docs/cong/README.md §5): the rules its rounds are played, held, settled and
/// played again under, and its rake.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record PhomVariant(int GameId, PhomRuleSet Rules, int RakeBasisPoints);

/// <summary>
/// The versions of Phỏm by canonical game id — the ONE place a game id picks the rules. The table (hold, deal, settlement and
/// rake), its bots and the admin's replay of a round all ask here, so that a round is never held under one version and settled or
/// played again under another.
/// </summary>
public static class PhomVariants
{
    /// <summary>Sunwin's Phỏm: an eat costs 1, a final eat 4, every win 5 (<see cref="FlatEatsRules"/>).</summary>
    public const int FlatEatsGameId = 8;

    /// <summary>
    /// The Hitclub and Go88 Phỏm: an eat costs by what its eater ate before it, a lay or a send that leaves one card wins
    /// (<see cref="RisingEatsRules"/>). 2000 + 8.
    /// </summary>
    public const int RisingEatsGameId = 2008;

    /// <summary>
    /// Every version, each id once. Both take 2% of what a seat wins at the end, never of an eat: Sunwin's, and the portal lead's
    /// choice for Hitclub's and Go88's, whose help images say nothing of it (docs/cong/SO-LUAT-NHOM-A.md §17.1).
    /// </summary>
    public static ImmutableArray<PhomVariant> All { get; } =
    [
        new(FlatEatsGameId, FlatEatsRules.Rules, Settlement.DefaultRakeBasisPoints),
        new(RisingEatsGameId, RisingEatsRules.Rules, Settlement.DefaultRakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Phỏm has.</summary>
    public static PhomVariant? Find(int gameId)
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
    public static PhomVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Phỏm has this game id.");
}
