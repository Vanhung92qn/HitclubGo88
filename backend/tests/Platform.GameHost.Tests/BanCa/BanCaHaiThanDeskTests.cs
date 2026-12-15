using Games.BanCa;
using Games.BanCa.HaiThan;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// A Hải Thần desk's decisions on its mini boss and its lucky fish (step B3b; docs/THIET-KE-BAN-CA.md §2.8), the money's draws
/// planned: Trấn Hải Thần drops a fin, breaks its pieces in order and is caught by its gem with its guards still alive; a piece that did
/// not stand is whole again at the next settled read; a lucky fish is caught L times less often and pays L times; a bomb's blast spares
/// lucky fish, a laser's beam takes one whole or passes it over. No database: the desk alone, at moments of its world.
/// </summary>
public sealed class BanCaHaiThanDeskTests
{
    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

    private const long Seed = 0x1993_2400;
    private const long Session = 7;
    private const int Rtp = 9_600;
    private static readonly DateTimeOffset WorldStart = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    private static readonly FishSchedule World = HaiThan.WorldOf(Seed, RoomKind.Normal);

    /// <summary>Hải Thần's room 1 as V600 writes it: seven levels, 96%.</summary>
    private static readonly RoomRules Room1 = new(RoomKind.Normal, [100, 200, 500, 1_000, 2_000, 5_000, 10_000], Rtp);

    /// <summary>A draw that misses whatever the worth: the last of every range.</summary>
    private const int Miss = int.MaxValue;

    /// <summary>
    /// Each hit's class first (of 100: below 6 a fin, then the gem by the pieces broken — 4, 8, 15, 30, 94 —, else the next piece), then
    /// its catch: a fin ×7, the shield and the trident from 0 and 1 pieces, a hit that misses, then the gem with three guards alive.
    /// </summary>
    [Fact]
    public void The_boss_drops_a_fin_breaks_its_pieces_in_order_and_its_gem_catches_it_with_its_guards_alive()
    {
        var (boss, guards, at) = Boss();
        var draws = new Planned();
        var desk = Desk(draws);

        draws.Plan(0, 0, 5);
        var fin = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Equal((MiniBoss.Kind, 0), (fin.Kind, fin.Multiplier));
        Assert.Equal(new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, 7), fin.Award);
        Assert.Equal(0, desk.MiniBossStageHeld(boss));

