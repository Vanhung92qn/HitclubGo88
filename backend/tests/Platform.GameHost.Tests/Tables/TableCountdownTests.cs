using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The second way a round starts (<see cref="StartPolicy.ReadyThenCountdown"/>; the p6-framework pack): the client's
/// family BaseBettingGame — Mậu Binh (607, 7 s), Liêng (708, 15 s). Every seat is invited (204) and its "ready" is a MARK,
/// the owner's too; two marks start a countdown (<c>{cmd: START_BETTING, T}</c>) that deals the ready seats somebody is
/// behind when it runs out, or at once at the owner's START (698); a countdown that can no longer deal ends, and every
/// page is told the table afresh — no frame takes a countdown back but a 202. And the narration a round of that family
/// needs at its deal: one word to every seat it did not deal (<see cref="Narration.Undealt"/>), in place of the frame's
/// snapshot.
/// </summary>
public sealed class TableCountdownTests
{
    private const long StartBetting = 607;

    private static readonly TimeSpan CountdownFor = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);
    private static readonly TablePolicy Policy = TablePolicy.Default;

    /// <summary>The low-card game, counting down as Mậu Binh does.</summary>
    private static LowCardPays Counting(ToyFaults? faults = null)
    {
        faults ??= new ToyFaults();
        faults.RulesAs = rules => rules with { Start = new StartPolicy.ReadyThenCountdown(StartBetting, CountdownFor) };
        return new LowCardPays(faults);
    }

    private static HoldRequest[] Holds(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!)];

    private static long[] Dealt(HoldRequest hold) => [.. hold.Seats.Select(seat => seat.PlayerId)];

    private static long Left(TestSeat seat) => (long)seat.Watch.Of(TableWire.Snapshot)[^1]["rmT"]!;

    [Fact]
    public async Task Every_seat_is_invited_its_ready_is_a_mark_and_the_countdown_deals_the_ready_seats_when_it_runs_out()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);

        // The owner's page reads the table, then the invitation — the one frame that shows a page its ready button.
        Assert.Equal([TableWire.Snapshot, TableWire.ReadyInvite], owner.Watch.Commands);

        // The owner's "ready" is a MARK, not a start: nothing is held, and one mark counts nothing down.
        await world.ReadyAsync(owner);
        Assert.Empty(Holds(world));
        Assert.Single(owner.Watch.Of(TableWire.Ready));
        Assert.Empty(owner.Watch.Of(StartBetting));

        // A newcomer reads the table (the owner's mark in its row and told again), then its invitation.
        var guest = await world.SitAsync(1002);
        Assert.Equal([TableWire.Snapshot, TableWire.Ready, TableWire.ReadyInvite], guest.Watch.Commands);
        Assert.True((bool)guest.Watch.Of(TableWire.Snapshot)[^1]["ps"]![0]!["r"]!);

        // Two marks: the countdown, to every page, in MILLISECONDS — and still no hold.
        await world.ReadyAsync(guest);
        Assert.Equal(7_000L, (long)Assert.Single(owner.Watch.Of(StartBetting))["T"]!);
        Assert.Equal(7_000L, (long)Assert.Single(guest.Watch.Of(StartBetting))["T"]!);
        Assert.Empty(Holds(world));

        await world.AdvanceAsync(CountdownFor - Instant);
        Assert.Empty(Holds(world));

        // It runs out: the ready seats are dealt, each its own card.
        await world.AdvanceAsync(Instant);
        Assert.Equal([1001L, 1002L], Dealt(Assert.Single(Holds(world))));
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task The_owners_start_deals_at_once_to_the_owner_and_the_ready_seats()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var idle = await world.SitAsync(1003);
        await world.ReadyAsync(guest);

        // One mark: nothing counts down. The owner presses START (its page shows it once another seat is ready).
        Assert.Empty(owner.Watch.Of(StartBetting));
        await world.SayAsync(owner, TableWire.StartNow);

        // The owner is in the round it starts, with the seat that was ready; the seat that was not watches.
        Assert.Equal([1001L, 1002L], Dealt(Assert.Single(Holds(world))));
        Assert.Empty(idle.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_start_from_a_seat_that_is_not_the_owner_is_dropped_and_the_owners_start_with_nobody_ready_is_refused()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await world.SayAsync(guest, TableWire.StartNow);
        Assert.Empty(Holds(world));
        Assert.Empty(guest.Errors);

        await world.SayAsync(owner, TableWire.StartNow);
        Assert.Empty(Holds(world));
        Assert.Equal([TableWords.NobodyReady], owner.Errors);

        // The guest says "ready" now: the countdown starts as at any waiting table — the refusal left nothing behind.
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Single(owner.Watch.Of(StartBetting));
    }

    [Fact]
    public async Task A_countdown_that_can_no_longer_deal_ends_every_page_is_told_the_table_afresh_and_nothing_is_dealt_at_its_old_deadline()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var idle = await world.SitAsync(1003);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Single(owner.Watch.Of(StartBetting));

        // One of the two marks leaves: one seat is ready, a round needs two.
        Assert.True((await world.LeaveAsync(guest)).Answer.Left);

        // No frame takes a countdown back but a snapshot: every page left reads one with no countdown on it, and the
        // seat that is not ready is invited again (its button went with the snapshot); the ready one is not.
        Assert.Equal(0L, Left(owner));
        Assert.Equal(0L, Left(idle));
        Assert.Single(owner.Watch.Of(TableWire.ReadyInvite));
        Assert.Equal(2, idle.Watch.Of(TableWire.ReadyInvite).Count);

        await world.AdvanceAsync(CountdownFor);
        Assert.Empty(Holds(world));
    }

    [Fact]
    public async Task A_seat_that_sits_down_while_a_countdown_runs_reads_what_is_left_of_it_and_is_dealt_if_it_says_ready_in_time()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromSeconds(3));

        var late = await world.SitAsync(1003);

        // Its page restarts the countdown from rmT (AloneBinhMessageManager.ts:103), then reads both marks and its invitation.
        Assert.Equal(4_000L, Left(late));
        Assert.Equal([TableWire.Snapshot, TableWire.Ready, TableWire.Ready, TableWire.ReadyInvite], late.Watch.Commands);

        // Its "ready" joins the countdown that runs: no second one.
        await world.ReadyAsync(late);
        Assert.Single(owner.Watch.Of(StartBetting));

        await world.AdvanceAsync(TimeSpan.FromSeconds(4));
        Assert.Equal([1001L, 1002L, 1003L], Dealt(Assert.Single(Holds(world))));
    }

    [Fact]
    public async Task The_end_of_a_result_phase_invites_every_seat_once_and_the_marks_count_down_to_the_next_round()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(CountdownFor);
        Assert.Single(Holds(world));

        var invited = new[] { owner, guest, viewer }.Select(seat => seat.Watch.Of(TableWire.ReadyInvite).Count).ToArray();

        // The round ends at its table clock; its result is shown; nobody is invited while it is.
        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        Assert.Equal(invited, new[] { owner, guest, viewer }.Select(seat => seat.Watch.Of(TableWire.ReadyInvite).Count));

        // The phase ends: ONE invitation each, the seats that played and the seat that watched alike.
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.Equal(invited.Select(count => count + 1), new[] { owner, guest, viewer }.Select(seat => seat.Watch.Of(TableWire.ReadyInvite).Count));

        // Their pages answer it: the countdown of the next round.
        await world.ReadyAsync(owner);
        await world.ReadyAsync(viewer);
        Assert.Equal(2, owner.Watch.Of(StartBetting).Count);
        await world.AdvanceAsync(CountdownFor);
        Assert.Equal([1001L, 1003L], Dealt(Holds(world)[^1]));
    }

    [Fact]
    public async Task An_owner_that_presses_nothing_keeps_its_table_where_a_countdown_deals()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        // Where an owner starts, fifteen seconds of an owner that could start and does not give its table away. Here
        // the countdown deals: the owner has nothing to be idle at.
        for (var look = 0; look < 4; look++)
        {
            await world.AdvanceAsync(Policy.PolicyTick);
        }

        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        Assert.True((bool)guest.Watch.Of(TableWire.Snapshot)[^1]["ps"]![0]!["C"]!);
    }

    [Fact]
    public async Task No_countdown_starts_while_the_host_reads_the_game_closed_and_one_starts_at_the_tables_next_look_once_it_is_open()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        world.GameSeenOpen = false;
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Empty(owner.Watch.Of(StartBetting));

        world.GameSeenOpen = true;
        await world.AdvanceAsync(Policy.PolicyTick);
        Assert.Single(owner.Watch.Of(StartBetting));
    }

    [Fact]
    public async Task A_countdown_that_runs_out_on_a_game_the_host_reads_closed_holds_nothing_and_the_ready_seats_read_why()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Single(owner.Watch.Of(StartBetting));

        world.GameSeenOpen = false;
        await world.AdvanceAsync(CountdownFor);

        Assert.Empty(Holds(world));
        Assert.Equal([TableWords.GameClosed], owner.Errors);
        Assert.Equal([TableWords.GameClosed], guest.Errors);
        Assert.Equal(0L, Left(owner));

        // Closed as the host reads it: nothing counts down again.
        await world.AdvanceAsync(Policy.PolicyTick);
        Assert.Single(owner.Watch.Of(StartBetting));
    }

    [Fact]
    public async Task A_countdown_that_runs_out_with_a_ready_seat_nobody_is_behind_any_more_deals_nothing_when_too_few_are_left()
    {
        await using var world = await TableWorld.CreateAsync(Counting(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        // Past the joins' own deadlines, and the countdown runs out ONE second after the table's next look at itself.
        await world.AdvanceAsync(TimeSpan.FromSeconds(6));
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromSeconds(6));
        Assert.Single(owner.Watch.Of(StartBetting));
        Assert.Empty(Holds(world));

        // Between that look and the end of the countdown the guest's page falls silent: the deal is the first to find it.
        guest.Watch.LastPingAgo = TimeSpan.FromSeconds(13);
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));

        // One seat is there: no round, and nobody pressed anything to be told why. The silent seat's mark goes, and
        // every page is told the table afresh: no countdown, no mark nobody is behind.
        Assert.Empty(Holds(world));
        Assert.Empty(owner.Errors);
        Assert.Equal(0L, Left(owner));
        Assert.False((bool)owner.Watch.Of(TableWire.Snapshot)[^1]["ps"]![1]!["r"]!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_round_that_speaks_to_the_seats_it_did_not_deal_speaks_to_them_in_place_of_the_frames_snapshot(bool speaksToThem)
    {
        var faults = new ToyFaults();
        if (speaksToThem)
        {
            faults.BeginAlso = () => [new Narration.Undealt(new ToyFrame(new JsonObject { ["cmd"] = 600, ["cs"] = new JsonArray() }))];
        }

        await using var world = await TableWorld.CreateAsync(new LowCardPays(faults), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var player = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.ReadyAsync(player);
        var before = viewer.Watch.Commands.Count;

        await world.ReadyAsync(owner);

        // The seat that was not dealt reads ONE frame of the deal: the round's own word to it, or else the frame's
        // snapshot of a round on. A seat of the deal never reads the word to the others.
        long[] told = speaksToThem ? [600L] : [TableWire.Snapshot];
        Assert.Equal(told, viewer.Watch.Commands.Skip(before));
        Assert.Empty(owner.Watch.Of(600));
        Assert.Empty(player.Watch.Of(600));
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public void A_table_that_counts_down_takes_the_owners_start_as_an_ordered_command_and_no_game_may_claim_it()
    {
        var counting = TableCommands.For(Counting()).Commands;
        Assert.Equal(QueueClass.Ordered, counting[TableWire.StartNow].Queue);
        Assert.Same(TableCommands.ReadyBudget, counting[TableWire.StartNow].Budget);

        // Where the owner starts with its "ready", 698 is no command of the table: the gateway drops it.
        Assert.False(TableCommands.For(new LowCardPays()).Commands.ContainsKey(TableWire.StartNow));

        Assert.Throws<InvalidOperationException>(() => TableCommands.For(new Claims698(new LowCardPays())));
    }

    [Theory]
    [InlineData(0, 7_000)]
    [InlineData(607, 0)]
    public async Task A_game_that_counts_down_with_no_frame_or_no_time_opens_no_table(long command, int milliseconds)
    {
        var faults = new ToyFaults { RulesAs = rules => rules with { Start = new StartPolicy.ReadyThenCountdown(command, TimeSpan.FromMilliseconds(milliseconds)) } };
        var error = await Assert.ThrowsAsync<ArgumentException>(() => TableWorld.CreateAsync(new LowCardPays(faults), stake: 100, seats: 4));
        Assert.Contains("countdown", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A game that claims the owner's START of a table that counts down as a command of its own.</summary>
    private sealed class Claims698(ITableGame game) : ITableGame
    {
        public int GameId => game.GameId;

        public TableRules Rules => game.Rules;

        public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(LowCardPays.Show, TableWire.StartNow);

        public long HoldFor(long stake, int dealt) => game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) => game.Deal(request, random);

        public JsonArray Snapshot(TableSnapshot table) => game.Snapshot(table);
    }
}
