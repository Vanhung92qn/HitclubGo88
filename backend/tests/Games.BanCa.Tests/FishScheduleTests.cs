using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// The fish world is a pure function of its seed (docs/THIET-KE-BAN-CA.md §2.4): the same seed draws the same fish on every
/// host; normal phases and parades alternate; every path enters and leaves beyond the widest screen and crosses it; every
/// fish id is unique and at least 1; the parades have the client's slot counts; the king comes with its soldiers.
/// </summary>
public sealed class FishScheduleTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const long Seed = 0x1993_0400;

    [Fact]
    public void The_same_seed_draws_the_same_world_and_another_seed_another()
    {
        var one = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var again = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var other = ThiemThu.WorldOf(Seed + 1, RoomKind.Normal);

        // Drawn in opposite orders on purpose: a phase never depends on another's draws.
        var backwards = Enumerable.Range(0, 10).Reverse().Select(index => Describe(one.Phase(index))).Reverse().ToList();
        var forwards = Enumerable.Range(0, 10).Select(index => Describe(again.Phase(index))).ToList();
        Assert.Equal(forwards, backwards);

        Assert.Equal(Describe(one.Phase(4)), Describe(ThiemThu.WorldOf(Seed, RoomKind.Normal).Phase(4)));
        Assert.NotEqual(Describe(one.Phase(0)), Describe(other.Phase(0)));
    }

    [Fact]
    public void Normal_phases_and_parades_alternate_and_tile_time()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var paradeKinds = new List<int>();
        long expectedStart = 0;

        for (var index = 0; index < 40; index++)
        {
            var phase = world.Phase(index);
            Assert.Equal(expectedStart, phase.StartMs);
            Assert.Equal(index % 2 == 0 ? PhaseKind.Normal : PhaseKind.Parade, phase.Kind);
            if (phase.Parade is { } parade)
            {
                Assert.Equal(parade.Shape.DurationMs + FishSchedule.ParadeTailMs, phase.EndMs - phase.StartMs);
                Assert.Equal(phase.StartMs, parade.AnchorMs);
                paradeKinds.Add(parade.Shape.ParadeKind);
                Assert.Empty(phase.Spawns);
            }
            else
            {
                Assert.Equal(ThiemThu.PlanOf(RoomKind.Normal).NormalMs, phase.EndMs - phase.StartMs);
            }

            Assert.Equal(phase, world.PhaseAt(phase.StartMs));
            Assert.Equal(phase, world.PhaseAt(phase.EndMs - 1));
            expectedStart = phase.EndMs;
        }

        // The parades rotate through the five kinds, in order.
        for (var i = 5; i < paradeKinds.Count; i++)
        {
            Assert.Equal(paradeKinds[i - 5], paradeKinds[i]);
        }

        Assert.Equal([0, 1, 2, 3, 4], paradeKinds.Take(5).Order());
    }

    [Fact]
    public void A_parade_changes_the_background_and_the_next_normal_phase_keeps_it()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        for (var index = 0; index < 20; index += 2)
        {
            var normal = world.Phase(index);
            var parade = world.Phase(index + 1);
            var next = world.Phase(index + 2);
            Assert.InRange(normal.SceneKind, 0, FishSchedule.SceneKinds - 1);
            Assert.NotEqual(normal.SceneKind, parade.SceneKind);
            Assert.Equal(parade.SceneKind, next.SceneKind);
        }
    }

    [Fact]
    public void Every_fish_swims_in_from_beyond_the_widest_screen_across_it_and_out()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        // The plan's kinds, and the king's soldiers that come with it.
        var kinds = ThiemThu.PlanOf(RoomKind.Normal).Kinds.Select(weight => weight.Kind).Append(SpecialFish.SoldierKind).ToHashSet();
        var seen = new HashSet<long>();
        var counted = 0;

        for (var index = 0; index < 20; index += 2)
        {
            var phase = world.Phase(index);
            Assert.NotEmpty(phase.Spawns);
            foreach (var spawn in phase.Spawns)
            {
                counted++;
                Assert.Contains(spawn.Kind, kinds);
                Assert.True(seen.Add(spawn.FishId), $"fish {spawn.FishId} twice");
                Assert.True(spawn.FishId >= 1);
                Assert.Equal(index, FishSchedule.PhaseOf(spawn.FishId));
                Assert.InRange(spawn.Path.Points.Count, 2, 4);
                Assert.All(spawn.Path.Points, point => Assert.True(point.X == Math.Round(point.X) && point.Y == Math.Round(point.Y), "whole pixels"));
                Assert.True(Beyond(spawn.Path.Points[0]), $"fish {spawn.FishId} starts on screen at {spawn.Path.Points[0]}");
                Assert.True(Beyond(spawn.Path.Points[^1]), $"fish {spawn.FishId} ends on screen at {spawn.Path.Points[^1]}");
                Assert.Contains(
                    Enumerable.Range(0, 51).Select(step => spawn.Path.PositionAt(spawn.Path.Duration * step / 50)),
                    point => point.X is >= 0 and <= Screen.Width && point.Y is >= 0 and <= Screen.Height);
                Assert.Equal(spawn.AtMs + (long)Math.Ceiling(spawn.Path.Duration * 1000), spawn.EndMs);
                Assert.InRange(spawn.UntilMs, spawn.AtMs, phase.EndMs + FishSchedule.FleeMs);
                Assert.InRange(spawn.AtMs, phase.StartMs, phase.EndMs);

                var sighting = world.Find(spawn.FishId);
                Assert.Equal(new FishSighting(spawn.FishId, spawn.Kind, spawn.AtMs, spawn.UntilMs, InParade: false), sighting);
            }
        }

        // A check that looked at nothing would pass.
        Assert.True(counted > 500, $"{counted} fish in ten normal phases");
    }

    [Fact]
    public void Parades_have_the_clients_slot_counts_and_their_fish_come_after_four_seconds()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var counts = new Dictionary<int, int>();

        for (var index = 1; index < 16; index += 2)
        {
            var parade = world.Phase(index).Parade!;
            counts[parade.Shape.ParadeKind] = parade.Slots.Count;
            Assert.Equal(parade.AnchorMs + ParadeShape.StartDelayMs, parade.FromMs);
            Assert.Equal(parade.AnchorMs + parade.Shape.DurationMs + FishSchedule.HitMarginMs, parade.UntilMs);
            for (var slot = 0; slot < parade.Slots.Count; slot++)
            {
                Assert.Equal(((long)index * FishSchedule.FishIdsPerPhase) + slot + 1, parade.Slots[slot].FishId);
                Assert.Equal(parade.Shape.SlotKinds[slot], parade.Slots[slot].Kind);
            }

            var last = parade.Slots[^1];
            Assert.Equal(new FishSighting(last.FishId, last.Kind, parade.FromMs, parade.UntilMs, InParade: true), world.Find(last.FishId));
        }

        Assert.Equal(143, counts[0]);
        Assert.Equal(75, counts[1]);
        Assert.Equal(182, counts[2]);
        Assert.Equal(127, counts[3]);
        Assert.Equal(59, counts[4]);
    }

    /// <summary>
    /// The king swims with its eight soldiers abreast (docs/THIET-KE-BAN-CA.md §9.1): all start together on the king's path moved
    /// sideways, the soldiers before the king in the arrival order — the client marks as soldiers only those it has when the king
    /// comes; kind 11 swims nowhere else. The squid and the bomb swim alone, never in a school.
    /// </summary>
    [Fact]
    public void The_king_comes_after_its_eight_soldiers_abreast_and_the_squid_and_the_bomb_swim_alone()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var kings = 0;
        var squids = 0;
        var bombs = 0;
        for (var index = 0; index < 60; index += 2)
        {
            var spawns = world.Phase(index).Spawns;
            for (var rank = 0; rank < spawns.Count; rank++)
            {
                var spawn = spawns[rank];
                switch (spawn.Kind)
                {
                    case FishKinds.KingFish:
                        kings++;
                        var soldiers = spawns.Skip(rank - SpecialFish.KingSoldiers).Take(SpecialFish.KingSoldiers).ToList();
                        Assert.All(soldiers, soldier => Assert.Equal((SpecialFish.SoldierKind, spawn.AtMs, spawn.EndMs), (soldier.Kind, soldier.AtMs, soldier.EndMs)));
                        Assert.Equal(SpecialFish.KingSoldiers, soldiers.Select(soldier => soldier.Path.PositionAt(0)).Append(spawn.Path.PositionAt(0)).Distinct().Count() - 1);
                        break;
                    case SpecialFish.SoldierKind:
                        var king = spawns.Skip(rank + 1).FirstOrDefault(next => next.Kind != SpecialFish.SoldierKind);
                        Assert.True(king is { Kind: FishKinds.KingFish } && king.AtMs == spawn.AtMs, $"Soldier {spawn.FishId} swims without its king.");
                        break;
                    case FishKinds.LaserSquid:
                        squids++;
                        break;
                    case FishKinds.BombFish:
                        bombs++;
                        break;
                }
            }

            Assert.Equal(spawns.Count, spawns.Select(spawn => spawn.FishId).Distinct().Count());
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"30 normal phases: {kings} kings, {squids} squids, {bombs} bombs");
        Assert.True(kings > 0 && squids > 0 && bombs > 0, $"{kings} kings, {squids} squids, {bombs} bombs in 30 phases");
        var schoolOfSpecials = Enumerable.Range(0, 30).SelectMany(phase => world.Phase(phase * 2).Spawns)
            .Where(spawn => spawn.Kind is FishKinds.LaserSquid or FishKinds.BombFish)
            .GroupBy(spawn => spawn.AtMs)
            .Any(group => group.Count() > 1);
        Assert.False(schoolOfSpecials);
    }

    [Fact]
    public void A_late_joiner_is_sent_the_fish_on_their_paths_and_none_during_a_parade()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var normal = world.Phase(2);
        var at = normal.StartMs + 90_000;

        var swimming = world.SwimmingAt(at);

        Assert.NotEmpty(swimming);
        Assert.Equal(normal.Spawns.Where(spawn => spawn.AtMs <= at && at < spawn.EndMs).Select(spawn => spawn.FishId), swimming.Select(spawn => spawn.FishId));
        Assert.Empty(world.SwimmingAt(world.Phase(3).StartMs + 10_000));
    }

    [Fact]
    public void Ids_that_name_no_fish_find_nothing()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);

        Assert.Null(world.Find(0));
        Assert.Null(world.Find(-5));
        Assert.Null(world.Find(FishSchedule.FishIdsPerPhase)); // rank 9999 of phase 0: no phase draws that many
        Assert.Null(world.Find((1L * FishSchedule.FishIdsPerPhase) + 500)); // a parade's rank beyond its slots
    }

    /// <summary>
    /// About 25–40 fish on screen in a normal phase (Q5), measured on the widest screen every 5 s of six hours of world:
    /// the plan's numbers keep the sea full without crowding it.
    /// </summary>
    [Fact]
    public void A_normal_phase_keeps_a_full_sea()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var samples = new List<int>();
        var phases = 0;
        for (var index = 0; index < 120; index += 2)
        {
            var phase = world.Phase(index);
            var previous = index >= 2 ? world.Phase(index - 2) : null;
            // From a minute into the phase: the sea fills up after a parade, as the client shows it.
            for (var at = phase.StartMs + 60_000; at < phase.EndMs; at += 5_000)
            {
                samples.Add(phase.Spawns.Count(spawn => OnScreenAt(spawn, at)));
            }

            phases++;
            Assert.True(previous is null || previous.Spawns.Count < FishSchedule.FishIdsPerPhase);
        }

        var average = samples.Average();
        TestContext.Current.TestOutputHelper?.WriteLine($"{samples.Count} samples: {average:F1} fish on screen on average, {samples.Min()}–{samples.Max()}");
        Assert.True(phases == 60 && samples.Count > 1_000, $"{phases} phases, {samples.Count} samples");
        Assert.InRange(average, 25, 40);
    }

    private static bool OnScreenAt(Spawn spawn, long at)
    {
        if (at < spawn.AtMs || at >= spawn.EndMs)
        {
            return false;
        }

        var point = spawn.Path.PositionAt((at - spawn.AtMs) / 1000.0);
        return point.X is >= Screen.WidestLeft and <= Screen.WidestRight && point.Y is >= 0 and <= Screen.Height;
    }

    private static bool Beyond(PathPoint point) =>
        point.X < Screen.WidestLeft - 100 || point.X > Screen.WidestRight + 100 || point.Y < -100 || point.Y > Screen.Height + 100;

    private static string Describe(WorldPhase phase) =>
        $"{phase.Index} {phase.Kind} {phase.StartMs}-{phase.EndMs} scene {phase.SceneKind} | "
        + string.Join(";", phase.Spawns.Select(spawn => $"{spawn.FishId}:{spawn.Kind}@{spawn.AtMs}[{string.Join(" ", spawn.Path.Points)}]{spawn.EndMs}/{spawn.UntilMs}"))
        + (phase.Parade is { } parade ? $" | parade {parade.Shape.ParadeKind} {string.Join(",", parade.Slots.Select(slot => $"{slot.FishId}:{slot.Kind}"))}" : "");

    [Fact]
    public void Room_3s_dragon_visits_every_normal_phase_on_the_phases_last_id_and_leaves_the_arrivals_as_they_were()
    {
        var dragonRoom = ThiemThu.WorldOf(Seed, RoomKind.Dragon);
        var core = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        for (var index = 0; index < 12; index++)
        {
            var phase = dragonRoom.Phase(index);
            Assert.Null(core.Phase(index).Dragon);
            if (phase.Kind == PhaseKind.Parade)
            {
                Assert.Null(phase.Dragon);
                continue;
            }

            var dragon = phase.Dragon!;
            Assert.Equal(((long)index * FishSchedule.FishIdsPerPhase) + FishSchedule.FishIdsPerPhase, dragon.FishId);
            Assert.Equal(phase.StartMs + DragonBalls.ArrivesAtMs, dragon.AtMs);
            Assert.Equal(dragon.AtMs + DragonBalls.StaysMs, dragon.EndMs);
            Assert.True(dragon.EndMs + FishSchedule.HitMarginMs < phase.EndMs);
            Assert.Equal(new FishSighting(dragon.FishId, FishKinds.Dragon, dragon.AtMs, dragon.UntilMs, InParade: false), dragonRoom.Find(dragon.FishId));
            Assert.Null(core.Find(dragon.FishId));
            Assert.Equal(core.Phase(index).Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.AtMs, spawn.EndMs, spawn.UntilMs)), phase.Spawns.Select(spawn => (spawn.FishId, spawn.Kind, spawn.AtMs, spawn.EndMs, spawn.UntilMs)));
        }

        // Its side is drawn, both sides come.
        var sides = Enumerable.Range(0, 40).Select(index => dragonRoom.Phase(index * 2).Dragon!.FromLeft).Distinct().Count();
        Assert.Equal(2, sides);
        // Room 3's world is room 1's with the dragon; room 4's is room 1's with the frog, which is no fish of the schedule.
        Assert.Equal(ThiemThu.PlanOf(RoomKind.Normal) with { Boss = RoomBoss.Dragon }, ThiemThu.PlanOf(RoomKind.Dragon));
        Assert.Equal(ThiemThu.PlanOf(RoomKind.Normal) with { Boss = RoomBoss.Frog }, ThiemThu.PlanOf(RoomKind.Frog));
        Assert.Equal(RoomBoss.None, ThiemThu.PlanOf(RoomKind.Normal).Boss);
    }

}
