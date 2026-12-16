namespace Games.XiDach.Tests;

/// <summary>
/// The family's versions by canonical game id (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3): the one place a game id picks a version's
/// values. Hoàng Gia's values are pinned by the golden files of step X0; this pins the lookup.
/// </summary>
public sealed class XiDachVariantsTests
{
    [Fact]
    public void Hoang_gia_is_422_with_chong_non_up_to_18_and_its_own_timings()
    {
        var hoangGia = XiDachVariants.Of(422);
        Assert.Same(XiDachVariants.HoangGia, hoangGia);
        Assert.Equal((short)422, hoangGia.GameId);
        Assert.Equal(18, hoangGia.AutoDrawMost);
        Assert.Same(XiDachTimings.HoangGia, hoangGia.Timings);
    }

    [Fact]
    public void AutoDrawTo21_is_2422_with_chong_non_up_to_21_its_own_timings_and_no_solo_table()
    {
        // The gen-B client's setting offers 16 to 21 (PopupSetting7994.js:44); it has public tables only (docs/cong/THIET-KE-XI-DACH-DOI-B.md §1).
        var autoDrawTo21 = XiDachVariants.Of(2422);
        Assert.Same(XiDachVariants.AutoDrawTo21, autoDrawTo21);
        Assert.Equal((short)2422, autoDrawTo21.GameId);
        Assert.Equal(21, autoDrawTo21.AutoDrawMost);
        Assert.Same(XiDachTimings.AutoDrawTo21, autoDrawTo21.Timings);
        Assert.False(autoDrawTo21.HasSolo);
        Assert.True(XiDachVariants.HoangGia.HasSolo);
        Assert.Equal([(short)422, (short)2422], XiDachVariants.All.Select(variant => variant.GameId));
    }

    [Fact]
    public void An_id_no_version_has_is_never_taken_for_one()
    {
        // 7994 is the gen-B client's gid, never a canonical id (docs/cong/README.md §5); 3966 is Hoàng Gia's client's.
        foreach (var id in new[] { 0, -422, 7994, 3966, 400, 2423, short.MaxValue })
        {
            Assert.Null(XiDachVariants.Find(id));
            Assert.Throws<ArgumentOutOfRangeException>(() => XiDachVariants.Of(id));
        }
    }

    [Fact]
    public void Every_version_has_its_own_id_and_a_highest_target_the_database_holds()
    {
        Assert.NotEmpty(XiDachVariants.All);
        Assert.Equal(XiDachVariants.All.Length, XiDachVariants.All.Select(variant => variant.GameId).Distinct().Count());
        Assert.All(XiDachVariants.All, variant =>
        {
            Assert.Same(variant, XiDachVariants.Of(variant.GameId));
            Assert.InRange(variant.AutoDrawMost, AutoDraw.LeastTarget, AutoDraw.CeilingTarget);
        });
    }
}
