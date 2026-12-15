using System.Numerics;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// Hải Thần's lucky fish (docs/THIET-KE-BAN-CA.md §2.8): a hit on one is worth exactly the room's return with any times — checked in
/// integers for every plain kind and simulated —, a laser's beam pays a lucky fish all of its pay or passes it over, and the world
/// makes three plain fish of a normal phase in a hundred lucky, from a stream of its own, and none in Thiềm Thừ's.
/// </summary>
public sealed class LuckyFishTests
{
    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private static readonly long[] Seeds = [1, 7, 20_261_215, -5, 9_007_199_254_740_991];

    /// <summary>The smallest fish, a ranged one and the largest.</summary>
    private static readonly int[] SimulatedKinds = [0, 15, 24];

    [Fact]
    public void Every_plain_kind_with_any_times_returns_exactly_the_rtp_per_hit()
    {
        var checkedOdds = 0;
        foreach (var kind in HaiThan.Kinds.Where(kind => kind.Role is FishRole.Fixed or FishRole.Ranged))
        {
            var values = kind.MultiplierValues;
            for (var lucky = LuckyFish.None; lucky <= LuckyFish.Most; lucky++)
            {
                foreach (var rtp in new[] { 0, 1, 9_600, 10_000 })
                {
                    var (wins, draws) = CatchOdds.Odds(kind, lucky, rtp);

                    // Return per hit = (wins / draws) × lucky × (Σ values / count), against rtp / 10000.
                    Assert.Equal(new BigInteger(rtp) * draws * values.Count, new BigInteger(wins) * lucky * kind.MultiplierSum * CatchOdds.RtpScale);
                    Assert.InRange(wins, 0, draws);
                    checkedOdds++;
                }
            }
        }

        Assert.Equal(31 * 5 * 4, checkedOdds);
    }

    [Fact]
    public void A_lucky_fish_is_caught_as_one_worth_its_times_and_pays_its_multiplier_times_them()
    {
        var fixedFish = HaiThan.KindOf(12); // ×20, three times: worth 60 — draws in [0, 600000)
        Assert.Equal((9_600, 600_000), CatchOdds.Odds(fixedFish, 3, 9_600));
        Assert.Equal(new CatchOutcome(true, 60), CatchOdds.Decide(fixedFish, 3, 9_600, new Scripted(9_599)));
        Assert.Equal(CatchOutcome.Missed, CatchOdds.Decide(fixedFish, 3, 9_600, new Scripted(9_600)));

        var ranged = HaiThan.KindOf(15); // ×20–×60, five times
        var (wins, draws) = CatchOdds.Odds(ranged, 5, 9_600);
        Assert.Equal((9_600 * 5, 10_000 * 200 * 5), (wins, draws));
        Assert.Equal(new CatchOutcome(true, 250), CatchOdds.Decide(ranged, 5, 9_600, new Scripted(wins - 1, 3)));

        // Not lucky: the very draws of a plain fish (Thiềm Thừ's worlds and hits stay as they were).
        Assert.Equal(CatchOdds.Odds(ranged, 9_600), CatchOdds.Odds(ranged, LuckyFish.None, 9_600));
        Assert.Equal(new CatchOutcome(true, 50), CatchOdds.Decide(ranged, 9_600, new Scripted(9_600 * 5 - 1, 3)));
    }

