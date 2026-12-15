using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// Hải Thần's rules (2400; docs/THIET-KE-BAN-CA.md §2.7, §2.8): the 1999 client's catalogue at its speeds, its five parades — the
/// first carrying the mini boss and its guards —, a world that never sends what that client cannot take (kind 31, FishID 320000, a
/// fish it has no config for), the dragon's path, seven levels.
/// </summary>
public sealed class HaiThanRulesTests
{
    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private static readonly long[] Seeds = [1, 7, 20_261_215, -5, 9_007_199_254_740_991];

    /// <summary>
    /// The contract's §4.1 table: kind → (speed, least, most) — NodePoolConfig1999.js:12-285 × 1.005, the multipliers of
    /// Info_HeSoCa.png and the auto-fire popup's labels; the guards' (34–37) the popup's (ktf1999Loading.fire:16147-16600) and
    /// Info_TranHaiThan_1.png's.
    /// </summary>
    private static readonly Dictionary<int, (double Speed, int Least, int Most)> Contract = new()
    {
        [0] = (100.5, 2, 2), [1] = (100.5, 3, 3), [2] = (80.4, 4, 4), [3] = (80.4, 5, 5), [4] = (80.4, 6, 6), [5] = (80.4, 7, 7),
        [6] = (40.2, 8, 8), [7] = (60.3, 9, 9), [8] = (60.3, 10, 10), [9] = (60.3, 12, 12), [10] = (60.3, 15, 15), [11] = (60.3, 18, 18),
        [12] = (60.3, 20, 20), [13] = (40.2, 25, 25), [14] = (40.2, 30, 30), [15] = (40.2, 20, 60), [16] = (20.1, 50, 50),
        [17] = (40.2, 30, 100), [18] = (40.2, 80, 80), [19] = (40.2, 100, 100), [20] = (40.2, 60, 200), [21] = (40.2, 150, 150),
        [22] = (20.1, 180, 180), [23] = (20.1, 220, 220), [24] = (20.1, 100, 500), [25] = (20.1, 300, 300), [30] = (20.1, 100, 500),
        [34] = (20.1, 80, 80), [35] = (20.1, 20, 20), [36] = (20.1, 5, 5), [37] = (20.1, 40, 40),
    };

    [Fact]
    public void The_catalogue_is_the_contracts_at_the_1999_clients_speeds_and_nothing_else()
    {
        Assert.Equal(BanCaVersions.HaiThanGameId, HaiThan.GameId);
        var plain = HaiThan.Kinds.Where(kind => kind.Role is FishRole.Fixed or FishRole.Ranged).ToDictionary(kind => kind.Kind);
        Assert.Equal(Contract.Keys.Order(), plain.Keys.Order());
        Assert.All(Contract, pair => Assert.Equal(pair.Value, (plain[pair.Key].Speed, plain[pair.Key].Multiplier, plain[pair.Key].MaxMultiplier)));

        Assert.Equal(
            [
                (FishKinds.LaserSquid, FishRole.LaserSquid, 20.1), (FishKinds.Dragon, FishRole.Boss, 0.0), (FishKinds.MiniBoss, FishRole.MiniBoss, 0.0),
                (FishKinds.SilverGod, FishRole.Boss, 0.0), (FishKinds.BombFish, FishRole.BombFish, 20.1), (FishKinds.GoldenGod, FishRole.Boss, 0.0),
            ],
            HaiThan.Kinds.Where(kind => kind.Role is not (FishRole.Fixed or FishRole.Ranged)).Select(kind => (kind.Kind, kind.Role, kind.Speed)).OrderBy(kind => kind.Kind));

        // Four speeds are not Thiềm Thừ's: the reason the catalogue is a version's (a hit's window is its path over its speed).
        Assert.Equal([4, 6, 13, 16], Contract.Keys.Where(kind => ThiemThu.HasKind(kind) && ThiemThu.KindOf(kind).Speed != HaiThan.KindOf(kind).Speed).Order());
        foreach (var never in new[] { 31, FishKinds.KingFish, 90, 91, 92, 96, 910, FishKinds.GoldenFrog })
        {
            Assert.False(HaiThan.HasKind(never), $"kind {never}");
        }
    }

    /// <summary>
    /// The reconciliation reads the kinds a catch takes along by each desk's version (LedgerReconciler.BanCa.cs, step B3b): Hải Thần's
    /// kinds are Thiềm Thừ's to the role and the multipliers, but for its own — the mini boss and its guards, and the gods of room 4
    /// (step P4a), which Thiềm Thừ lacks.
    /// </summary>
    [Fact]
    public void Each_Hai_Than_kind_is_Thiem_Thus_to_the_role_and_the_multipliers_but_the_mini_boss_its_guards_and_the_gods()
    {
        int[] own = [FishKinds.MiniBoss, .. MiniBoss.GuardKinds, FishKinds.SilverGod, FishKinds.GoldenGod];
        Assert.Equal([33, 34, 35, 36, 37, 39, 79], own);
        Assert.All(HaiThan.Kinds.Where(kind => !own.Contains(kind.Kind)), kind =>
        {
            var theirs = ThiemThu.KindOf(kind.Kind);
            Assert.Equal((theirs.Role, theirs.Multiplier, theirs.MaxMultiplier), (kind.Role, kind.Multiplier, kind.MaxMultiplier));
        });
        Assert.All(own, kind => Assert.True(HaiThan.HasKind(kind) && !ThiemThu.HasKind(kind), $"kind {kind}"));
    }

