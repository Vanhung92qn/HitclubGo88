using System.Text.Json.Nodes;
using Platform.GameHost.CardBots;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A round staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E; the owner 2026-10-29): the director's permit lets
/// the machines of a table no person sits at be dealt ONE round — used once, gone after its minute, gone when a person sits
/// down — and until a person sits there again they are dealt no other. A machine of that round may ask for its clock to be
/// held for a person: the turn then runs half an hour at most, a person who sits down gives it its full bar again, and the
/// table holds nothing for a person, for a seat that is not the asker's, for a round that is not staged, or twice.
/// </summary>
public sealed class TableStagedRoundTests
{
    private const long StartBetting = 607;

    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);
    private static readonly TablePolicy Policy = TablePolicy.Default;

    private static HoldRequest[] Holds(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!)];

    private static long[] Dealt(HoldRequest hold) => [.. hold.Seats.Select(seat => seat.PlayerId).Order()];

    private static async Task<bool> StageAsync(TableWorld world, TableActor? at = null)
    {
        var ask = new TableAsk<bool>();
        Assert.True((at ?? world.Table).Post(new StageRound(ask)));
        await world.DrainAsync();
        return (await world.AnswerOfAsync(ask)).Answer;
    }

    private static async Task<bool> HoldAsync(TableWorld world, TestSeat seat, long? playerId = null, int? place = null)
    {
        var ask = new TableAsk<bool>();
        Assert.True(world.Table.Post(new HoldRound(place ?? seat.Place, playerId ?? seat.PlayerId, ask)));
        await world.DrainAsync();
        return (await world.AnswerOfAsync(ask)).Answer;
    }

    // Every seat of the deal takes its turns in order, once each, until the round has ended: no machine moves for anybody.
    private static async Task PlayOutAsync(TableWorld world, params TestSeat[] order)
    {
        for (var turn = 0; turn < order.Length * TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(order[turn % order.Length], TakeTurns.Take, new JsonObject { ["n"] = 1 });
        }
    }

    /// <summary>The machines a round of TakeTurns played a turn for, by the clock — the frame's own machine moves.</summary>
    private static int MachineTurns(TakeTurns game) => game.Faults.Taken.Count(taken => taken.Machine);

    /// <summary>The low-card game, counting down as Mậu Binh does.</summary>
    private static LowCardPays Counting() => new(new ToyFaults { RulesAs = rules => rules with { Start = new StartPolicy.ReadyThenCountdown(StartBetting, TimeSpan.FromSeconds(7)) } });

    [Fact]
    public async Task A_permit_lets_the_machines_alone_be_dealt_one_round_and_the_next_takes_another_permit()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);

        // No permit: the owner's start deals nothing (§4.7).
        await world.ReadyAsync(owner);
        Assert.Empty(Holds(world));

        // The permit, which the machines can read: the owner's start deals the two machines, and spends it.
        Assert.False(world.Table.Glance.StagePermit);
        Assert.True(await StageAsync(world));
        Assert.True(world.Table.Glance.StagePermit);
        await world.ReadyAsync(owner);
        Assert.Equal([2001L, 2002], Dealt(Assert.Single(Holds(world))));
        Assert.False(world.Table.Glance.StagePermit);

        // Played out and shown: the permit is spent — no second round of machines alone on it.
        await PlayOutAsync(world, owner, guest);
        await world.AdvanceAsync(TakeTurns.ResultPhase);
        Assert.False(world.Table.Glance.InPlay);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Single(Holds(world));

        // Another permit, another round: a pool's one table plays now and then, at the director's pace (§4.9).
        Assert.True(await StageAsync(world));
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Equal(2, Holds(world).Length);

        // Where a person sits there is no permit; a person who left takes nothing away.
        await PlayOutAsync(world, owner, guest);
        await world.AdvanceAsync(TakeTurns.ResultPhase);
        var person = await world.SitAsync(1001);
        Assert.False(await StageAsync(world));
        Assert.True((await world.LeaveAsync(person)).Answer!.Left);
        Assert.True(await StageAsync(world));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_permit_runs_out_after_its_minute_and_a_person_who_sits_down_takes_it_back()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);

        Assert.True(await StageAsync(world));
        await world.AdvanceAsync(Policy.StagePermit);
        await world.ReadyAsync(owner);
        Assert.Empty(Holds(world));

        // A person sits down, not ready: the machines alone are not dealt — the permit went with the person's arrival.
        Assert.True(await StageAsync(world));
        var person = await world.SitAsync(1001);
        await world.ReadyAsync(owner);
        Assert.Empty(Holds(world));

        // The person ready: a round with the person in, as ever.
        await world.ReadyAsync(person);
        await world.ReadyAsync(owner);
        Assert.Equal([1001L, 2001, 2002], Dealt(Assert.Single(Holds(world))));
    }

    [Fact]
    public async Task No_permit_where_a_person_sits_for_a_lone_machine_or_at_a_table_with_no_place_left()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        await world.SitAsync(2001, machine: true);
        Assert.False(await StageAsync(world));

        // Two machines at a table of two: no place for a person to watch from.
        await world.SitAsync(2002, machine: true);
        Assert.False(await StageAsync(world));

        await using var other = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        await other.SitAsync(2003, machine: true);
        await other.SitAsync(1001);
        await other.SitAsync(2004, machine: true);
        Assert.False(await StageAsync(other));
    }

    [Fact]
    public async Task A_machine_of_a_staged_round_holds_its_clock_until_a_person_sits_down_who_gives_the_turn_a_full_bar()
    {
        var game = new TakeTurns();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);
        Assert.True(await StageAsync(world));
        await world.ReadyAsync(owner);
        await world.PastQuietAsync();

        // The owner's turn: its own move, then the guest's turn held.
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        Assert.True(await HoldAsync(world, guest));
        Assert.True(world.Table.Glance.Held);
        Assert.False(await HoldAsync(world, guest));

        // Twenty-nine minutes: the machine plays no turn.
        await world.AdvanceAsync(TimeSpan.FromMinutes(29));
        Assert.Equal(0, MachineTurns(game));
        Assert.True(world.Table.Glance.Held);

        // A person sits down and watches: the turn has its full bar from now — and the machine plays it once that runs out.
        await world.SitAsync(1001);
        Assert.False(world.Table.Glance.Held);
        await world.AdvanceAsync(TakeTurns.Turn - Instant);
        Assert.Equal(0, MachineTurns(game));
        await world.AdvanceAsync(Instant);
        Assert.Equal(1, MachineTurns(game));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_held_clock_runs_out_after_its_half_hour_and_the_turn_is_played_as_any_turn_whose_clock_ran_out()
    {
        var game = new TakeTurns();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);
        Assert.True(await StageAsync(world));
        await world.ReadyAsync(owner);
        await world.PastQuietAsync();
        Assert.True(await HoldAsync(world, owner));

        await world.AdvanceAsync(Policy.StagedHold - Instant);
        Assert.Equal(0, MachineTurns(game));
        await world.AdvanceAsync(Instant);
        Assert.Equal(1, MachineTurns(game));
        Assert.False(world.Table.Glance.Held);
    }

    [Fact]
    public async Task The_table_holds_nothing_for_a_round_a_person_is_dealt_in_for_a_seat_not_the_askers_nor_once_its_host_retires()
    {
        var game = new TakeTurns();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);
        Assert.Single(Holds(world));
        Assert.False(await HoldAsync(world, machine));

        // A staged round: another player's id, a place out of the table — none is held; nor once a person sat down to watch.
        await using var staged = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await staged.SitAsync(2003, machine: true);
        var guest = await staged.SitAsync(2004, machine: true);
        await staged.ReadyAsync(guest);
        Assert.True(await StageAsync(staged));
        await staged.ReadyAsync(owner);
        Assert.False(await HoldAsync(staged, owner, playerId: 2004));
        Assert.False(await HoldAsync(staged, owner, place: 9));
        await staged.SitAsync(1002);
        Assert.False(await HoldAsync(staged, owner));

        // Held, and then the host retires: the turn has its bar again, and the machine plays it when that runs out.
        await using var retiring = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var first = await retiring.SitAsync(2005, machine: true);
        var second = await retiring.SitAsync(2006, machine: true);
        await retiring.ReadyAsync(second);
        Assert.True(await StageAsync(retiring));
        await retiring.ReadyAsync(first);
        await retiring.PastQuietAsync();
        var before = MachineTurns(game);
        Assert.True(await HoldAsync(retiring, first));
        retiring.Table.Post(new Retire());
        await retiring.DrainAsync();
        Assert.False(retiring.Table.Glance.Held);
        await retiring.AdvanceAsync(TakeTurns.Turn);
        Assert.Equal(before + 1, MachineTurns(game));
    }

    [Fact]
    public async Task A_game_whose_switch_closes_holds_no_round_and_lets_a_held_one_play_on()
    {
        var game = new TakeTurns();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(2001, machine: true);
        var guest = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(guest);
        Assert.True(await StageAsync(world));
        await world.ReadyAsync(owner);
        await world.PastQuietAsync();

        // The switch closed as the host reads it: no hold.
        world.GameSeenOpen = false;
        Assert.False(await HoldAsync(world, owner));
        world.GameSeenOpen = true;
        Assert.True(await HoldAsync(world, owner));

        // Held, then closed: the table's next turn — here a permit asked of a table in play, refused — lets the round play on.
        world.GameSeenOpen = false;
        Assert.False(await StageAsync(world));
        Assert.False(world.Table.Glance.Held);
        await world.AdvanceAsync(TakeTurns.Turn);
        Assert.Equal(1, MachineTurns(game));
    }

    /// <summary>
    /// A staged round lives its turns to near its end, its hold, and its last turns: half an hour and some minutes by design.
    /// The reconciliation takes a round still playing after <see cref="LedgerReconciler.CardRoundOutlivesItsHostAfter"/> for a
    /// host that hangs — and advises a restart, which voids it (the lead's review of part E, L1). And the bots let a round go
    /// before the table would.
    /// </summary>
    [Fact]
    public void A_held_round_ends_long_before_the_reconciliation_takes_a_round_that_old_for_a_hanging_host()
    {
        Assert.True(CardBotSeat.HoldMost < Policy.StagedHold, $"The bots hold {CardBotSeat.HoldMost}, the table {Policy.StagedHold}: the machine would play the held turn.");
        Assert.True(
            Policy.StagedHold + TimeSpan.FromMinutes(30) <= LedgerReconciler.CardRoundOutlivesItsHostAfter,
            $"A round held {Policy.StagedHold}, with half an hour for its turns, may outlive {LedgerReconciler.CardRoundOutlivesItsHostAfter}: the reconciliation would report its host as hanging.");
    }

    /// <summary>
    /// The glance keeps saying a permit runs after its minute is up, until the next round or person clears it: what keeps bots
    /// from a start the table refuses, again and again, is the director's window ending first (the lead's review of aeaecb2).
    /// </summary>
    [Fact]
    public void The_directors_window_for_a_staged_start_ends_before_the_tables_permit()
    {
        Assert.True(
            CardBotDirector.StageWindow < Policy.StagePermit,
            $"The bots may start for {CardBotDirector.StageWindow}, the table permits {Policy.StagePermit}: past the permit the glance still says yes and the table refuses.");
    }

    [Fact]
    public async Task At_a_table_that_counts_down_a_permit_starts_the_countdown_of_machines_alone_and_it_deals_them()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var first = await world.SitAsync(2001, machine: true);
        var second = await world.SitAsync(2002, machine: true);
        await world.ReadyAsync(first);
        await world.ReadyAsync(second);
        await world.AdvanceAsync(TimeSpan.FromMinutes(1));
        Assert.Empty(first.Watch.Of(StartBetting));

        Assert.True(await StageAsync(world));
        Assert.Single(first.Watch.Of(StartBetting));
        await world.AdvanceAsync(TimeSpan.FromSeconds(7));
        Assert.Equal([2001L, 2002], Dealt(Assert.Single(Holds(world))));
    }
}
