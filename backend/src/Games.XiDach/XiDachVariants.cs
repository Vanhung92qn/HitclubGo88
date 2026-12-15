using System.Collections.Immutable;

namespace Games.XiDach;

/// <summary>
/// A version of Xì Dách under its canonical game id (docs/cong/README.md §5): the rules are the family's, the same for every version;
/// what differs is a value — how high "chống non" may be set, and how long each phase lasts on its client
/// (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3).
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
/// <param name="AutoDrawMost">The highest "chống non" target a player of this version may set (<see cref="AutoDraw"/>).</param>
/// <param name="Timings">Its phases' lengths.</param>
public sealed record XiDachVariant(short GameId, int AutoDrawMost, XiDachTimings Timings);

/// <summary>
/// The versions of Xì Dách by canonical game id — the ONE place a game id picks a version's values. The store, the host and the admin
/// ask here, so that a table is never played under one version's values and told or set under another's.
/// </summary>
public static class XiDachVariants
{
    /// <summary>Sunwin's Xì Hoàng Gia: the client's setting allows up to 18 (Config3966.ts:271-274).</summary>
    public const short HoangGiaGameId = 422;

    /// <summary>Hoàng Gia (gid 422).</summary>
    public static XiDachVariant HoangGia { get; } = new(HoangGiaGameId, AutoDrawMost: 18, XiDachTimings.HoangGia);

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<XiDachVariant> All { get; } = [HoangGia];

    /// <summary>The version of a canonical game id; null for an id no version of Xì Dách has.</summary>
    public static XiDachVariant? Find(int gameId)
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
    public static XiDachVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Xì Dách has this game id.");
}