    [Fact]
    public void The_five_parades_have_the_clients_slot_counts_and_durations()
    {
        Assert.Equal([0, 1, 2, 3, 4], HaiThan.Parades.Select(shape => shape.ParadeKind));
        Assert.Equal([124, 134, 182, 64, 174], HaiThan.Parades.Select(shape => shape.SlotKinds.Count));
        Assert.Equal([72_000, 51_000, 51_000, 41_500, 36_442], HaiThan.Parades.Select(shape => shape.DurationMs));
        Assert.All(HaiThan.Parades, shape => Assert.Empty(shape.Schools));
        Assert.Equal(ThiemThu.ParadeOf(2).SlotKinds, HaiThan.ParadeOf(2).SlotKinds);
        Assert.Equal([0, 1, 2, 3, 4], HaiThan.PlanOf(RoomKind.Normal).ParadeKinds);
    }

    /// <summary>
    /// Trấn Hải Thần marches in parade 0 (Info_TranHaiThan_1.png; the portal lead's Q5, 15/12): the body of the procession its own
    /// slot 0, its four guards the diamond ahead, one of each kind — and nowhere else: no other parade, no normal phase.
    /// </summary>
    [Fact]
    public void Parade_0_and_only_it_carries_the_mini_boss_and_one_guard_of_each_kind()
    {
        int[] march = [FishKinds.MiniBoss, 34, 35, 36, 37];
        Assert.Equal(march, HaiThan.ParadeOf(0).SlotKinds.Take(5));
        Assert.Equal(1, HaiThan.ParadeOf(0).SlotKinds.Count(kind => kind == FishKinds.MiniBoss));
        Assert.All(march, kind => Assert.Equal(1, HaiThan.ParadeOf(0).SlotKinds.Count(slot => slot == kind)));
        Assert.All(HaiThan.Parades.Skip(1), shape => Assert.DoesNotContain(shape.SlotKinds, kind => march.Contains(kind)));
        Assert.All(HaiThan.Rooms, room => Assert.DoesNotContain(HaiThan.PlanOf(room).Kinds, weight => march.Contains(weight.Kind)));

        var marches = 0;
        foreach (var seed in Seeds)
        {
            var world = HaiThan.WorldOf(seed, RoomKind.Dragon);
            for (var index = 1; index < 40; index += 2)
            {
                var parade = world.Phase(index).Parade!;
                if (parade.Shape.ParadeKind != 0)
                {
                    continue;
                }

                var boss = world.Find(parade.Slots[0].FishId)!;
                Assert.Equal((FishKinds.MiniBoss, true, parade.FromMs, parade.UntilMs), (boss.Kind, boss.InParade, boss.FromMs, boss.UntilMs));
                Assert.Equal(march, parade.Slots.Take(5).Select(slot => world.Find(slot.FishId)!.Kind));
                marches++;
            }
        }

        // Every fifth parade: four in twenty a seed.
        Assert.Equal(Seeds.Length * 4, marches);
    }

    [Fact]
    public void The_plan_is_Thiem_Thus_core_without_the_king_and_kind_31_and_with_kind_11()
    {
        var theirs = ThiemThu.PlanOf(RoomKind.Normal);
        var ours = HaiThan.PlanOf(RoomKind.Normal);
        Assert.Equal(
            theirs.Kinds.Where(weight => weight.Kind is not (FishKinds.KingFish or 31)).Append(new KindWeight(11, 45)).OrderBy(weight => weight.Kind),
            ours.Kinds.OrderBy(weight => weight.Kind));
        // The rhythm is Thiềm Thừ's: every number of the plan but its weights (its lists compare by their items).
        Assert.Equal(theirs.ParadeKinds, ours.ParadeKinds);
        Assert.Equal(theirs with { Kinds = ours.Kinds, ParadeKinds = ours.ParadeKinds, LuckyPercent = 3 }, ours);
        Assert.Equal(0, theirs.LuckyPercent);
        Assert.Equal([RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog], HaiThan.Rooms);
        Assert.Equal(ours with { Boss = RoomBoss.Dragon }, HaiThan.PlanOf(RoomKind.Dragon));
        Assert.Equal(ours with { Boss = RoomBoss.Gods }, HaiThan.PlanOf(RoomKind.Frog));
        Assert.Equal((RoomKind.Frog, (RoomKind?)null), (HaiThan.RoomOf(RoomBoss.Gods), HaiThan.RoomOf(RoomBoss.Frog)));
    }

