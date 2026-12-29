using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The seats the platform's own bots take (<see cref="IMachineWatch"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.7; the owner
/// 2026-10-29: "hiển thị bao nhiêu thì bot ngồi chờ sẵn bấy nhiêu"): machines may sit at a table for as long as the director
/// keeps them there, waiting for a person — nobody waits for anybody where no person sits, so the idle policy takes none of
/// them away for it and closes no table for it — and machines alone are never dealt a round, whoever starts it and however
/// many marks a countdown would run on. Where a person sits, every rule is what it was.
/// </summary>
public sealed class TableMachineSeatTests
{
    private const long StartBetting = 607;

    private static readonly TimeSpan CountdownFor = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);
    private static readonly TablePolicy Policy = TablePolicy.Default;

    private static bool Seated(TableWorld world, TestSeat seat) => world.Table.Glance.Seated.Contains(seat.PlayerId);

    private static HoldRequest[] Holds(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!)];

    private static long[] Dealt(HoldRequest hold) => [.. hold.Seats.Select(seat => seat.PlayerId).Order()];

    private static double Policed(TableWorld world, string rule) => world.Meter.Sum("tables.idle.policy", rule);

    /// <summary>The low-card game, counting down as Mậu Binh does.</summary>
    private static LowCardPays Counting() => new(new ToyFaults { RulesAs = rules => rules with { Start = new StartPolicy.ReadyThenCountdown(StartBetting, CountdownFor) } });

    [Fact]
    public async Task Machines_alone_are_dealt_no_round_whoever_starts_it_and_a_person_who_sits_down_is_dealt_with_them()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);

        // The owner's start — its "ready", where an owner starts — with a ready guest: nothing is held, nothing dealt.
        await world.ReadyAsync(owner);
        Assert.Empty(Holds(world));
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));
        Assert.Equal([TableWords.NobodyReady], owner.Errors);

        // A person sits down and says ready: the owner's start deals all three, the machines with the person.
        var person = await world.SitAsync(1001);
        await world.ReadyAsync(person);
        await world.ReadyAsync(owner);
        Assert.Equal([1001L, 2001, 2002], Dealt(Assert.Single(Holds(world))));
        Assert.Single(person.Watch.Of(LowCardPays.Hand));
    }

    /// <summary>
    /// What a machine that talks is told of a round (<see cref="IMachineWatch.SeeRound"/>; docs/THIET-KE-BOT-GAME-BAI.md §13): who was dealt in,
    /// once the deal was told, and each seat's net as the settlement wrote it, once the result was — with how long the pages show it. Nothing
    /// before the page's own frame said so, and nothing twice.
    /// </summary>
    [Fact]
    public async Task A_machine_is_told_who_a_round_dealt_and_what_each_won_once_the_pages_were_and_no_sooner()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        var watcher = await world.SitAsync(2002, machine: true);
        var told = machine.Machine!.Rounds;
        Assert.Empty(told);

        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);
        var round = Assert.Single(world.Store.Rounds);
        var (dealt, framesAtDeal) = Assert.Single(told);
        Assert.Equal((round, (TimeSpan?)null), (dealt.RoundId, dealt.ShownFor));
        Assert.Equal([new TableSeatSeen(1001, 0), new TableSeatSeen(2001, 0)], dealt.Seats.OrderBy(seat => seat.PlayerId));
        Assert.Contains(LowCardPays.Hand, machine.Watch.Commands.Take(framesAtDeal));

        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Equal(2, told.Count);
        var (over, framesAtEnd) = told[1];
        Assert.Equal((round, (TimeSpan?)LowCardPays.ResultPhaseOf(1)), (over.RoundId, over.ShownFor));
        Assert.Contains(LowCardPays.Result, machine.Watch.Commands.Take(framesAtEnd));
        Assert.DoesNotContain(LowCardPays.Result, machine.Watch.Commands.Take(framesAtDeal));
        var nets = over.Seats.ToDictionary(seat => seat.PlayerId, seat => seat.Net);
        Assert.Equal([1001L, 2001], nets.Keys.Order());
        Assert.Equal(new[] { -100L, 100 }, nets.Values.Order());

        // A machine that only watched the round is told of it as everybody at the table is.
        Assert.Equal(told.Select(seen => seen.Seen.RoundId), watcher.Machine!.Rounds.Select(seen => seen.Seen.RoundId));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task Where_only_machines_sit_nobody_is_taken_away_for_waiting_and_their_table_stays_open()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var idle = await world.SitAsync(2002, machine: true);
        var ready = await world.SitAsync(2003, machine: true);
        await world.ReadyAsync(ready);

        // An hour: no minute for the seat that never says ready, no fifteen seconds for the owner that never starts.
        await world.AdvanceAsync(TimeSpan.FromHours(1));
        Assert.All(new[] { owner, idle, ready }, seat => Assert.True(Seated(world, seat), $"Machine {seat.PlayerId} was taken away."));
        Assert.Empty(owner.Watch.Of(TableWire.OwnerChange));
        Assert.Equal(0, Policed(world, "seat not ready") + Policed(world, "owner idle"));

        // One machine alone keeps its table — no quarter of an hour where no person sits.
        Assert.True((await world.LeaveAsync(idle)).Answer!.Left);
        Assert.True((await world.LeaveAsync(ready)).Answer!.Left);
        await world.AdvanceAsync(TimeSpan.FromHours(1));
        Assert.True(Seated(world, owner));
        Assert.False(world.Table.Glance.Closed);
        Assert.Equal(0, Policed(world, "table alone"));
        Assert.Empty(Holds(world));
    }

    [Fact]
    public async Task Where_a_person_sits_the_rules_count_for_the_machines_as_for_anybody()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var person = await world.SitAsync(1001);
        var idle = await world.SitAsync(2001, machine: true);

        // The person owns the table and waits: the machine that does not say ready goes after its minute, with its words.
        await world.AdvanceAsync(Policy.NotReadyKept - Instant);
        Assert.True(Seated(world, idle));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, idle));
        Assert.Equal(TableWords.NotReady, idle.LeaveWords);
        Assert.Equal(1, Policed(world, "seat not ready"));

        // A machine owner that does not start within fifteen seconds of the person's "ready" gives the table to the person.
        await using var other = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var machineOwner = await other.SitAsync(2002, machine: true);
        var guest = await other.SitAsync(1002);
        await other.ReadyAsync(guest);
        await other.AdvanceAsync(Policy.OwnerIdle);
        Assert.Equal(guest.Uid, (string)machineOwner.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    [Fact]
    public async Task Machines_ready_alone_count_nothing_down_and_a_persons_mark_starts_the_countdown_that_deals_them_all()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var first = await world.SitAsync(2001, machine: true);
        var second = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(first);
        await world.ReadyAsync(second);

        // Two marks of machines: no countdown — none is told, none runs out.
        await world.AdvanceAsync(TimeSpan.FromMinutes(1));
        Assert.Empty(first.Watch.Of(StartBetting));
        Assert.Empty(Holds(world));

        // A person's mark starts it; the person leaving before it runs out ends it, and the machines are dealt nothing.
        var person = await world.SitAsync(1001);
        await world.ReadyAsync(person);
        Assert.Single(first.Watch.Of(StartBetting));
        Assert.True((await world.LeaveAsync(person)).Answer!.Left);
        await world.AdvanceAsync(CountdownFor + Instant);
        Assert.Empty(Holds(world));

        // A person whose mark stands: the countdown runs out and deals the person with both machines.
        var another = await world.SitAsync(1002);
        await world.ReadyAsync(another);
        await world.AdvanceAsync(CountdownFor + Instant);
        Assert.Equal([1002L, 2001, 2002], Dealt(Assert.Single(Holds(world))));
    }
}
