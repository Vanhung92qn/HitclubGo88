using System.Collections.Immutable;

namespace Games.XocDia;

/// <summary>
/// A version of Xóc Đĩa played at the classic tables (fixed tables against the house; docs/THIET-KE-XOC-DIA.md §12) under its
/// canonical game id (docs/cong/README.md §5), and the gates its tables take — its layout, by ascending eid from 0, as the clients
/// number them. The rules, the paytable and the draw are the family's: a version differs only in the gates it takes.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
public sealed record XocDiaVariant(int GameId, IReadOnlyList<Gate> Layout)
{
    /// <summary>The gates by ascending eid from 0, none left out between them: the clients index a table's gates by eid, and so do its totals.</summary>
    public IReadOnlyList<Gate> Layout { get; } = InOrder(Layout);

    /// <summary>Whether the version's tables take a bet on <paramref name="eid"/>: one of its layout's gates.</summary>
    public bool Takes(long eid) => eid >= 0 && eid < Layout.Count;

    private static IReadOnlyList<Gate> InOrder(IReadOnlyList<Gate> layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Count == 0 || layout.Count > Gates.Count)
        {
            throw new ArgumentException($"A layout has 1 to {Gates.Count} gates; got {layout.Count}.", nameof(layout));
        }

        for (var eid = 0; eid < layout.Count; eid++)
        {
            if ((int)layout[eid] != eid)
            {
                throw new ArgumentException($"A layout lists its gates by ascending eid from 0; place {eid} holds {layout[eid]}.", nameof(layout));
            }
        }

        return [.. layout];
    }
}

/// <summary>
/// The versions of Xóc Đĩa at the classic tables by canonical game id — the ONE place a game id picks the gates. The bet command,
/// the narrator, the virtual table and the result's winners all ask here, so that no table of one version takes or tells a gate of
/// another's.
/// </summary>
public static class XocDiaVariants
{
    /// <summary>Sunwin's classic Xóc Đĩa: six gates, no Sấp Đôi (its client's <c>my_bet</c> has six; <see cref="Gates.SixGateLayout"/>).</summary>
    public const int ClassicGameId = 9;

    /// <summary>The Hitclub and Go88 Xóc Đĩa: the classic tables with all seven gates, Sấp Đôi among them (<see cref="Gates.All"/>). 2000 + 9.</summary>
    public const int SevenGatesGameId = 2009;

    /// <summary>Sunwin's classic version, gid 9.</summary>
    public static XocDiaVariant Classic { get; } = new(ClassicGameId, Gates.SixGateLayout);

    /// <summary>The Hitclub and Go88 version, 2009.</summary>
    public static XocDiaVariant SevenGates { get; } = new(SevenGatesGameId, Gates.All);

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<XocDiaVariant> All { get; } = [Classic, SevenGates];

    /// <summary>The version of a canonical game id; null for an id no version at the classic tables has.</summary>
    public static XocDiaVariant? Find(int gameId)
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
    public static XocDiaVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Xóc Đĩa at the classic tables has this game id.");
}