    /// <summary>
    /// What the 1999 client cannot take, never sent (the contract's §10.8): kind 31, a kind it has no config for, FishID 320000 (its
    /// "no catch", gfFishManager.js:161 — the last id of phase 31) — every fish of 40 phases of five seeds in rooms 1, 3 and 4, the
    /// dragon's and the gods' ids too; every fish swims at its kind's speed.
    /// </summary>
    [Fact]
    public void No_world_sends_kind_31_a_kind_the_client_lacks_or_fish_320000()
    {
        var counted = 0;
        foreach (var room in HaiThan.Rooms)
        {
            foreach (var seed in Seeds)
            {
                var world = HaiThan.WorldOf(seed, room);
                for (var index = 0; index < 40; index++)
                {
                    var phase = world.Phase(index);
                    foreach (var spawn in phase.Spawns)
                    {
                        counted++;
                        Assert.True(HaiThan.HasKind(spawn.Kind) && spawn.Kind != 31, $"kind {spawn.Kind}");
                        Assert.NotEqual(320_000, spawn.FishId);
                        Assert.Equal(HaiThan.KindOf(spawn.Kind).Speed, spawn.Path.Speed);
                    }

                    foreach (var slot in phase.Parade?.Slots ?? [])
                    {
                        counted++;
                        Assert.True(HaiThan.HasKind(slot.Kind) && slot.Kind != 31, $"kind {slot.Kind}");
                        Assert.NotEqual(320_000, slot.FishId);
                    }

                    Assert.NotEqual(320_000, phase.Dragon?.FishId ?? 0);
                    if (phase.God is { } god)
                    {
                        counted++;
                        Assert.True(HaiThan.HasKind(god.Kind), $"kind {god.Kind}");
                        Assert.NotEqual(320_000, god.FishId);
                    }
                }

                Assert.Null(world.Find(320_000));
            }
        }

        // A check that looked at nothing would pass.
        Assert.True(counted > 20_000, $"{counted} fish");
    }

    /// <summary>
    /// The dragon (room 3 only) takes one of the client's three paths (gfDragon.js:13-17, 87), drawn after its side from its visit's
    /// own stream: Thiềm Thừ's worlds keep every draw (WorldGoldenTests), and its side is the same in both versions.
    /// </summary>
    [Fact]
    public void The_dragon_comes_to_room_3_only_on_one_of_three_paths()
    {
        var paths = new HashSet<int>();
        foreach (var seed in Seeds)
        {
            var normal = HaiThan.WorldOf(seed, RoomKind.Normal);
            var dragonRoom = HaiThan.WorldOf(seed, RoomKind.Dragon);
            var theirs = ThiemThu.WorldOf(seed, RoomKind.Dragon);
            for (var index = 0; index < 40; index += 2)
            {
                Assert.Null(normal.Phase(index).Dragon);
                var dragon = dragonRoom.Phase(index).Dragon!;
                Assert.InRange(dragon.Path, 1, DragonBalls.Paths);
                Assert.Equal(theirs.Phase(index).Dragon!.FromLeft, dragon.FromLeft);
                Assert.Equal(theirs.Phase(index).Dragon!.Path, dragon.Path);
                paths.Add(dragon.Path);
            }
        }

        Assert.Equal([1, 2, 3], paths.Order());
    }

    [Fact]
    public void Seven_levels_in_rooms_1_3_and_4_and_no_more()
    {
        long[] room1 = [100, 200, 500, 1_000, 2_000, 5_000, 10_000];
        long[] room3 = [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000];
        Assert.Equal(7, HaiThan.MostBetLevels);
        Rooms.Validate(HaiThan, [new RoomRules(RoomKind.Normal, room1, 9_600), new RoomRules(RoomKind.Dragon, room3, 9_600), new RoomRules(RoomKind.Frog, room3, 9_600)]);

        Assert.Throws<ArgumentException>(() => Rooms.Validate(HaiThan, [new RoomRules(RoomKind.Normal, [.. room1, 20_000], 9_600)]));
        Assert.Throws<ArgumentException>(() => Rooms.Validate(HaiThan, [new RoomRules(RoomKind.Frog, [.. room3, 200_000], 9_600)]));
        Assert.Throws<ArgumentException>(() => Rooms.Validate(HaiThan, [new RoomRules((RoomKind)2, room3, 9_600)]));
        Rooms.Validate(ThiemThu, [new RoomRules(RoomKind.Normal, [.. room1, 20_000], 9_600)]);
    }

    [Fact]
    public void Each_version_has_its_rules_and_an_unknown_one_none()
    {
        Assert.Equal(BanCaVersions.All, BanCaRules.All.Select(rules => rules.GameId));
        Assert.Same(HaiThan, BanCaRules.Of(BanCaVersions.HaiThanGameId));
        Assert.Same(ThiemThu, BanCaRules.Of(BanCaVersions.ThiemThuGameId));
        Assert.Throws<ArgumentOutOfRangeException>(() => BanCaRules.Of(1999));
    }
}
