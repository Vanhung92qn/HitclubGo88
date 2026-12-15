using System.Collections.Immutable;
using Games.XiTo.CappedFourStreets;
using Games.XiTo.UncappedThreeStreets;

namespace Games.XiTo;

/// <summary>
/// A version of Xì Tố under its canonical game id (docs/cong/README.md §5): the rules its rounds are played and played again
/// under, and its rake.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record XiToVariant(int GameId, XiToRuleSet Rules, int RakeBasisPoints);

/// <summary>
/// The versions of Xì Tố by canonical game id — the ONE place a game id picks the rules. A round's transcript does not name
/// its version (<see cref="XiToRoundTranscript.Format"/>): the round's game id does, asked here.
/// </summary>
public static class XiToVariants
{
    /// <summary>Sunwin's Xì Tố: four streets, a raise capped at twenty stakes (<see cref="CappedFourStreetsRules"/>).</summary>
    public const int CappedFourStreetsGameId = 7;

    /// <summary>The Hitclub and Go88 Xì Tố: three streets from the third card, no cap (<see cref="UncappedThreeStreetsRules"/>). 2000 + 7.</summary>
    public const int UncappedThreeStreetsGameId = 2007;

    /// <summary>
    /// X13: 2 % of what the winner of each pot takes from the others — Sunwin's (docs/THIET-KE-XI-TO.md §3), and the portal
    /// lead's choice for Hitclub's and Go88's, whose help image says nothing of it (docs/cong/SO-LUAT-NHOM-A.md §16).
    /// </summary>
    public const int RakeBasisPoints = 200;

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<XiToVariant> All { get; } =
    [
        new(CappedFourStreetsGameId, CappedFourStreetsRules.Rules, RakeBasisPoints),
        new(UncappedThreeStreetsGameId, UncappedThreeStreetsRules.Rules, RakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Xì Tố has.</summary>
    public static XiToVariant? Find(int gameId)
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
    public static XiToVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Xì Tố has this game id.");
}
