namespace Games.XocDia.Tests;

/// <summary>
/// The one place a canonical game id picks the gates of the classic tables (docs/cong/go88/HOP-DONG-XOC-DIA.md §18 H1): Sunwin's
/// gid 9 takes six, the Hitclub and Go88 version 2009 seven — Sấp Đôi only there —, and an id no version has picks nothing. The
/// oracle is the clients' own count: Sunwin's <c>my_bet</c> has six gates (XocDiaFullScreenGameView.ts:774), the generation-B
/// table seven (docs/cong/go88/HOP-DONG-XOC-DIA.md §3).
/// </summary>
public sealed class XocDiaVariantsTests
{
    [Fact]
    public void Sunwin_takes_six_gates_and_never_double_pair_the_portals_take_all_seven()
    {
        var classic = XocDiaVariants.Of(9);
        Assert.Equal([0, 1, 2, 3, 4, 5], classic.Layout.Select(gate => (int)gate));
        Assert.False(classic.Takes((int)Gate.DoublePair));

        var sevenGates = XocDiaVariants.Of(2009);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], sevenGates.Layout.Select(gate => (int)gate));
        Assert.True(sevenGates.Takes((int)Gate.DoublePair));

        // Every version, each id once, and no eid past its layout — nor below it — taken.
        Assert.Equal([9, 2009], XocDiaVariants.All.Select(variant => variant.GameId));
        foreach (var variant in XocDiaVariants.All)
        {
            Assert.False(variant.Takes(-1));
            Assert.False(variant.Takes(variant.Layout.Count));
            Assert.All(variant.Layout, gate => Assert.True(variant.Takes((int)gate)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)] // Tứ Linh: its own rooms, not the classic tables.
    [InlineData(306)] // Xóc Đĩa Live: the live money's.
    [InlineData(2306)]
    public void An_id_no_version_of_the_classic_tables_has_picks_nothing(int gameId)
    {
        Assert.Null(XocDiaVariants.Find(gameId));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaVariants.Of(gameId));
    }

    [Fact]
    public void A_layout_is_its_gates_by_ascending_eid_from_zero_none_left_out()
    {
        // The clients index a table's gates by eid, and so do its totals: a gap or a shuffle would put one gate's money on another.
        Assert.Throws<ArgumentException>(() => new XocDiaVariant(1, [Gate.ThreeRed, Gate.FourRed]));
        Assert.Throws<ArgumentException>(() => new XocDiaVariant(1, [Gate.FourRed, Gate.Even]));
        Assert.Throws<ArgumentException>(() => new XocDiaVariant(1, []));
        Assert.Equal(2, new XocDiaVariant(1, [Gate.FourRed, Gate.ThreeRed]).Layout.Count);
    }
}
