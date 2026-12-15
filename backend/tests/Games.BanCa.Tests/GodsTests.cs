using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// The gods of Hải Thần's room 4 (Gods.cs; docs/THIET-KE-BAN-CA.md §2.9; the portal lead's approval of 2026-12-15): the golden god's
/// seven items and its pop, the silver god's pop, a full jackpot's ceiling on what it takes, the visits' lengths. Every hit on a god
/// returns the room's return: exactly by construction — checked in whole numbers at every return — and measured over ten million hits.
/// </summary>
public sealed class GodsTests
{
    private const int Rtp = 9_600;

    /// <summary>The approved table, by hand: ItemID, multiplier, part of the items' budget (the lead's Q2).</summary>
    [Fact]
    public void The_golden_gods_items_are_the_approved_table()
    {
        Assert.Equal(
            [(1, 2, 25), (2, 4, 20), (3, 10, 15), (4, 20, 12), (5, 40, 10), (6, 60, 10), (7, 100, 8)],
            GoldenGod.Items);
        Assert.Equal(100, GoldenGod.Items.Sum(item => item.BudgetPercent));
        Assert.Equal(600_000_000, GoldenGod.ItemDraw);
        Assert.Equal(1_000, GoldenGod.PopBasisPoints);
        Assert.Equal([2, 4, 10, 20, 40, 60, 100], Enumerable.Range(1, 7).Select(GoldenGod.MultiplierOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.MultiplierOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.MultiplierOf(8));

        // At 96%: the pop 10%, the items 86% (the lead's Q3), each item's line as the plan's table (p4_math.out).
        Assert.Equal((1_000, 8_600), (GoldenGod.PopShare(Rtp), GoldenGod.ItemShare(Rtp)));
        Assert.Equal(
            [64_500_000, 25_800_000, 7_740_000, 3_096_000, 1_290_000, 860_000, 412_800],
            Enumerable.Range(1, 7).Select(itemId => GoldenGod.LineOf(itemId, Rtp)));
        Assert.Equal(496_301_200, GoldenGod.NoItemLine(Rtp));
    }

    /// <summary>
    /// At every return 0 to 100%: the items return exactly the return less the pop's share (Σ line × multiplier × 10 000 = share × draw,
    /// in whole numbers), the pop's share is the return up to 10%, and some draws always drop nothing.
    /// </summary>
    [Fact]
    public void At_every_return_the_items_return_exactly_their_share()
    {
        for (var rtp = 0; rtp <= CatchOdds.RtpScale; rtp++)
        {
            Assert.Equal(Math.Min(1_000, rtp), GoldenGod.PopShare(rtp));
            Assert.Equal(rtp - GoldenGod.PopShare(rtp), GoldenGod.ItemShare(rtp));
            var paid = GoldenGod.Items.Sum(item => (long)GoldenGod.LineOf(item.ItemId, rtp) * item.Multiplier);
            Assert.Equal((long)GoldenGod.ItemShare(rtp) * GoldenGod.ItemDraw, paid * CatchOdds.RtpScale);
            Assert.True(GoldenGod.NoItemLine(rtp) > 0, $"rtp {rtp}");
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.PopShare(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.PopShare(CatchOdds.RtpScale + 1));
    }

    /// <summary>
    /// The pop's chance on a hit that dropped nothing is its share over the hits that drop nothing: over every hit it returns its share
    /// of the bullet, at every return and size — until it is certain.
    /// </summary>
    [Theory]
    [InlineData(1_000L, 10_000_000L)]
    [InlineData(100_000L, 10_000_000L)]
    [InlineData(10_000L, 80_000_000L)]
    [InlineData(1_000_000L, 12_345_678L)]
    public void The_golden_pop_returns_its_share_over_every_hit(long bet, long jackpot)
    {
        foreach (var rtp in new[] { 1, 500, 1_000, 8_000, 9_600, 10_000 })
        {
            var chance = GoldenGod.PopChance(bet, jackpot, rtp);
            Assert.InRange(chance, 0, 1);
            var returned = (double)GoldenGod.NoItemLine(rtp) / GoldenGod.ItemDraw * chance * jackpot / bet;
            Assert.Equal(GoldenGod.PopShare(rtp) / (double)CatchOdds.RtpScale, returned, 1e-12);
        }

        Assert.Equal(0.0, GoldenGod.PopChance(1_000, 10_000_000, 0));
        Assert.Equal(1.0, GoldenGod.PopChance(10_000_000, 1_000, Rtp));
    }

    /// <summary>Draws given in order: the item's draw over 6·10^8 by the lines' order, then — for no item — the pop's over 2^30.</summary>
    [Fact]
    public void A_golden_hit_drops_by_the_lines_then_pops()
    {
        Assert.Equal(new GodHit(GodHitKind.Item, 1, 2), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(0)));
        Assert.Equal(new GodHit(GodHitKind.Item, 1, 2), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(64_499_999)));
        Assert.Equal(new GodHit(GodHitKind.Item, 2, 4), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(64_500_000)));
        Assert.Equal(new GodHit(GodHitKind.Item, 3, 10), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(90_300_000)));
        Assert.Equal(new GodHit(GodHitKind.Item, 6, 60), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(103_285_999)));
        Assert.Equal(new GodHit(GodHitKind.Item, 7, 100), GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(103_698_799)));

        // No item: the pop at 1 000 against 10M is 1.2089e-5 of 2^30 — 12 980 draws pop.
        Assert.Equal(GodHit.Jackpot, GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(103_698_800, 0)));
        Assert.Equal(GodHit.Jackpot, GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(599_999_999, 12_979)));
        Assert.Equal(GodHit.Nothing, GoldenGod.Hit(1_000, 10_000_000, Rtp, new Scripted(103_698_800, 12_980)));

        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.Hit(0, 10_000_000, Rtp, new Scripted()));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldenGod.Hit(1_000, 0, Rtp, new Scripted()));
    }

    /// <summary>The silver god pops by the pop's draw at the room's return, as the frog's last stage does.</summary>
    [Fact]
    public void A_silver_hit_pops_at_the_rooms_return()
    {
        // 9 600 × 10 000 / (10 000 × 2M) = 0.0048 of 2^30: 5 153 960 draws pop.
        Assert.Equal(GodHit.Jackpot, SilverGod.Hit(10_000, 2_000_000, Rtp, new Scripted(0)));
        Assert.Equal(GodHit.Jackpot, SilverGod.Hit(10_000, 2_000_000, Rtp, new Scripted(5_153_959)));
        Assert.Equal(GodHit.Nothing, SilverGod.Hit(10_000, 2_000_000, Rtp, new Scripted(5_153_960)));
    }

    /// <summary>
    /// Ten million hits on the golden god at 100 000 against a 10M jackpot: each item drops as often as its line says and the pop as its
    /// chance, within 4σ; the return is 96% within 4σ.
    /// </summary>
    [Fact]
    public void Ten_million_hits_on_the_golden_god_return_the_rooms_return()
    {
        const int hits = 10_000_000;
        const long bet = 100_000;
        const long jackpot = 10_000_000;
        var random = new Seeded(0x79);
        var drops = new long[8];
        long pops = 0;
        double returned = 0;
        double squares = 0;
        for (var i = 0; i < hits; i++)
        {
            var hit = GoldenGod.Hit(bet, jackpot, Rtp, random);
            double pay = hit.Kind switch
            {
                GodHitKind.Item => (double)hit.Multiplier * bet,
                GodHitKind.Jackpot => jackpot,
                _ => 0,
            };
            if (hit.Kind == GodHitKind.Item)
            {
                drops[hit.ItemId]++;
            }
            else if (hit.Kind == GodHitKind.Jackpot)
            {
                pops++;
            }

            returned += pay / bet;
            squares += (pay / bet) * (pay / bet);
        }

        foreach (var (itemId, _, _) in GoldenGod.Items)
        {
            var chance = (double)GoldenGod.LineOf(itemId, Rtp) / GoldenGod.ItemDraw;
            var sigma = Math.Sqrt(hits * chance * (1 - chance));
            Assert.True(Math.Abs(drops[itemId] - (hits * chance)) <= 4 * sigma, $"item {itemId}: {drops[itemId]} drops, {hits * chance:F0} expected ± {4 * sigma:F0}");
        }

        var popChance = (double)GoldenGod.NoItemLine(Rtp) / GoldenGod.ItemDraw * GoldenGod.PopChance(bet, jackpot, Rtp);
        var popSigma = Math.Sqrt(hits * popChance * (1 - popChance));
        Assert.True(Math.Abs(pops - (hits * popChance)) <= 4 * popSigma, $"{pops} pops, {hits * popChance:F0} expected ± {4 * popSigma:F0}");

        var mean = returned / hits;
        var error = Math.Sqrt(((squares / hits) - (mean * mean)) / hits);
        TestContext.Current.TestOutputHelper?.WriteLine($"{hits} hits on the golden god: return {mean:P4} ± {error:P4} (1σ); {pops} pops");
        Assert.InRange(mean, 0.96 - (4 * error), 0.96 + (4 * error));
    }

    /// <summary>Ten million hits on the silver god at 10 000 against a 2M jackpot: it pops as its chance says, the return is 96%, within 4σ.</summary>
    [Fact]
    public void Ten_million_hits_on_the_silver_god_return_the_rooms_return()
    {
        const int hits = 10_000_000;
        const long bet = 10_000;
        const long jackpot = 2_000_000;
        var random = new Seeded(0x39);
        long pops = 0;
        for (var i = 0; i < hits; i++)
        {
            if (SilverGod.Hit(bet, jackpot, Rtp, random).Kind == GodHitKind.Jackpot)
            {
                pops++;
            }
        }

        const double chance = 0.0048;
        var sigma = Math.Sqrt(hits * chance * (1 - chance));
        var mean = (double)pops * jackpot / bet / hits;
        TestContext.Current.TestOutputHelper?.WriteLine($"{hits} hits on the silver god: {pops} pops, return {mean:P4}");
        Assert.True(Math.Abs(pops - (hits * chance)) <= 4 * sigma, $"{pops} pops, {hits * chance:F0} expected ± {4 * sigma:F0}");
    }

    /// <summary>
    /// "Đầy ở X" is a ceiling (the lead's Q5 = B): a batch puts its bullets' share in as far as the jackpot has room under its lock, the
    /// rest stays the house's; a full jackpot — or one above its ceiling — takes nothing.
    /// </summary>
    [Fact]
    public void A_full_jackpot_takes_nothing_and_one_near_full_takes_its_room()
    {
        Assert.Equal(100, BossJackpots.CappedContribution(100, 0, 80_000_000));
        Assert.Equal(100, BossJackpots.CappedContribution(100, 79_999_900, 80_000_000));
        Assert.Equal(50, BossJackpots.CappedContribution(100, 79_999_950, 80_000_000));
        Assert.Equal(1, BossJackpots.CappedContribution(100, 79_999_999, 80_000_000));
        Assert.Equal(0, BossJackpots.CappedContribution(100, 80_000_000, 80_000_000));
        Assert.Equal(0, BossJackpots.CappedContribution(100, 90_000_000, 80_000_000));
        Assert.Equal(0, BossJackpots.CappedContribution(0, 0, 10_000_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BossJackpots.CappedContribution(-1, 0, 10_000_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BossJackpots.CappedContribution(1, -1, 10_000_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BossJackpots.CappedContribution(1, 0, 0));
    }

    /// <summary>
    /// A visit's length: the golden god's path frames at 30 a second, paths 7 to 12 the client's 1 to 6 mirrored, rounded down; the
    /// silver god's 45 s. The longest ends, with its margin, inside a normal phase of three minutes.
    /// </summary>
    [Fact]
    public void A_visit_lasts_its_paths_frames_or_the_silver_gods_45_seconds()
    {
        Assert.Equal((79, 39), (FishKinds.GoldenGod, FishKinds.SilverGod));
        Assert.Equal((60_000, 4_000, 50, 12, 30, 45_000), (Gods.ArrivesAtMs, Gods.WarningMs, Gods.GoldenPercent, Gods.GoldenPaths, Gods.GoldenFramesPerSecond, Gods.SilverStaysMs));
        Assert.Equal([1_904, 1_869, 1_614, 1_602, 1_618, 1_990], Gods.GoldenPathFrames);
        Assert.Equal(
            [63_466, 62_300, 53_800, 53_400, 53_933, 66_333, 63_466, 62_300, 53_800, 53_400, 53_933, 66_333],
            Enumerable.Range(1, 12).Select(Gods.GoldenDurationMs));
        Assert.Equal(66_333, Gods.LongestMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => Gods.GoldenDurationMs(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gods.GoldenDurationMs(13));
        Assert.True(Gods.ArrivesAtMs + Gods.LongestMs + FishSchedule.HitMarginMs <= HaiThan.PlanOf(RoomKind.Normal).NormalMs);
    }

    /// <summary>
    /// A world with the gods (Hải Thần's room 4, its world as step P4c will register it): every normal phase one god 60 s in, on the
    /// phase's last id, golden or silver about half each; the golden god on a path 1 to 12 for that path's length, the silver god at one
    /// height from beyond one side to beyond the other for 45 s; the god found by its id, gone with its margin before the phase ends;
    /// the arrivals and their luck as room 1's; no parade has one.
    /// </summary>
    [Fact]
    public void Every_normal_phase_of_a_world_with_the_gods_has_one_and_the_rest_is_room_1s()
    {
        var plan = HaiThan.PlanOf(RoomKind.Normal) with { Boss = RoomBoss.Gods };
        int golden = 0, silver = 0, fromLeft = 0;
        var paths = new HashSet<int>();
        foreach (var seed in new long[] { 1, 0x1999_0004, 77_777 })
        {
            var gods = new FishSchedule(seed, HaiThan, plan);
            var core = HaiThan.WorldOf(seed, RoomKind.Normal);
            for (var index = 0; index < 400; index++)
            {
                var phase = gods.Phase(index);
                var room1 = core.Phase(index);
                Assert.Equal(
                    room1.Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.AtMs, spawn.EndMs, spawn.UntilMs, spawn.Lucky)),
                    phase.Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.AtMs, spawn.EndMs, spawn.UntilMs, spawn.Lucky)));
                Assert.Equal(room1.Parade?.Slots, phase.Parade?.Slots);
                Assert.Null(phase.Dragon);
                Assert.Null(room1.God);
                if (phase.Kind == PhaseKind.Parade)
                {
                    Assert.Null(phase.God);
                    continue;
                }

                var god = phase.God!;
                Assert.Equal(((long)index * FishSchedule.FishIdsPerPhase) + FishSchedule.FishIdsPerPhase, god.FishId);
                Assert.Equal(phase.StartMs + Gods.ArrivesAtMs, god.AtMs);
                Assert.Equal(god.AtMs - Gods.WarningMs, god.WarnAtMs);
                Assert.True(god.UntilMs <= phase.EndMs, $"phase {index}: the god until {god.UntilMs}, the phase ends at {phase.EndMs}");
                Assert.Equal(new FishSighting(god.FishId, god.Kind, god.AtMs, god.UntilMs, InParade: false), gods.Find(god.FishId));
                Assert.Null(core.Find(god.FishId));
                if (god.Golden)
                {
                    golden++;
                    Assert.Equal(FishKinds.GoldenGod, god.Kind);
                    Assert.InRange(god.Path, 1, Gods.GoldenPaths);
                    Assert.Equal(Gods.GoldenDurationMs(god.Path), god.DurationMs);
                    Assert.Empty(god.Points);
                    paths.Add(god.Path);
                }
                else
                {
                    silver++;
                    Assert.Equal((FishKinds.SilverGod, 0, Gods.SilverStaysMs), (god.Kind, god.Path, god.DurationMs));
                    Assert.Equal(2, god.Points.Count);
                    Assert.Equal(god.Points[0].Y, god.Points[1].Y);
                    Assert.InRange(god.Points[0].Y, 200, 520);
                    Assert.Equal(
                        [Screen.WidestLeft - 220, Screen.WidestRight + 220],
                        god.Points.Select(point => point.X).Order());
                    fromLeft += god.Points[0].X < god.Points[1].X ? 1 : 0;
                }
            }
        }

        // 600 visits, half each within 4σ (±49); every path; both sides.
        TestContext.Current.TestOutputHelper?.WriteLine($"{golden} golden, {silver} silver ({fromLeft} from the left), paths {string.Join(",", paths.Order())}");
        Assert.Equal(600, golden + silver);
        Assert.InRange(golden, 300 - 49, 300 + 49);
        Assert.Equal(Enumerable.Range(1, 12), paths.Order());
        Assert.InRange(fromLeft, 1, silver - 1);
    }

    /// <summary>
    /// The gods need a version whose client draws them and a phase that outlasts the longest visit: Thiềm Thừ has neither god, and a
    /// room other than 4 has none (the frog or the gods in room 4 only, the dragon in room 3 only).
    /// </summary>
    [Fact]
    public void Only_hai_thans_room_4_may_have_the_gods()
    {
        var plan = HaiThan.PlanOf(RoomKind.Normal);
        Assert.Throws<ArgumentException>(() => new FishSchedule(1, BanCaThiemThuRules.Rules, BanCaThiemThuRules.Rules.PlanOf(RoomKind.Normal) with { Boss = RoomBoss.Gods }));
        Assert.Throws<ArgumentException>(() => new FishSchedule(1, HaiThan, plan with { Boss = RoomBoss.Gods, NormalMs = Gods.ArrivesAtMs + Gods.LongestMs + FishSchedule.HitMarginMs - 1 }));
        _ = new FishSchedule(1, HaiThan, plan with { Boss = RoomBoss.Gods, NormalMs = Gods.ArrivesAtMs + Gods.LongestMs + FishSchedule.HitMarginMs });

        foreach (var (room, boss) in new[] { (RoomKind.Normal, RoomBoss.Gods), (RoomKind.Dragon, RoomBoss.Gods), (RoomKind.Frog, RoomBoss.Dragon), (RoomKind.Frog, RoomBoss.None), (RoomKind.Normal, RoomBoss.Frog) })
        {
            Assert.Throws<ArgumentException>(() => new BanCaRules(
                HaiThan.GameId, HaiThan.Kinds, HaiThan.Parades,
                new Dictionary<RoomKind, WorldPlan> { [RoomKind.Normal] = plan, [RoomKind.Dragon] = plan with { Boss = RoomBoss.Dragon }, [room] = plan with { Boss = boss } },
                HaiThan.MostBetLevels));
        }

        var rules = new BanCaRules(
            HaiThan.GameId, HaiThan.Kinds, HaiThan.Parades,
            new Dictionary<RoomKind, WorldPlan> { [RoomKind.Normal] = plan, [RoomKind.Dragon] = plan with { Boss = RoomBoss.Dragon }, [RoomKind.Frog] = plan with { Boss = RoomBoss.Gods } },
            HaiThan.MostBetLevels);
        Assert.Equal([RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog], rules.Rooms);

        // Not yet Hải Thần's own: room 4 comes with its desk (step P4c).
        Assert.Throws<ArgumentOutOfRangeException>(() => HaiThan.PlanOf(RoomKind.Frog));
    }

    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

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

    /// <summary>A reproducible source for simulations.</summary>
    private sealed class Seeded(ulong seed) : IRandomSource
    {
        private ulong _state = seed;

        public int NextBelow(int exclusiveMax)
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return (int)(_state % (ulong)exclusiveMax);
        }
    }
}
