using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.GameHost.Games.BanCa.ThiemThu;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// The desk's decisions on the special fish (BanCaDesk.Decide, BanCaDesk.Beam; docs/THIET-KE-BAN-CA.md §9.1), the money's draws
/// scripted: the king with its soldiers alive, its payout grown by the hits that missed; the bomb's blast of the screen's plain
/// fish within its budget; the squid's laser, none while one is held; a leader's school in parade 4; a laser's beam over the fish
/// its client names. No database: the desk alone, at moments of its world the schedule says.
/// </summary>
public sealed class BanCaDeskDecisionTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const long Seed = 0x1993_0400;
    private const long Session = 7;
    private static readonly DateTimeOffset WorldStart = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    private static readonly FishSchedule World = ThiemThu.WorldOf(Seed, RoomKind.Normal);

    [Fact]
    public void The_king_takes_its_soldiers_alive_and_each_hit_that_misses_grows_its_payout()
    {
        var (king, at) = First(FishKinds.KingFish);
        // Three hits that miss, then one that catches.
        var desk = Desk(new Scripted(Miss, Miss, Miss, 0));
        var soldiers = Enumerable.Range(1, SpecialFish.KingSoldiers).Select(rank => king.FishId - rank).Order().ToList();
        desk.Caught(soldiers[0], Session);

        for (var hit = 0; hit < 3; hit++)
        {
            Assert.Equal(0, desk.Decide(king.FishId, Session, 100, at, holdsLaser: false).Multiplier);
        }

        var caught = desk.Decide(king.FishId, Session, 100, at, holdsLaser: false);
        Assert.Equal((FishKinds.KingFish, SpecialFish.KingFirstPayout + 3, 0), (caught.Kind, caught.Multiplier, caught.GrantsLaser));
        Assert.Equal(soldiers.Skip(1), caught.Along.Select(victim => victim.FishId).Order());
        Assert.All(caught.Along, victim => Assert.Equal((SpecialFish.SoldierKind, 18), (victim.Kind, victim.Multiplier)));

        // The king and its soldiers are dying here now: another hit on one of them catches nothing.
        Assert.Equal(0, desk.Decide(soldiers[1], Session + 1, 100, at, holdsLaser: false).Multiplier);
    }

    [Fact]
    public void The_bombs_blast_takes_plain_fish_on_the_screen_within_its_budget()
    {
        var (bomb, at) = First(FishKinds.BombFish);
        var desk = Desk(new Always(0));

        var caught = desk.Decide(bomb.FishId, Session, 100, at, holdsLaser: false);

        Assert.Equal(SpecialFish.BombMultiplier, caught.Multiplier);
        Assert.NotEmpty(caught.Along);
        Assert.InRange(caught.Along.Sum(victim => victim.Multiplier), 1, SpecialFish.BombLeastBudget);
        Assert.Equal(caught.Along.Count, caught.Along.Select(victim => victim.FishId).Distinct().Count());
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var phase = World.PhaseAt(worldNow);
        Assert.All(caught.Along, victim =>
        {
            Assert.True(SpecialFish.Blastable(ThiemThu, victim.Kind));
            Assert.NotEqual(bomb.FishId, victim.FishId);
            var spawn = phase.Spawns.Single(spawn => spawn.FishId == victim.FishId);
            var point = spawn.Path.PositionAt((worldNow - spawn.AtMs) / 1000.0);
            Assert.True(point.X is >= Screen.WidestLeft and <= Screen.WidestRight && point.Y is >= 0 and <= Screen.Height, $"fish {victim.FishId} is off the screen");
        });
    }

    [Fact]
    public void The_squid_grants_a_laser_unless_one_is_held()
    {
        var (squid, at) = First(FishKinds.LaserSquid);

        var granting = Desk(new Always(0)).Decide(squid.FishId, Session, 100, at, holdsLaser: false);
        var holding = Desk(new Always(0)).Decide(squid.FishId, Session, 100, at, holdsLaser: true);

        Assert.Equal((SpecialFish.SquidMultiplier, SpecialFish.LaserBudget), (granting.Multiplier, granting.GrantsLaser));
        Assert.Equal((SpecialFish.SquidMultiplier, 0), (holding.Multiplier, holding.GrantsLaser));
        Assert.Empty(granting.Along);
    }

    [Fact]
    public void A_leader_takes_its_school_along_in_parade_4()
    {
        var phase = Enumerable.Range(0, 40).Select(index => World.Phase((index * 2) + 1)).First(phase => phase.Parade!.Shape.ParadeKind == 4);
        var parade = phase.Parade!;
        var at = WorldStart.ToUnixTimeMilliseconds() + parade.FromMs + 1_000;
        var leader = parade.Slots[21];
        var desk = Desk(new Always(0));
        desk.Caught(parade.Slots[22].FishId, Session);

        var caught = desk.Decide(leader.FishId, Session, 100, at, holdsLaser: false);

        Assert.Equal((91, 6), (caught.Kind, caught.Multiplier));
        Assert.Equal(parade.Slots.Skip(23).Take(13).Select(slot => slot.FishId), caught.Along.Select(victim => victim.FishId));
        Assert.All(caught.Along, victim => Assert.Equal((1, 3), (victim.Kind, victim.Multiplier)));
    }

    [Fact]
    public void A_laser_beam_spends_its_budget_on_the_plain_living_fish_its_client_names_in_order()
    {
        var (squid, at) = First(FishKinds.LaserSquid);
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var swimming = World.SwimmingAt(worldNow).Where(spawn => spawn.EndMs - worldNow > 2_000).ToList();
        var plain = swimming.Where(spawn => ThiemThu.KindOf(spawn.Kind).Role == FishRole.Fixed).Select(spawn => spawn.FishId).Take(6).ToList();
        Assert.True(plain.Count >= 3, "a full sea has plain fish");
        var desk = Desk(new Always(0));
        desk.Caught(plain[0], Session);

        // The squid itself, a dead fish, an id of no fish: none of them is the beam's.
        var victims = desk.Beam([squid.FishId, plain[0], 9_999_999, .. plain.Skip(1), plain[1]], SpecialFish.LaserBudget, Session, at);

        var expected = SpecialFish.Spend(ThiemThu, SpecialFish.LaserBudget, plain.Skip(1).Select(id => (id, World.Find(id)!.Kind)), new Always(0));
        Assert.Equal(expected, victims);
        Assert.InRange(victims.Sum(victim => victim.Multiplier), 1, SpecialFish.LaserBudget);
        Assert.All(victims, victim => Assert.Equal(0, desk.Decide(victim.FishId, Session + 1, 100, at, holdsLaser: false).Multiplier));
    }

    /// <summary>A draw that misses whatever the worth: the last of every range (the least worth is 2, so 9 999 ≥ 9 600 at least).</summary>
    private const int Miss = int.MaxValue;

    private static BanCaDesk Desk(IRandomSource draws)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaThiemThuWire(), Draws = draws };
        return new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.ThiemThuGameId, RoomKind.Normal, Seed, WorldStart, WorldStart, null), global::Games.BanCa.Rooms.Defaults[0], [], services, NullLoggerFactory.Instance, CancellationToken.None);
    }

    /// <summary>The first fish of <paramref name="kind"/> in the world, and a moment 3 s into its path (the host's clock, ms).</summary>
    [Fact]
    public void The_auto_lose_dial_misses_every_hit_while_the_levers_act_and_the_rooms_return_decides_the_rest()
    {
        var (fish, at) = First(8);
        var rules = global::Games.BanCa.Rooms.Defaults[0];

        var on = LeverDesk(new Always(0), leversOn: true);
        on.UseLevers(new BanCaLevers(rules, 100, null));
        Assert.Equal(0, on.Decide(fish.FishId, Session, 100, at, holdsLaser: false).Multiplier);

        // Sign-up open: the dial does nothing.
        var off = LeverDesk(new Always(0), leversOn: false);
        off.UseLevers(new BanCaLevers(rules, 100, null));
        Assert.True(off.Decide(fish.FishId, Session, 100, at, holdsLaser: false).Multiplier > 0);

        // The room's return the admin set: none returned, nothing caught.
        var dry = LeverDesk(new Always(0), leversOn: true);
        dry.UseLevers(new BanCaLevers(rules with { RtpBasisPoints = 0 }, 0, null));
        Assert.Equal(0, dry.Decide(fish.FishId, Session, 100, at, holdsLaser: false).Multiplier);
        Assert.Equal(0, dry.Rules.RtpBasisPoints);
    }

    private static BanCaDesk LeverDesk(IRandomSource draws, bool leversOn)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaThiemThuWire(), Draws = draws, LeversOn = () => leversOn };
        return new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.ThiemThuGameId, RoomKind.Normal, Seed, WorldStart, WorldStart, null), global::Games.BanCa.Rooms.Defaults[0], [], services, NullLoggerFactory.Instance, CancellationToken.None);
    }

    private static (Spawn Fish, long At) First(int kind)
    {
        for (var index = 0; index < 200; index += 2)
        {
            if (World.Phase(index).Spawns.FirstOrDefault(spawn => spawn.Kind == kind && spawn.EndMs - spawn.AtMs > 8_000) is { } fish)
            {
                return (fish, WorldStart.ToUnixTimeMilliseconds() + fish.AtMs + 3_000);
            }
        }

        throw new InvalidOperationException($"No fish of kind {kind} in a hundred phases.");
    }

    /// <summary>The same draw every time, within its range.</summary>
    [Fact]
    public void The_dragon_drops_balls_by_number_and_pops_only_once_six_are_written()
    {
        var (desk, dragon, at) = DragonDesk(new Always(0), jackpot: 50_000_000);

        var balls = Enumerable.Range(0, 6).Select(_ => desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false)).ToList();
        Assert.Equal([1, 2, 3, 4, 5, 6], balls.Select(ball => ball.Award!.Ordinal));
        Assert.All(balls, ball => Assert.Equal((BanCaAwardKind.Ball, DragonBalls.ChanceOf(0), 9_600, 0), (ball.Award!.Kind, ball.Award.ChanceBasisPoints!.Value, ball.Award.RtpBasisPoints!.Value, ball.Multiplier)));

        // Six being written: no seventh ball, and no pop before they are.
        var waiting = desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false);
        Assert.Null(waiting.Award);
        Assert.Null(waiting.Pop);

        desk.BossesWritten(Session, BallsBatch(dragon, balls), Written(dragon, balls));
        var popping = desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false);
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null), popping.Pop);

        // Its pop written: the visit is over, for everyone.
        var popBatch = new BanCaBatch(Session, 1, 2, [], [new BanCaHit(7, dragon.FishId, FishKinds.Dragon, 0) { Pop = popping.Pop }], []);
        desk.BossesWritten(Session, popBatch, new BanCaWritten(2, [], [], [], [], [], [], 0, 0, 0, 0)
        {
            Pops = [new BanCaPopped(7, dragon.FishId, (short)RoomKind.Dragon, BanCaPopCause.DragonBall, 1_000, 50_000_000, 50_000_000)],
        });
        var after = desk.Decide(dragon.FishId, Session + 1, 1_000, at, holdsLaser: false);
        Assert.Null(after.Award);
        Assert.Null(after.Pop);
    }

    [Fact]
    public void Without_a_jackpot_read_the_dragon_never_pops_and_a_ball_not_written_is_a_free_number_again()
    {
        var (desk, dragon, at) = DragonDesk(new Always(0), jackpot: null);
        var balls = Enumerable.Range(0, 6).Select(_ => desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false)).ToList();
        desk.BossesWritten(Session, BallsBatch(dragon, balls), Written(dragon, balls));
        Assert.Null(desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false).Pop);

        var other = desk.Decide(dragon.FishId, Session + 1, 1_000, at, holdsLaser: false);
        Assert.Equal(1, other.Award!.Ordinal);
        desk.BossesReleased(Session + 1, new BanCaBatch(Session + 1, 1, 1, [], [new BanCaHit(1, dragon.FishId, FishKinds.Dragon, 0) { Award = other.Award }], []));
        Assert.Equal(1, desk.Decide(dragon.FishId, Session + 1, 1_000, at, holdsLaser: false).Award!.Ordinal);

        // The highest level drops more often: its chance.
        Assert.Equal(DragonBalls.ChanceOf(9), desk.Decide(dragon.FishId, Session + 2, 1_000_000, at, holdsLaser: false).Award!.ChanceBasisPoints);

        // Before its arrival and after its stay: no dragon to hit.
        Assert.Null(desk.Decide(dragon.FishId, Session + 3, 1_000, WorldStart.ToUnixTimeMilliseconds() + dragon.AtMs - 1_000, holdsLaser: false).Award);
        Assert.Null(desk.Decide(dragon.FishId, Session + 3, 1_000, WorldStart.ToUnixTimeMilliseconds() + dragon.UntilMs + 1, holdsLaser: false).Award);
    }

    [Fact]
    public void The_frog_steps_by_its_draws_roars_over_the_screens_plain_fish_and_pops_only_with_a_jackpot_read()
    {
        var draws = new Planned();
        var (desk, at) = FrogDesk(draws, jackpot: 50_000_000);
        var frog = BanCaGame.FrogFishId(1);

        // Its entrance first: no hit counts.
        Assert.Null(desk.Decide(frog, Session, 1_000, at - 60_000 + 1_000, holdsLaser: false).Award);

        // No critical shot, no coin, the stage: the roar, the screen's plain fish within ×60.
        draws.Plan(Miss, Miss);
        var roar = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((BanCaAwardKind.FrogStage, 1, 60, 0), (roar.Award!.Kind, roar.Award.Ordinal, roar.Award.Multiplier!.Value, roar.Award.FromStage!.Value));
        Assert.NotEmpty(roar.Along);
        Assert.True(roar.Along.Sum(victim => victim.Multiplier) <= 60);
        Assert.All(roar.Along, victim => Assert.True(SpecialFish.Blastable(ThiemThu, victim.Kind)));

        // A coin: ×3 (the least) at any stage; then the next stage from the one the roar reached.
        draws.Plan(Miss, 0);
        var coin = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((BanCaAwardKind.Coin, 3), (coin.Award!.Kind, coin.Award.Multiplier!.Value));
        draws.Plan(Miss, Miss);
        var right = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((2, 1), (right.Award!.Ordinal, right.Award.FromStage!.Value));

        // A critical shot: the jackpot, from the stage it stands at; then the frog is gone for every hit.
        draws.Plan();
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.FrogCritical, 2), desk.Decide(frog, Session, 1_000, at, holdsLaser: false).Pop);
        Assert.Null(desk.Decide(frog, Session + 1, 1_000, at, holdsLaser: false).Pop);

        // No jackpot read: a critical draw pops nothing.
        var (unread, unreadAt) = FrogDesk(new Always(0), jackpot: null);
        Assert.Null(unread.Decide(frog, Session, 1_000, unreadAt, holdsLaser: false).Pop);
    }

    [Fact]
    public void A_free_bullet_catches_a_plain_fish_only_at_a_gun_multiplier()
    {
        var (desk, at) = FrogDesk(new Always(0), jackpot: 50_000_000);
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var plain = world.SwimmingAt(worldNow).First(spawn => SpecialFish.Blastable(ThiemThu, spawn.Kind));
        var caught = desk.DecideCannon(plain.FishId, Session, at);
        Assert.True(caught.Multiplier > 0);
        Assert.Equal(FrogCannon.Multipliers[0].Multiplier, caught.Boost);

        // The frog, and an id of a phase far ahead (the schedule is not drawn up to it), catch nothing.
        Assert.Equal(0, desk.DecideCannon(BanCaGame.FrogFishId(1), Session, at).Multiplier);
        Assert.Equal(0, desk.DecideCannon(long.MaxValue / 2, Session, at).Multiplier);
        Assert.Equal(0, desk.Decide((long)FishSchedule.FishIdsPerPhase * 1_000_000, Session, 1_000, at, holdsLaser: false).Multiplier);
        if (world.SwimmingAt(worldNow).FirstOrDefault(spawn => !SpecialFish.Blastable(ThiemThu, spawn.Kind)) is { } special)
        {
            Assert.Equal(0, desk.DecideCannon(special.FishId, Session, at).Multiplier);
        }
    }

    [Fact]
    public void A_frog_step_that_did_not_stand_is_undone_by_the_next_settled_read_never_by_a_read_a_step_overtook()
    {
        var draws = new Planned();
        var (desk, at) = FrogDesk(draws, jackpot: 50_000_000);
        var frog = BanCaGame.FrogFishId(1);

        // A stage decided: the desk's frog steps at once; a read while its batch is written says nothing lower.
        draws.Plan(Miss, Miss);
        var step = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((1, 0), (step.Award!.Ordinal, step.Award.FromStage!.Value));
        var during = desk.FrogReadStarts(at);
        desk.FrogRead(during, FrogAt(0), at);
        Assert.Equal(1, desk.FrogStageHeld);

        // Its batch did not stand (another seat's step came first): a read begun before that is not the truth — the next one is.
        var early = desk.FrogReadStarts(at);
        desk.BossesReleased(Session, FrogBatch(step));
        desk.FrogRead(early, FrogAt(0), at);
        Assert.Equal(1, desk.FrogStageHeld);
        desk.FrogRead(desk.FrogReadStarts(at), FrogAt(0), at);
        Assert.Equal(0, desk.FrogStageHeld);
        draws.Plan(Miss, Miss);
        var again = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((1, 0), (again.Award!.Ordinal, again.Award.FromStage!.Value));
        desk.BossesReleased(Session, FrogBatch(again));

        // A read begun with nothing written but merged after a step was decided: not the truth.
        var overtaken = desk.FrogReadStarts(at);
        draws.Plan(Miss, Miss);
        var late = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.Equal((2, 1), (late.Award!.Ordinal, late.Award.FromStage!.Value));
        desk.FrogRead(overtaken, FrogAt(0), at);
        Assert.Equal(2, desk.FrogStageHeld);
        desk.BossesReleased(Session, FrogBatch(late));

        // A pop decided whose batch wrote no pop (its order was gone, another stage came first): the frog is not gone for good.
        draws.Plan();
        var pop = desk.Decide(frog, Session, 1_000, at, holdsLaser: false);
        Assert.NotNull(pop.Pop);
        Assert.Null(desk.Decide(frog, Session + 1, 1_000, at, holdsLaser: false).Award);
        desk.BossesWritten(Session, FrogBatch(pop), new BanCaWritten(2, [], [], [], [], [], [], 0, 0, 0, 0));
        desk.FrogRead(desk.FrogReadStarts(at), FrogAt(1), at);
        Assert.Equal(1, desk.FrogStageHeld);
        draws.Plan(Miss, Miss);
        Assert.Equal(2, desk.Decide(frog, Session + 1, 1_000, at, holdsLaser: false).Award!.Ordinal);

        // A seat whose writer ended without its batch: its steps are released with it.
        draws.Plan(Miss, Miss);
        _ = desk.Decide(frog, Session + 2, 1_000, at, holdsLaser: false);
        desk.SeatWriterEnded(Session + 1);
        desk.SeatWriterEnded(Session + 2);
        desk.FrogRead(desk.FrogReadStarts(at), FrogAt(1), at);
        Assert.Equal(1, desk.FrogStageHeld);
    }

    [Fact]
    public void The_dragon_decides_one_pop_at_a_time_and_a_pop_that_did_not_stand_frees_the_next()
    {
        var (desk, dragon, at) = DragonDesk(new Always(0), jackpot: 50_000_000);
        var balls = Enumerable.Range(0, 6).Select(_ => desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false)).ToList();
        desk.BossesWritten(Session, BallsBatch(dragon, balls), Written(dragon, balls));
        var first = desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false);
        Assert.NotNull(first.Pop);

        // A second hit while the first pop is being written: no second pop (one a batch, one a visit).
        Assert.Null(desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false).Pop);

        // That pop's batch did not stand: the next hit may pop.
        desk.BossesReleased(Session, new BanCaBatch(Session, 1, 2, [], [new BanCaHit(7, dragon.FishId, FishKinds.Dragon, 0) { Pop = first.Pop }], []));
        Assert.NotNull(desk.Decide(dragon.FishId, Session, 1_000, at, holdsLaser: false).Pop);
    }

    [Fact]
    public void An_ordered_ball_drops_surely_at_the_bullets_return_and_a_lever_read_that_failed_forces_nothing()
    {
        // Draws that never drop a ball by themselves.
        var (desk, dragon, at) = DragonDesk(new Always(int.MaxValue), jackpot: 50_000_000, leversOn: true);
        desk.SeatsRead([new BanCaSeatRow(Session, 0, 77, "p", 10_000_000)], at);
        desk.UseLevers(new BanCaLevers(global::Games.BanCa.Rooms.Of(global::Games.BanCa.Rooms.Defaults, RoomKind.Dragon), 0, (5, 77)));
        var ball = desk.Decide(dragon.FishId, Session, 1_000_000, at, holdsLaser: false);
        Assert.Equal((BanCaAwardKind.Ball, 1, DragonBalls.SureChanceBasisPoints), (ball.Award!.Kind, ball.Award.Ordinal, ball.Award.ChanceBasisPoints!.Value));
        Assert.Equal(960_000, ball.Award.PayFor(1_000_000));

        // Not the ordered player's session: its own draw (none here).
        Assert.Null(desk.Decide(dragon.FishId, Session + 1, 1_000_000, at, holdsLaser: false).Award);

        // The levers forgotten (their read failed): the order forces nothing.
        desk.ForgetLevers();
        Assert.Null(desk.Decide(dragon.FishId, Session, 1_000_000, at, holdsLaser: false).Award);
    }

    /// <summary>
    /// A Hải Thần desk (2400) plays by its version's rules (BanCaRules.Of; docs/THIET-KE-BAN-CA.md §2.7): its world is drawn with them;
    /// at its room 3's seventh level (100 000) a dragon ball drops with 5% and pays 96% × 100 000 / 5% = 1 920 000; with its jackpot at
    /// its seed (5 000 000, V600) the seventh hit pops it with chance 96% × 100 000 / 5 000 000 = 1.92%, drawn to 2^-30: below
    /// ⌊0.0192 × 2^30⌋ = 20 615 843 it pops, at it not.
    /// </summary>
    [Fact]
    public void A_Hai_Than_desk_plays_by_its_versions_rules_its_balls_and_its_pop_at_its_top_level()
    {
        var draws = new Planned();
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaHaiThanWire(), Draws = draws, JackpotOf = (_, _) => 5_000_000 };
        var desk = new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.HaiThanGameId, RoomKind.Dragon, Seed, WorldStart, WorldStart, null), HaiThanRoom3, [], services, NullLoggerFactory.Instance, CancellationToken.None);
        Assert.Same(BanCaHaiThanRules.Rules, desk.Version);

        var world = BanCaHaiThanRules.Rules.WorldOf(Seed, RoomKind.Dragon);
        var dragon = world.Phase(0).Dragon!;
        var at = WorldStart.ToUnixTimeMilliseconds() + dragon.AtMs + 3_000;

        var balls = Enumerable.Range(0, 6).Select(_ => desk.Decide(dragon.FishId, Session, 100_000, at, holdsLaser: false)).ToList();
        Assert.All(balls, ball => Assert.Equal((BanCaAwardKind.Ball, 500, 1_920_000L), (ball.Award!.Kind, ball.Award.ChanceBasisPoints!.Value, ball.Award.PayFor(100_000))));
        desk.BossesWritten(Session, BallsBatch(dragon, balls), Written(dragon, balls));

        draws.Plan(20_615_843);
        Assert.Null(desk.Decide(dragon.FishId, Session, 100_000, at, holdsLaser: false).Pop);
        draws.Plan(20_615_842);
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null), desk.Decide(dragon.FishId, Session, 100_000, at, holdsLaser: false).Pop);
    }

    /// <summary>Hải Thần's room 3 as V600 writes it: seven levels, 96%.</summary>
    private static readonly RoomRules HaiThanRoom3 = new(RoomKind.Dragon, [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000], 9_600);

    private static BanCaFrogRows FrogAt(int stage) => new(new BanCaFrogRow(1, stage, null), [], null);

    private static BanCaBatch FrogBatch(BanCaDecision decision) =>
        new(Session, 1, 1, [], [new BanCaHit(1, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Award = decision.Award, Pop = decision.Pop }], []);

    /// <summary>A room-4 desk opened a minute before <c>At</c>: its first frog's entrance is over.</summary>
    private static (BanCaDesk Desk, long At) FrogDesk(IRandomSource draws, long? jackpot)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaThiemThuWire(), Draws = draws, JackpotOf = (_, _) => jackpot };
        var rules = global::Games.BanCa.Rooms.Of(global::Games.BanCa.Rooms.Defaults, RoomKind.Frog);
        var at = WorldStart.ToUnixTimeMilliseconds() + 90_000;
        var desk = new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.ThiemThuGameId, RoomKind.Frog, Seed, WorldStart, DateTimeOffset.FromUnixTimeMilliseconds(at - 60_000), null), rules, [], services, NullLoggerFactory.Instance, CancellationToken.None);
        return (desk, at);
    }

    /// <summary>Draws planned before each decision, each within its range, then always 0.</summary>
    private sealed class Planned : IRandomSource
    {
        private readonly Queue<int> _next = new();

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

    private static (BanCaDesk Desk, DragonVisit Dragon, long At) DragonDesk(IRandomSource draws, long? jackpot, bool leversOn = false)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Wire = new BanCaThiemThuWire(), Draws = draws, JackpotOf = (_, _) => jackpot, LeversOn = () => leversOn };
        var rules = global::Games.BanCa.Rooms.Of(global::Games.BanCa.Rooms.Defaults, RoomKind.Dragon);
        var desk = new BanCaDesk(new BanCaDeskRow(1, BanCaVersions.ThiemThuGameId, RoomKind.Dragon, Seed, WorldStart, WorldStart, null), rules, [], services, NullLoggerFactory.Instance, CancellationToken.None);
        var dragon = ThiemThu.WorldOf(Seed, RoomKind.Dragon).Phase(0).Dragon!;
        return (desk, dragon, WorldStart.ToUnixTimeMilliseconds() + dragon.AtMs + 3_000);
    }

    private static BanCaBatch BallsBatch(DragonVisit dragon, IReadOnlyList<BanCaDecision> balls) =>
        new(Session, 1, 1, [], [.. balls.Select((ball, index) => new BanCaHit(index + 1, dragon.FishId, FishKinds.Dragon, 0) { Award = ball.Award })], []);

    private static BanCaWritten Written(DragonVisit dragon, IReadOnlyList<BanCaDecision> balls) =>
        new(1, [], [], [], [], [], [], 0, 0, 0, 0)
        {
            Awards = [.. balls.Select((ball, index) => new BanCaAwarded(index + 1, dragon.FishId, ball.Award!, 1_000, ball.Award!.PayFor(1_000)))],
        };

    private sealed class Always(int draw) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => Math.Min(draw, exclusiveMax - 1);
    }

    /// <summary>Draws given in order, each within its range (<see cref="Miss"/>: the range's last).</summary>
    private sealed class Scripted(params int[] draws) : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveMax) => Math.Min(draws[_next++], exclusiveMax - 1);
    }
}
