using Games.BanCa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.BanCa;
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
    private const long Seed = 0x1993_0400;
    private const long Session = 7;
    private static readonly DateTimeOffset WorldStart = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    private static readonly FishSchedule World = new(Seed, WorldPlans.Core);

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
            Assert.Equal(0, desk.Decide(king.FishId, Session, at, holdsLaser: false).Multiplier);
        }

        var caught = desk.Decide(king.FishId, Session, at, holdsLaser: false);
        Assert.Equal((FishKinds.KingFish, SpecialFish.KingFirstPayout + 3, 0), (caught.Kind, caught.Multiplier, caught.GrantsLaser));
        Assert.Equal(soldiers.Skip(1), caught.Along.Select(victim => victim.FishId).Order());
        Assert.All(caught.Along, victim => Assert.Equal((SpecialFish.SoldierKind, 18), (victim.Kind, victim.Multiplier)));

        // The king and its soldiers are dying here now: another hit on one of them catches nothing.
        Assert.Equal(0, desk.Decide(soldiers[1], Session + 1, at, holdsLaser: false).Multiplier);
    }

    [Fact]
    public void The_bombs_blast_takes_plain_fish_on_the_screen_within_its_budget()
    {
        var (bomb, at) = First(FishKinds.BombFish);
        var desk = Desk(new Always(0));

        var caught = desk.Decide(bomb.FishId, Session, at, holdsLaser: false);

        Assert.Equal(SpecialFish.BombMultiplier, caught.Multiplier);
        Assert.NotEmpty(caught.Along);
        Assert.InRange(caught.Along.Sum(victim => victim.Multiplier), 1, SpecialFish.BombLeastBudget);
        Assert.Equal(caught.Along.Count, caught.Along.Select(victim => victim.FishId).Distinct().Count());
        var worldNow = at - WorldStart.ToUnixTimeMilliseconds();
        var phase = World.PhaseAt(worldNow);
        Assert.All(caught.Along, victim =>
        {
            Assert.True(SpecialFish.Blastable(victim.Kind));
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

        var granting = Desk(new Always(0)).Decide(squid.FishId, Session, at, holdsLaser: false);
        var holding = Desk(new Always(0)).Decide(squid.FishId, Session, at, holdsLaser: true);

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

        var caught = desk.Decide(leader.FishId, Session, at, holdsLaser: false);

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
        var plain = swimming.Where(spawn => FishKinds.Of(spawn.Kind).Role == FishRole.Fixed).Select(spawn => spawn.FishId).Take(6).ToList();
        Assert.True(plain.Count >= 3, "a full sea has plain fish");
        var desk = Desk(new Always(0));
        desk.Caught(plain[0], Session);

        // The squid itself, a dead fish, an id of no fish: none of them is the beam's.
        var victims = desk.Beam([squid.FishId, plain[0], 9_999_999, .. plain.Skip(1), plain[1]], SpecialFish.LaserBudget, Session, at);

        var expected = SpecialFish.Spend(SpecialFish.LaserBudget, plain.Skip(1).Select(id => (id, World.Find(id)!.Kind)), new Always(0));
        Assert.Equal(expected, victims);
        Assert.InRange(victims.Sum(victim => victim.Multiplier), 1, SpecialFish.LaserBudget);
        Assert.All(victims, victim => Assert.Equal(0, desk.Decide(victim.FishId, Session + 1, at, holdsLaser: false).Multiplier));
    }

    /// <summary>A draw that misses whatever the worth: the last of every range (the least worth is 2, so 9 999 ≥ 9 600 at least).</summary>
    private const int Miss = int.MaxValue;

    private static BanCaDesk Desk(IRandomSource draws)
    {
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, TimeProvider.System) { Draws = draws };
        return new BanCaDesk(new BanCaDeskRow(1, RoomKind.Normal, Seed, WorldStart, WorldStart, null), global::Games.BanCa.Rooms.Defaults[0], services, NullLoggerFactory.Instance, CancellationToken.None);
    }

    /// <summary>The first fish of <paramref name="kind"/> in the world, and a moment 3 s into its path (the host's clock, ms).</summary>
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
