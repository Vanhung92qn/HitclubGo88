using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// The special fish's rules (SpecialFish, docs/THIET-KE-BAN-CA.md §9.1, approved 2026-11-07): what a hit is worth in all and the
/// exact draw that decides it; the bomb's budget; a budget spent in order, a ranged victim's pay drawn as its own catch's would be,
/// the special fish never blasted; the king's payout and level; a leader's school; parade 4 as the client fills it.
/// </summary>
public sealed class SpecialFishTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const int Rtp = 9_600;

    [Theory]
    [InlineData(150)]   // the squid, its laser to come
    [InlineData(50)]    // the squid, a laser held already
    [InlineData(330)]   // the bomb: ×30 and its budget's mean
    [InlineData(194)]   // the king at ×50 with its eight soldiers
    [InlineData(268)]   // the king at its most, its soldiers gone
    [InlineData(44)]    // Kim's leader with its twenty followers
    public void A_hit_worth_m_catches_exactly_below_the_rtp_out_of_ten_thousand_m(int worth)
    {
        Assert.True(CatchOdds.CatchesWorth(worth, Rtp, new Scripted(Rtp - 1)));
        Assert.False(CatchOdds.CatchesWorth(worth, Rtp, new Scripted(Rtp)));
        Assert.False(CatchOdds.CatchesWorth(worth, Rtp, new Scripted((10_000 * worth) - 1)));
    }

    [Fact]
    public void What_a_special_hit_is_worth_is_its_own_and_what_it_brings_along()
    {
        Assert.Equal(150, SpecialFish.SquidWorth(holdsLaser: false));
        Assert.Equal(50, SpecialFish.SquidWorth(holdsLaser: true));
        Assert.Equal(330, SpecialFish.BombWorth);
        Assert.Equal(50 + (8 * 18), SpecialFish.KingWorth(ThiemThu, 50, 8));
        Assert.Equal(268, SpecialFish.KingWorth(ThiemThu, 268, 0));
        Assert.Equal(4 + (20 * 2), SpecialFish.LeaderWorth(ThiemThu, 90, Enumerable.Repeat(0, 20)));
        Assert.Equal(30 + (2 * 15), SpecialFish.LeaderWorth(ThiemThu, 910, [10, 10]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpecialFish.LeaderWorth(ThiemThu, 9, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpecialFish.KingWorth(ThiemThu, 269, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatchOdds.CatchesWorth(0, Rtp, new Scripted(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatchOdds.CatchesWorth(CatchOdds.MostMultiplier + 1, Rtp, new Scripted(0)));
    }

    /// <summary>Uniform in ×100–×500: its 401 values average exactly ×300, the bomb's worth less its own ×30.</summary>
    [Fact]
    public void A_bombs_budget_is_drawn_uniformly_from_100_to_500()
    {
        Assert.Equal(100, SpecialFish.DrawBombBudget(new Scripted(0)));
        Assert.Equal(500, SpecialFish.DrawBombBudget(new Scripted(400)));
        var all = Enumerable.Range(0, 401).Select(draw => SpecialFish.DrawBombBudget(new Scripted(draw))).ToList();
        Assert.Equal(300 * 401, all.Sum());
        Assert.Equal(SpecialFish.BombWorth - SpecialFish.BombMultiplier, all.Sum() / all.Count);
    }

    [Fact]
    public void A_budget_kills_in_order_what_still_fits_and_passes_over_what_does_not()
    {
        // ×5, ×10 (no longer fits), ×3, ×2: 10 spent exactly.
        var victims = SpecialFish.Spend(ThiemThu, 10, [(1, 3), (2, 8), (3, 1), (4, 0)], new Scripted());
        Assert.Equal([new Victim(1, 3, 5), new Victim(3, 1, 3), new Victim(4, 0, 2)], victims);

        // A ranged fish pays what its catch would: drawn by steps of ten in its range (×20–×60: the third step is ×40).
        Assert.Equal([new Victim(7, 15, 40)], SpecialFish.Spend(ThiemThu, 100, [(7, 15)], new Scripted(2)));
        Assert.Empty(SpecialFish.Spend(ThiemThu, 30, [(7, 15)], new Scripted(4)));
        Assert.Empty(SpecialFish.Spend(ThiemThu, 0, [(1, 0)], new Scripted()));
    }

    [Theory]
    [InlineData(FishKinds.LaserSquid)]
    [InlineData(FishKinds.BombFish)]
    [InlineData(FishKinds.KingFish)]
    [InlineData(90)]
    [InlineData(910)]
    [InlineData(FishKinds.Dragon)]
    [InlineData(FishKinds.GoldenFrog)]
    public void No_blast_or_beam_kills_a_special_fish_or_a_boss(int kind)
    {
        Assert.False(SpecialFish.Blastable(ThiemThu, kind));
        Assert.Throws<ArgumentException>(() => SpecialFish.Spend(ThiemThu, 1_000, [(1, kind)], new Scripted(0)));
        Assert.True(SpecialFish.Blastable(ThiemThu, 0) && SpecialFish.Blastable(ThiemThu, SpecialFish.SoldierKind) && SpecialFish.Blastable(ThiemThu, 24));
        Assert.False(SpecialFish.Blastable(ThiemThu, 26));
    }

    [Fact]
    public void A_shuffle_reaches_every_order_once_over_all_draws()
    {
        string[] items = ["a", "b", "c"];
        var orders = new HashSet<string>();
        for (var first = 0; first < 3; first++)
        {
            for (var second = 0; second < 2; second++)
            {
                orders.Add(string.Concat(SpecialFish.Shuffled(items, new Scripted(first, second))));
            }
        }

        Assert.Equal(6, orders.Count);
        Assert.Equal(["a", "b", "c"], items);
    }

    [Fact]
    public void The_kings_payout_grows_by_one_a_hit_to_268_and_its_level_follows()
    {
        Assert.Equal(51, SpecialFish.KingPayoutAfter(50, 1));
        Assert.Equal(268, SpecialFish.KingPayoutAfter(260, 30));
        Assert.Equal(268, SpecialFish.KingPayoutAfter(268, 1));
        int[] payouts = [50, 99, 100, 149, 150, 199, 200, 268];
        Assert.Equal([1, 1, 2, 2, 3, 3, 4, 4], payouts.Select(SpecialFish.KingLevel));
    }

    /// <summary>The client fills the yin-yang in its own order (FishGroupYinYang1993.ts:28; Config1993.ts:105-118).</summary>
    [Fact]
    public void Parade_4_is_the_five_schools_each_after_its_leader_then_the_yin_and_the_yang()
    {
        var shape = ThiemThu.ParadeOf(4);
        Assert.Equal(59, shape.SlotKinds.Count);
        Assert.Equal(
            [new ParadeSchool(0, 1, 20), new ParadeSchool(21, 22, 14), new ParadeSchool(36, 37, 10), new ParadeSchool(47, 48, 5), new ParadeSchool(53, 54, 3)],
            shape.Schools);
        Assert.Equal([90, 91, 92, 96, 910], shape.Schools.Select(school => shape.SlotKinds[school.LeaderSlot]));
        Assert.Equal([0, 1, 2, 6, 10], shape.Schools.Select(school => shape.SlotKinds[school.FirstFollower]));
        Assert.Equal((22, 31), (shape.SlotKinds[57], shape.SlotKinds[58]));
        Assert.Equal(shape.Schools[1], shape.SchoolLedFrom(21));
        Assert.Equal(shape.Schools[0], shape.SchoolFollowedFrom(20));
        Assert.Null(shape.SchoolFollowedFrom(21));
        Assert.Null(shape.SchoolFollowedFrom(57));
        Assert.All(Enumerable.Range(0, 4), kind => Assert.Empty(ThiemThu.ParadeOf(kind).Schools));
    }

    /// <summary>Draws given in order, for scripted outcomes.</summary>
    private sealed class Scripted(params int[] draws) : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveMax)
        {
            var draw = draws[_next++];
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }
}