        draws.Plan(50, 0);
        var shield = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Equal(new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Shield, null, null, 120) { FromStage = 0 }, shield.Award);
        draws.Plan(50, 0);
        var trident = desk.Decide(boss, Session + 1, 100, at, holdsLaser: false);
        Assert.Equal(new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Trident, null, null, 90) { FromStage = 1 }, trident.Award);
        Assert.Equal(2, desk.MiniBossStageHeld(boss));

        draws.Plan(50, Miss);
        var missed = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Null(missed.Award);
        Assert.Equal(0, missed.Multiplier);

        // A guard dies first; the gem (class 7: below 6 + 15 at two pieces broken) takes the three still alive.
        desk.Caught(guards[1].FishId, Session + 2);
        draws.Plan(7, 0);
        var gem = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Equal((MiniBoss.Kind, MiniBoss.GemMultiplier, 0), (gem.Kind, gem.Multiplier, gem.GrantsLaser));
        Assert.Null(gem.Award);
        Assert.Equal([guards[0], guards[2], guards[3]], gem.Along);
        Assert.All(gem.Along, victim => Assert.Equal(LuckyFish.None, victim.Lucky));

        // The boss and its guards are dying here now: another hit catches nothing.
        draws.Plan(7, 0);
        Assert.Equal(0, desk.Decide(boss, Session + 1, 100, at, holdsLaser: false).Multiplier);
        Assert.Equal(0, desk.Decide(guards[0].FishId, Session + 1, 100, at, holdsLaser: false).Multiplier);
    }

    [Fact]
    public void A_piece_that_did_not_stand_is_whole_again_at_the_next_settled_read_never_at_a_read_a_piece_overtook()
    {
        var (boss, _, at) = Boss();
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var draws = new Planned();
        var desk = Desk(draws);

        // A piece decided: the desk's boss a piece further at once; a read while its batch is written says nothing lower.
        draws.Plan(50, 0);
        var shield = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        var during = desk.MiniBossReadStarts(worldNow);
        Assert.Equal((boss, -1L), during);
        desk.MiniBossRead(during!.Value, null);
        Assert.Equal(1, desk.MiniBossStageHeld(boss));

        // Its batch did not stand (another seat broke it first): a read begun before that is not the truth — the next one is.
        var early = desk.MiniBossReadStarts(worldNow)!.Value;
        desk.BossesReleased(Session, Pieces(boss, shield));
        desk.MiniBossRead(early, 0);
        Assert.Equal(1, desk.MiniBossStageHeld(boss));
        desk.MiniBossRead(desk.MiniBossReadStarts(worldNow)!.Value, 0);
        Assert.Equal(0, desk.MiniBossStageHeld(boss));

        // A read begun with nothing written but merged after a piece was decided: not the truth; more pieces from any read are.
        var overtaken = desk.MiniBossReadStarts(worldNow)!.Value;
        draws.Plan(50, 0);
        var again = desk.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Equal(0, again.Award!.FromStage);
        desk.MiniBossRead(overtaken, 0);
        Assert.Equal(1, desk.MiniBossStageHeld(boss));
        desk.MiniBossRead(overtaken, 3);
        Assert.Equal(3, desk.MiniBossStageHeld(boss));
        draws.Plan(50, 0);
        Assert.Equal(new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Hat, null, null, 30) { FromStage = 3 },
            desk.Decide(boss, Session + 1, 100, at, holdsLaser: false).Award);

        // Its catch written (with the piece its batch carried): caught for every hit.
        Assert.Equal(4, desk.MiniBossStageHeld(boss));
        desk.BossesWritten(Session, Pieces(boss, again), new BanCaWritten(1, [], [], [new BanCaCatch(2, boss, MiniBoss.Kind, 100, 150, 15_000)], [], [], [], 0, 0, 0, 0)
        {
            Awards = [new BanCaAwarded(1, boss, again.Award!, 100, 12_000)],
        });
        Assert.Equal(5, desk.MiniBossStageHeld(boss));
        draws.Plan(7, 0);
        Assert.Equal(0, desk.Decide(boss, Session + 2, 100, at, holdsLaser: false).Multiplier);

        // A seat whose writer ended without its batch: its pieces are released with it.
        var other = Desk(draws);
        draws.Plan(50, 0);
        _ = other.Decide(boss, Session, 100, at, holdsLaser: false);
        Assert.Equal(-1L, other.MiniBossReadStarts(worldNow)!.Value.Moves);
        other.SeatWriterEnded(Session);
        var settled = other.MiniBossReadStarts(worldNow)!.Value;
        Assert.True(settled.Moves >= 0);
        other.MiniBossRead(settled, null);
        Assert.Equal(0, other.MiniBossStageHeld(boss));
    }

    [Fact]
    public void A_lucky_fish_is_caught_its_times_less_often_and_pays_its_times_its_multiplier()
    {
        var (fish, lucky, at) = FirstLucky();
        var kind = HaiThan.KindOf(fish.Kind);
        var (wins, draws) = CatchOdds.Odds(kind, lucky, Rtp);
        Assert.Equal((CatchOdds.Odds(kind, Rtp).Wins, CatchOdds.Odds(kind, Rtp).Draws * lucky), (wins, draws));

        var caught = Desk(new Planned(wins - 1)).Decide(fish.FishId, Session, 100, at, holdsLaser: false);
        Assert.Equal((fish.Kind, kind.Multiplier * lucky, lucky), (caught.Kind, caught.Multiplier, caught.Lucky));

        var missed = Desk(new Planned(wins)).Decide(fish.FishId, Session, 100, at, holdsLaser: false);
        Assert.Equal((0, LuckyFish.None), (missed.Multiplier, missed.Lucky));
    }

    /// <summary>
    /// Every bomb of the first normal phases, caught with its largest budget at a moment a lucky fish is on the screen: its blast takes
    /// plain fish, never a lucky one.
    /// </summary>
    [Fact]
    public void A_bombs_blast_never_takes_a_lucky_fish()
    {
        var blasts = 0;
        var taken = 0;
        for (var index = 0; index < 120; index += 2)
        {
            foreach (var bomb in World.Phase(index).Spawns.Where(spawn => spawn.Kind == FishKinds.BombFish && spawn.EndMs - spawn.AtMs > 8_000))
            {
                var worldNow = bomb.AtMs + 3_000;
                var luckyOnScreen = World.SwimmingAt(worldNow).Where(spawn => spawn.Lucky != LuckyFish.None && OnScreen(spawn, worldNow)).Select(spawn => spawn.FishId).ToHashSet();
                if (luckyOnScreen.Count == 0)
                {
                    continue;
                }

                // The catch, then the largest budget (500), then every shuffle and multiplier draw 0.
                var caught = Desk(new Planned(0, SpecialFish.BombMostBudget - SpecialFish.BombLeastBudget))
                    .Decide(bomb.FishId, Session, 100, WorldStart.ToUnixTimeMilliseconds() + worldNow, holdsLaser: false);
                Assert.Equal(SpecialFish.BombMultiplier, caught.Multiplier);
                Assert.All(caught.Along, victim =>
                {
                    Assert.DoesNotContain(victim.FishId, luckyOnScreen);
                    Assert.Equal(LuckyFish.None, World.Find(victim.FishId)!.Lucky);
                });
                blasts++;
                taken += caught.Along.Count;
            }
        }

        Assert.True(blasts >= 3, $"only {blasts} blasts with a lucky fish on the screen");
        Assert.True(taken > blasts, $"the blasts took {taken} fish");
    }

    [Fact]
    public void A_laser_beam_takes_a_lucky_fish_whole_when_its_pay_fits_and_passes_it_over_when_not()
    {
        var (fish, lucky, at) = FirstLucky();
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var pay = HaiThan.KindOf(fish.Kind).Multiplier * lucky;
        var plain = World.SwimmingAt(worldNow)
            .Where(spawn => spawn.FishId != fish.FishId && spawn.Lucky == LuckyFish.None && spawn.UntilMs - worldNow > 2_000 && HaiThan.KindOf(spawn.Kind).Role == FishRole.Fixed)
            .First(spawn => HaiThan.KindOf(spawn.Kind).Multiplier < pay);
        var small = HaiThan.KindOf(plain.Kind).Multiplier;

        // Its whole pay fits: it dies for it, and the plain fish after it with what is left.
        var whole = Desk(new Always(0)).Beam([fish.FishId, plain.FishId], pay + small, Session, at);
        Assert.Equal([new Victim(fish.FishId, fish.Kind, pay) { Lucky = lucky }, new Victim(plain.FishId, plain.Kind, small)], whole);

        // Its multiplier alone would fit, its pay not: passed over, the plain fish after it taken.
        var over = Desk(new Always(0)).Beam([fish.FishId, plain.FishId], pay - 1, Session, at);
        Assert.Equal([new Victim(plain.FishId, plain.Kind, small)], over);
    }

    /// <summary>Trấn Hải Thần of the first parade 0, its four guards (slots 1–4) and a moment 3 s after it can be hit (the host's clock, ms).</summary>
    private static (long Boss, Victim[] Guards, long At) Boss()
    {
        var phase = Enumerable.Range(0, 60).Select(index => World.Phase((index * 2) + 1)).First(phase => phase.Parade!.Shape.ParadeKind == 0);
        var slots = phase.Parade!.Slots;
        Assert.Equal(MiniBoss.Kind, slots[0].Kind);
        Assert.Equal(MiniBoss.GuardKinds, slots.Skip(1).Take(4).Select(slot => slot.Kind));
        var guards = slots.Skip(1).Take(4).Select(slot => new Victim(slot.FishId, slot.Kind, HaiThan.KindOf(slot.Kind).Multiplier)).ToArray();
        var sighting = World.Find(slots[0].FishId)!;
        return (slots[0].FishId, guards, WorldStart.ToUnixTimeMilliseconds() + sighting.FromMs + 3_000);
    }

    /// <summary>The first lucky fish of a fixed multiplier in the world that swims at least 8 s, its times, and a moment 3 s into its path.</summary>
    private static (Spawn Fish, int Lucky, long At) FirstLucky()
    {
        for (var index = 0; index < 200; index += 2)
        {
            if (World.Phase(index).Spawns.FirstOrDefault(spawn => spawn.Lucky != LuckyFish.None && HaiThan.KindOf(spawn.Kind).Role == FishRole.Fixed && spawn.EndMs - spawn.AtMs > 8_000) is { } fish)
            {
                return (fish, fish.Lucky, WorldStart.ToUnixTimeMilliseconds() + fish.AtMs + 3_000);
            }
        }

        throw new InvalidOperationException("No lucky fish in a hundred phases.");
    }

    private static bool OnScreen(Spawn spawn, long worldNow)
    {
        var point = spawn.Path.PositionAt((worldNow - spawn.AtMs) / 1000.0);
        return worldNow < spawn.EndMs && point.X is >= Screen.WidestLeft and <= Screen.WidestRight && point.Y is >= 0 and <= Screen.Height;
    }

    private static BanCaBatch Pieces(long boss, BanCaDecision decision) =>
        new(Session, 1, 1, [], [new BanCaHit(1, boss, MiniBoss.Kind, 0) { Award = decision.Award }], []);

    private static BanCaDesk Desk(IRandomSource draws)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaHaiThanWire(), Draws = draws };
        return new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.HaiThanGameId, RoomKind.Normal, Seed, WorldStart, WorldStart, null), Room1, [], services, NullLoggerFactory.Instance, CancellationToken.None);
    }

    /// <summary>Draws planned before each decision, each within its range, then always 0.</summary>
    private sealed class Planned : IRandomSource
    {
        private readonly Queue<int> _next = new();

        public Planned(params int[] draws) => Plan(draws);

        public void Plan(params int[] draws)
        {
            _next.Clear();
            foreach (var draw in draws)
            {
                _next.Enqueue(draw);
            }
        }

        public int NextBelow(int exclusiveMax) => Math.Min(_next.Count > 0 ? _next.Dequeue() : 0, exclusiveMax - 1);
    }

    private sealed class Always(int draw) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => Math.Min(draw, exclusiveMax - 1);
    }
}