    [Fact]
    public void The_largest_lucky_fish_fits_one_draw_and_a_catch()
    {
        var largest = HaiThan.KindOf(24); // ×100–×500 by tens: 41 values, Σ 12 300
        Assert.Equal((9_600 * 41, 615_000_000), CatchOdds.Odds(largest, LuckyFish.Most, 9_600));
        Assert.True(largest.MaxMultiplier * LuckyFish.Most <= CatchOdds.MostMultiplier);
        Assert.Throws<ArgumentOutOfRangeException>(() => CatchOdds.Odds(largest, 0, 9_600));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatchOdds.Odds(largest, LuckyFish.Most + 1, 9_600));
    }

    /// <summary>A million hits on kinds 0, 15 and 24 at each of the times: the return within 4 standard errors of 96%.</summary>
    [Fact]
    public void A_million_hits_on_lucky_fish_return_the_rtp()
    {
        const int hits = 1_000_000;
        const int rtp = Rooms.DefaultRtpBasisPoints;
        var random = new Seeded(0x1999_0007);
        foreach (var kind in SimulatedKinds.Select(HaiThan.KindOf))
        {
            for (var lucky = LuckyFish.Least; lucky <= LuckyFish.Most; lucky++)
            {
                long paid = 0;
                double squares = 0;
                for (var i = 0; i < hits; i++)
                {
                    var pay = CatchOdds.Decide(kind, lucky, rtp, random).PayFor(1);
                    paid += pay;
                    squares += (double)pay * pay;
                }

                var mean = (double)paid / hits;
                var error = Math.Sqrt(((squares / hits) - (mean * mean)) / hits);
                TestContext.Current.TestOutputHelper?.WriteLine($"kind {kind.Kind} ×{lucky}: return {mean:P4} ± {error:P4}");
                Assert.True(Math.Abs(mean - (rtp / 10_000.0)) <= 4 * error, $"kind {kind.Kind} ×{lucky}: return {mean:P4} ± {error:P4}");
            }
        }
    }

    /// <summary>
    /// A laser's beam (the portal lead's Q3, 15/12): a lucky fish whose whole pay fits dies and pays all of it; one that does not fit
    /// is passed over — never paid its multiplier without its times — and the next fish is tried.
    /// </summary>
    [Fact]
    public void A_beam_kills_a_lucky_fish_for_its_whole_pay_or_passes_it_over()
    {
        var fits = SpecialFish.Spend(HaiThan, 100, [(1L, 12, 5), (2L, 0, 1)], new Scripted());
        Assert.Equal([new Victim(1, 12, 100) { Lucky = 5 }], fits);

        // Fish 1 pays 100 > 99: passed over. Fish 3 (×20–×60) draws ×20 then ×60: 40 of the 97 left fits, 120 of the 57 left does not.
        var passed = SpecialFish.Spend(HaiThan, 99, [(1L, 12, 5), (2L, 0, 1), (3L, 15, 2), (4L, 15, 2)], new Scripted(0, 4));
        Assert.Equal([new Victim(2, 0, 2), new Victim(3, 15, 40) { Lucky = 2 }], passed);
        Assert.DoesNotContain(passed, victim => victim.FishId == 1);

        Assert.Throws<ArgumentException>(() => SpecialFish.Spend(HaiThan, 100, [(1L, 12, 6)], new Scripted()));
        Assert.Throws<ArgumentException>(() => SpecialFish.Spend(HaiThan, 100, [(1L, 12, 0)], new Scripted()));
    }

    /// <summary>
    /// Three plain fish of a normal phase in a hundred are lucky in Hải Thần's rooms, their times every one of ×2 to ×5, a hit's
    /// sighting carrying them; never a squid, a bomb, a parade's fish, the dragon or a god; none at all in Thiềm Thừ's worlds. A seed's
    /// rooms share their normal phases' fish, so the rate is counted once a seed — three rooms counted as three samples narrowed the
    /// bound with fish counted thrice.
    /// </summary>
    [Fact]
    public void Three_plain_fish_in_a_hundred_are_lucky_in_hai_than_and_none_in_thiem_thu()
    {
        var plain = 0;
        var lucky = 0;
        var gods = 0;
        var times = new HashSet<int>();
        var counted = HaiThan.Rooms[0];
        foreach (var room in HaiThan.Rooms)
        {
            foreach (var seed in Seeds)
            {
                var world = HaiThan.WorldOf(seed, room);
                for (var index = 0; index < 40; index++)
                {
                    var phase = world.Phase(index);
                    Assert.Equal(
                        HaiThan.WorldOf(seed, counted).Phase(index).Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.Lucky)),
                        phase.Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.Lucky)));
                    foreach (var spawn in phase.Spawns)
                    {
                        Assert.Equal(spawn.Lucky, world.Find(spawn.FishId)!.Lucky);
                        if (HaiThan.KindOf(spawn.Kind).Role is not (FishRole.Fixed or FishRole.Ranged))
                        {
                            Assert.Equal(LuckyFish.None, spawn.Lucky);
                            continue;
                        }

                        if (spawn.Lucky != LuckyFish.None)
                        {
                            Assert.InRange(spawn.Lucky, LuckyFish.Least, LuckyFish.Most);
                            times.Add(spawn.Lucky);
                        }

                        if (room == counted)
                        {
                            plain++;
                            lucky += spawn.Lucky != LuckyFish.None ? 1 : 0;
                        }
                    }

                    foreach (var slot in phase.Parade?.Slots ?? [])
                    {
                        Assert.Equal(LuckyFish.None, world.Find(slot.FishId)!.Lucky);
                    }

                    if (phase.Dragon is { } dragon)
                    {
                        Assert.Equal(LuckyFish.None, world.Find(dragon.FishId)!.Lucky);
                    }

                    if (phase.God is { } god)
                    {
                        Assert.Equal(LuckyFish.None, world.Find(god.FishId)!.Lucky);
                        gods++;
                    }
                }
            }
        }

        var sigma = Math.Sqrt(plain * 0.03 * 0.97);
        TestContext.Current.TestOutputHelper?.WriteLine($"{lucky} lucky of {plain} plain fish ({(double)lucky / plain:P2}; 3% ± {4 * sigma / plain:P2})");
        Assert.True(plain > 20_000, $"{plain} plain fish");
        Assert.True(gods > 0, "no god seen");
        Assert.True(Math.Abs(lucky - (0.03 * plain)) <= 4 * sigma, $"{lucky} lucky of {plain}");
        Assert.Equal([2, 3, 4, 5], times.Order());

        foreach (var room in ThiemThu.Rooms)
        {
            var world = ThiemThu.WorldOf(Seeds[0], room);
            Assert.All(Enumerable.Range(0, 40).SelectMany(index => world.Phase(index).Spawns), spawn => Assert.Equal(LuckyFish.None, spawn.Lucky));
        }
    }

    /// <summary>The luck has a stream of its own: the same plan without it draws every arrival the same, to the last bit.</summary>
    [Fact]
    public void The_luck_is_drawn_apart_from_the_arrivals()
    {
        var lucky = 0;
        foreach (var seed in Seeds)
        {
            var plan = HaiThan.PlanOf(RoomKind.Dragon);
            var withLuck = new FishSchedule(seed, HaiThan, plan);
            var without = new FishSchedule(seed, HaiThan, plan with { LuckyPercent = 0 });
            for (var index = 0; index < 20; index++)
            {
                var ours = withLuck.Phase(index);
                var theirs = without.Phase(index);
                Assert.Equal(theirs.Spawns.Count, ours.Spawns.Count);
                for (var rank = 0; rank < ours.Spawns.Count; rank++)
                {
                    Assert.Equal(Described(theirs.Spawns[rank]), Described(ours.Spawns[rank]));
                    Assert.Equal(LuckyFish.None, theirs.Spawns[rank].Lucky);
                    lucky += ours.Spawns[rank].Lucky == LuckyFish.None ? 0 : 1;
                }

                Assert.Equal(theirs.Parade?.Slots, ours.Parade?.Slots);
                Assert.Equal(theirs.Dragon, ours.Dragon);
            }
        }

        Assert.True(lucky > 0, "the worlds compared had lucky fish");
    }

    /// <summary>An arrival but for its times: its id, kind, start, end, last hittable moment and path, to the bit.</summary>
    private static string Described(Spawn spawn) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{spawn.FishId}:{spawn.Kind}@{spawn.AtMs} {spawn.EndMs} {spawn.UntilMs} d{spawn.Path.Duration:R} ")
        + string.Join(' ', spawn.Path.Points.Select(point => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({point.X:R},{point.Y:R})")));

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

    /// <summary>A reproducible source for simulations (xorshift; its modulo bias is harmless to a test of means).</summary>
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
