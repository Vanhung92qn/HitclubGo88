using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;
using Games.Lieng.ThreeBettingRounds;

namespace Games.Lieng;

/// <summary>
/// A version of Liêng under its canonical game id (docs/cong/README.md §5): the rules its rounds are played and played again
/// under, and its rake.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record LiengVariant(int GameId, LiengRuleSet Rules, int RakeBasisPoints);

/// <summary>
/// The versions of Liêng by canonical game id — the ONE place a game id picks the rules. A round's transcript does not name
/// its version (<see cref="LiengRoundTranscript.Format"/>): the round's game id does, asked here.
/// </summary>
public static class LiengVariants
{
    /// <summary>Sunwin's Liêng: one betting round (<see cref="OneBettingRoundRules"/>).</summary>
    public const int OneBettingRoundGameId = 5;

    /// <summary>The Hitclub and Go88 Liêng: three full betting rounds (<see cref="ThreeBettingRoundsRules"/>). 2000 + 5.</summary>
    public const int ThreeBettingRoundsGameId = 2005;

    /// <summary>
    /// M3: 2 % of what the winner of each pot takes from the others — Sunwin's (docs/THIET-KE-LIENG.md §3), and the portal
    /// lead's choice for Hitclub's and Go88's, whose help image says nothing of it (docs/cong/SO-LUAT-NHOM-A.md §14.4).
    /// </summary>
    public const int RakeBasisPoints = 200;

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<LiengVariant> All { get; } =
    [
        new(OneBettingRoundGameId, OneBettingRoundRules.Rules, RakeBasisPoints),
        new(ThreeBettingRoundsGameId, ThreeBettingRoundsRules.Rules, RakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Liêng has.</summary>
    public static LiengVariant? Find(int gameId)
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
    public static LiengVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Liêng has this game id.");
}
