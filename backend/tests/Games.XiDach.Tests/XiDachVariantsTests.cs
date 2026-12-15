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
    public void An_id_no_version_has_is_never_taken_for_one()
    {
        // 2422 is the gen-B version's id (docs/cong/README.md §5): until its values are added it names no version here.
        foreach (var id in new[] { 0, -422, 2422, 400, short.MaxValue })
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
