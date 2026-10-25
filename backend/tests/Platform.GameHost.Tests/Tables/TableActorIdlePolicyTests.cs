using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The idle policy of a WAITING table (docs/THIET-KE-P6.md §5.10, the table "Chính sách vắng mặt và ngồi im"; check V18;
/// the owner's answer 6 and the lead's ruling of 2026-10-10): nobody who is not there keeps a table from playing.
/// <list type="bullet">
/// <item>a seat that LOST ITS SOCKET keeps its place 30 s, then goes — without a word: it has no socket to read one;</item>
/// <item>a seat found SILENT (bound, no ping: a hidden tab) loses its ready mark at once and goes 30 s later, with its own words;</item>
/// <item>a seat somebody is behind that does not say "ready" for 60 s while somebody waits goes, with its words;</item>
/// <item>an owner that could start and does not for 15 s gives the table to the next seat somebody is behind — never
/// while the frame itself would refuse the start;</item>
/// <item>one seat alone for 15 minutes: the table closes, with its words.</item>
/// </list>
/// In a round none of it runs: the machine plays for whoever is not there, and the round's end judges.
/// Every clock here is the test's: <see cref="TableWorld.AdvanceAsync"/> moves it and fires what came due.
/// </summary>
public sealed class TableActorIdlePolicyTests
{
    private static readonly TablePolicy Policy = TablePolicy.Default;
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);

    private static bool Seated(TableWorld world, TestSeat seat) => world.Table.Glance.Seated.Contains(seat.PlayerId);

    private static string[] LeftOf(TestSeat reader) =>
        [.. reader.Watch.Of(TableWire.SeatChange).Where(body => (long)body["t"]! == 2).Select(body => (string)body["p"]!["uid"]!)];

    private static (string Uid, bool Owner, bool Ready)[] LastSnapshot(TestSeat seat) =>
        [.. seat.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (bool)row["C"]!, (bool)row["r"]!))];

    // ---- A seat that lost its socket: thirty seconds.

    [Fact]
    public async Task A_seat_that_lost_its_socket_at_a_waiting_table_keeps_its_place_thirty_seconds_and_then_goes_without_a_word()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var gone = await world.SitAsync(1002);
        await world.DetachAsync(gone);
        var frames = gone.Watch.Frames.Count;

        await world.AdvanceAsync(Policy.AbsentSeatKept - Instant);
        Assert.True(Seated(world, gone));
        Assert.Empty(world.Writes.SeatsEnded);

        await world.AdvanceAsync(Instant);

        // The place is free, in memory and — handed to the writer — in the database; whoever is left is told.
        Assert.False(Seated(world, gone));
        Assert.Equal([new SeatKey(world.Table.TableId, gone.Place, 1002)], world.Writes.SeatsEnded);
        Assert.Equal([gone.Uid], LeftOf(owner));
        Assert.Equal(3, world.Table.Glance.Free);

        // It reads nothing: there is no socket, and no notice is written for it (the lead's ruling: a known "no words").
        Assert.Equal(frames, gone.Watch.Frames.Count);
        Assert.Empty(world.Store.Notices);
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat absent"));
    }

    [Fact]
    public async Task A_seat_that_comes_back_in_time_keeps_its_place_and_its_next_loss_is_counted_anew()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await world.DetachAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromSeconds(20));
        var back = await world.RejoinAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromSeconds(20));
        Assert.True(Seated(world, back));

        await world.DetachAsync(back);
        await world.AdvanceAsync(Policy.AbsentSeatKept - Instant);
        Assert.True(Seated(world, back));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, back));
    }

    [Fact]
    public async Task A_seat_of_a_round_that_lost_its_socket_is_played_for_to_the_rounds_end_and_goes_only_when_the_table_waits_again()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var absent = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(absent);
        await world.ReadyAsync(owner);

        // The guest makes one move of its own, then its socket is gone: the machine plays its other turn.
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        await world.SayAsync(absent, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        await world.DetachAsync(absent);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });

        // Longer than thirty seconds in all, and the seat is still of the round: nobody leaves a bill by going away.
        await world.AdvanceAsync(TakeTurns.Turn - Instant);
        await world.AdvanceAsync(TimeSpan.FromSeconds(40));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
        var settled = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal([0, 1], settled.Seats.Select(seat => seat.Seat));

        // Nor in the result phase: the pages are still showing the round, and a seat is taken away when it has ended.
        Assert.True(Seated(world, absent));
        Assert.Empty(LeftOf(owner));

        // The result phase over, the table waits again — and the seat, absent for longer than its thirty seconds, goes.
        await world.AdvanceAsync(TakeTurns.ResultPhase);
        Assert.False(Seated(world, absent));
        Assert.Null(absent.LeaveWords);
        Assert.Contains(absent.Uid, LeftOf(owner));
    }

    // ---- A seat found silent: its mark at once, its place thirty seconds later.

    [Fact]
    public async Task A_seat_found_silent_loses_its_mark_at_once_and_goes_thirty_seconds_later_with_words_of_its_own()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(hidden);

        // Its tab is hidden: it pings no more. Nothing tells the table — the table looks, on its own tick.
        hidden.Watch.LastPingAgo = Instant;
        var (ownerHad, hiddenHad, thirdHad) = (owner.Watch.Frames.Count, hidden.Watch.Frames.Count, third.Watch.Frames.Count);
        await world.AdvanceAsync(Policy.PolicyTick);

        // Found silent: its mark is gone, and every page is told afresh — what the owner sees is what a start deals.
        Assert.Equal([TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad));
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);
        Assert.Equal([TableWire.Snapshot], third.Watch.Commands.Skip(thirdHad));
        Assert.Equal([TableWire.Snapshot], hidden.Watch.Commands.Skip(hiddenHad));
        Assert.True(Seated(world, hidden));

        // Thirty seconds after it was found so — whoever else is at the table — it goes, and reads why when it looks again.
        await world.AdvanceAsync(Policy.SilentSeatKept - Instant);
        Assert.True(Seated(world, hidden));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, hidden));
        Assert.Equal(TableWords.Inactive, hidden.LeaveWords);
        Assert.Contains(hidden.Uid, LeftOf(owner));
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat silent"));
    }

    [Fact]
    public async Task A_silent_seat_whose_page_pings_again_in_time_keeps_its_place_and_must_say_ready_again()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        await world.ReadyAsync(hidden);
        hidden.Watch.LastPingAgo = Instant;
        await world.AdvanceAsync(Policy.PolicyTick);
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);

        hidden.Watch.Resume();
        await world.AdvanceAsync(TimeSpan.FromSeconds(45));

        Assert.True(Seated(world, hidden));
        Assert.Null(hidden.LeaveWords);
        await world.ReadyAsync(hidden);
        Assert.Equal(hidden.Uid, (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);

        // Hidden a second time, a minute after the first: its thirty seconds are counted from when it is found THIS time.
        hidden.Watch.LastPingAgo = Instant;
        await world.AdvanceAsync(Policy.PolicyTick);
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);
        await world.AdvanceAsync(Policy.SilentSeatKept - Instant);
        Assert.True(Seated(world, hidden));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, hidden));
        Assert.Equal(TableWords.Inactive, hidden.LeaveWords);
    }

    [Fact]
    public async Task One_seat_alone_that_hides_its_tab_is_found_by_the_tables_own_tick_and_its_table_closes()
    {
        // Nothing else would give this table a turn for a quarter of an hour: no frame, no message, no count that is due.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var alone = await world.SitAsync(1001);
        await world.AdvanceAsync(TimeSpan.FromSeconds(6));
        alone.Watch.LastPingAgo = Instant;

        await world.AdvanceAsync(Policy.PolicyTick);
        Assert.False(world.Table.Glance.Closed);
        await world.AdvanceAsync(Policy.SilentSeatKept);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(TableWords.Inactive, alone.LeaveWords);
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat silent"));
        Assert.Equal(0, world.Meter.Sum("tables.idle.policy", "table alone"));
    }

    [Fact]
    public async Task A_newcomer_at_a_table_of_hidden_tabs_owns_it_at_once_and_has_it_to_itself_when_their_thirty_seconds_are_over()
    {
        // The fourth state the frame's core left (review FC2-2): nobody is behind any seat, and somebody sits down.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        owner.Watch.LastPingAgo = Instant;
        guest.Watch.LastPingAgo = Instant;
        await world.AdvanceAsync(Policy.PolicyTick);

        var newcomer = await world.SitAsync(1003);
        Assert.Contains(LastSnapshot(newcomer), row => row.Uid == newcomer.Uid && row.Owner);

        await world.AdvanceAsync(Policy.SilentSeatKept);
        Assert.Equal([newcomer.PlayerId], world.Table.Glance.Seated);
        Assert.Equal((TableWords.Inactive, TableWords.Inactive), (owner.LeaveWords, guest.LeaveWords));
        Assert.Null(newcomer.LeaveWords);
        Assert.False(world.Table.Glance.Closed);
    }

    [Fact]
    public async Task A_table_of_hidden_tabs_empties_itself_and_closes()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        owner.Watch.LastPingAgo = Instant;
        guest.Watch.LastPingAgo = Instant;

        await world.AdvanceAsync(Policy.PolicyTick);
        await world.AdvanceAsync(Policy.SilentSeatKept);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.Inactive, TableWords.Inactive), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.Equal(0, world.Store.OpenSeats);
    }

    [Fact]
    public async Task In_a_round_nothing_of_it_runs_a_silent_seat_of_the_round_is_played_for_and_a_viewer_is_left_alone()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        guest.Watch.LastPingAgo = Instant;
        viewer.Watch.LastPingAgo = Instant;

        // Two turns of the clock, more than a minute and a half in all: the silent seat of the round is played for, the
        // silent seat that watches — not ready all this time — is not put out, and nobody is told anything of either.
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        await world.AdvanceAsync(TimeSpan.FromSeconds(50));

        // (The table has had a turn in the round, and has another, more than thirty seconds later: it looked at its
        // seats twice while the round was on, and did nothing about what it saw.)
        await world.AdvanceAsync(Policy.SilentSeatKept + Instant);
        Assert.True(world.Table.Glance.InPlay);
        Assert.True(Seated(world, guest) && Seated(world, viewer));
        Assert.Equal((null, null), (guest.LeaveWords, viewer.LeaveWords));
        Assert.Empty(LeftOf(owner));
        Assert.Equal(0, world.Meter.Sum("tables.idle.policy"));
    }

    // ---- Not ready: a minute.

    [Fact]
    public async Task A_seat_somebody_is_behind_that_does_not_say_ready_for_a_minute_while_somebody_waits_goes_with_its_words()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var idle = await world.SitAsync(1002);

        await world.AdvanceAsync(Policy.NotReadyKept - Instant);
        Assert.True(Seated(world, idle));
        await world.AdvanceAsync(Instant);

        Assert.False(Seated(world, idle));
        Assert.Equal(TableWords.NotReady, idle.LeaveWords);
        Assert.Equal([idle.Uid], LeftOf(owner));
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat not ready"));

        // The owner is never put out for not being "ready": an owner starts. It waits on, alone.
        await world.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.True(Seated(world, owner));
    }

    [Fact]
    public async Task The_minute_ends_when_the_seat_says_ready_and_begins_anew_when_its_mark_is_lost()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.AdvanceAsync(TimeSpan.FromSeconds(50));
        await world.ReadyAsync(guest);

        // Ready at fifty seconds: at sixty the guest stays. The owner does not start: at sixty-five the table is the
        // guest's own — and the seat that was the owner is the one that is "not ready" from then: it goes a minute
        // after THAT.
        await world.AdvanceAsync(TimeSpan.FromSeconds(10));
        Assert.True(Seated(world, guest));
        await world.AdvanceAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(guest.Uid, (string)owner.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        await world.AdvanceAsync(Policy.NotReadyKept - Instant);
        Assert.True(Seated(world, owner));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, owner));
        Assert.Equal(TableWords.NotReady, owner.LeaveWords);
        Assert.True(Seated(world, guest));
    }

    [Fact]
    public async Task A_seat_whose_mark_went_with_its_binding_has_a_whole_minute_again()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.AdvanceAsync(TimeSpan.FromSeconds(50));
        await world.ReadyAsync(guest);

        // Five seconds later the guest's page reloads: its mark was its old binding's. The minute it has to say "ready"
        // again begins THEN — not at the fifty seconds it had already sat here before it said so.
        await world.AdvanceAsync(TimeSpan.FromSeconds(5));
        var back = await world.RejoinAsync(guest);

        await world.AdvanceAsync(Policy.NotReadyKept - Instant);
        Assert.True(Seated(world, back));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, back));
        Assert.Equal(TableWords.NotReady, back.LeaveWords);
    }

    [Fact]
    public async Task A_seat_that_watched_a_round_has_a_whole_minute_again_when_the_table_waits()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var watching = await world.SitAsync(1003);

        // Fifty seconds without a "ready" from the third seat; then a round it only watches.
        await world.AdvanceAsync(TimeSpan.FromSeconds(50));
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Empty(watching.Watch.Of(LowCardPays.Hand));
        await world.AdvanceAsync(LowCardPays.TableClock);
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.False(world.Table.Glance.InPlay);

        // The table waits again: every count began anew at the deal. Nobody is put out for the minute before it.
        Assert.True(Seated(world, watching));
        await world.AdvanceAsync(Policy.NotReadyKept - Instant);
        Assert.True(Seated(world, watching) && Seated(world, guest));
        await world.AdvanceAsync(Instant);
        Assert.False(Seated(world, watching) || Seated(world, guest));
        Assert.True(Seated(world, owner));
    }

    // ---- The owner that could start and does not: fifteen seconds.

    [Fact]
    public async Task An_owner_that_does_not_start_within_fifteen_seconds_of_somebody_being_ready_gives_the_table_to_the_next_seat_somebody_is_behind()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var ready = await world.SitAsync(1003);
        hidden.Watch.LastPingAgo = Instant;
        await world.ReadyAsync(ready);
        var ownerHad = owner.Watch.Frames.Count;

        await world.AdvanceAsync(Policy.OwnerIdle - Instant);
        Assert.Empty(owner.Watch.Of(TableWire.OwnerChange));
        await world.AdvanceAsync(Instant);

        // The next seat by place is the hidden one: passed over. The new owner is not "ready": it starts.
        Assert.Equal(ready.Uid, (string)owner.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal([TableWire.OwnerChange, TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad).Take(2));
        Assert.Contains(LastSnapshot(ready), row => row.Uid == ready.Uid && row is { Owner: true, Ready: false });
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "owner idle"));

        // The seat that was the owner says ready as anybody; the new owner starts; both are dealt.
        await world.ReadyAsync(owner);
        await world.ReadyAsync(ready);
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Single(ready.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task The_table_goes_round_by_ascending_place_whoever_is_ready()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.SitAsync(1004);
        await world.ReadyAsync(third);

        // Nobody starts. The table goes to the NEXT place somebody is behind — ready or not — and then to the next:
        // the seat that was ready all along. An owner is not "ready", so there the round ends: nobody is left to wait for.
        await world.AdvanceAsync(Policy.OwnerIdle);
        await world.AdvanceAsync(Policy.OwnerIdle);
        await world.AdvanceAsync(Policy.OwnerIdle);

        Assert.Equal([second.Uid, third.Uid], owner.Watch.Of(TableWire.OwnerChange).Select(body => (string)body["uid"]!));
        Assert.Equal(2, world.Meter.Sum("tables.idle.policy", "owner idle"));
    }

    [Fact]
    public async Task The_fifteen_seconds_are_counted_from_the_owners_last_start_and_an_owner_that_keeps_pressing_keeps_the_table()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        // Ten seconds in, the owner starts — and the start is refused (the operator has just closed the game's switch;
        // the host has not read that yet): the table waits again.
        await world.AdvanceAsync(TimeSpan.FromSeconds(10));
        world.Store.SetSwitch(LowCardPays.Id, open: false);
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.GameClosed], owner.Errors);
        Assert.False(world.Table.Glance.InPlay);

        // Fourteen seconds after THAT press the owner still owns the table...
        await world.AdvanceAsync(TimeSpan.FromSeconds(14));
        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        world.Store.SetSwitch(LowCardPays.Id, open: true);

        // ...and one second later, not having pressed again, it does not.
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(guest.Uid, (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_the_frame_itself_would_refuse_a_start_an_owner_that_does_not_press_keeps_the_table(bool gameClosed)
    {
        // Either the host sees the game's switch closed, or the pool of round ids is empty (the database is away): a
        // start would be refused whoever pressed it. Passing the table round every fifteen seconds would tell
        // everybody a new owner and a new snapshot for nothing.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4, withIds: gameClosed);
        world.GameSeenOpen = !gameClosed;
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        await world.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        Assert.True(Seated(world, owner) && Seated(world, guest));

        // The frame serves again: from then the fifteen seconds are the owner's own.
        if (gameClosed)
        {
            world.GameSeenOpen = true;
        }
        else
        {
            await world.FillIdsAsync();
        }

        await world.AdvanceAsync(Policy.OwnerIdle + Policy.OwnerIdle);
        Assert.Equal(guest.Uid, (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    [Fact]
    public async Task A_silent_owner_whose_guests_have_all_said_ready_loses_the_table_by_the_tables_own_clock_and_a_round_is_dealt()
    {
        // The one state the frame's core left to this clock (review FC2-2): nobody alive has a button to press.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var first = await world.SitAsync(1002);
        var second = await world.SitAsync(1003);
        await world.ReadyAsync(first);
        await world.ReadyAsync(second);

        // (Past the deadlines the three joins left on the host's clock: a table takes a turn for each, and any turn
        // would do what only the table's own clock must be shown to do.)
        await world.AdvanceAsync(TimeSpan.FromSeconds(6));
        owner.Watch.LastPingAgo = Instant;

        await world.AdvanceAsync(Policy.OwnerIdle);

        // Nobody pressed anything: the table found its owner gone and gave itself to the next seat that is there.
        Assert.Equal(first.Uid, (string)first.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal([TableWire.OwnerChange, TableWire.Snapshot, TableWire.Ready], first.Watch.Commands.TakeLast(3));
        await world.ReadyAsync(first);
        Assert.Single(second.Watch.Of(LowCardPays.Hand));
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
    }

    // ---- One seat alone: a quarter of an hour.

    [Fact]
    public async Task One_seat_alone_for_a_quarter_of_an_hour_and_its_table_closes_with_its_words()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var alone = await world.SitAsync(1001);
        var frames = alone.Watch.Frames.Count;

        await world.AdvanceAsync(Policy.AloneKept - Instant);
        Assert.False(world.Table.Glance.Closed);

        // All that time the table looked at its seat every few seconds — and told it nothing.
        Assert.Equal(frames, alone.Watch.Frames.Count);

        await world.AdvanceAsync(Instant);
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(TableWords.ClosedAlone, alone.LeaveWords);
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "table alone"));
    }

    [Fact]
    public async Task Somebody_sitting_down_ends_the_quarter_of_an_hour_and_it_begins_anew_when_the_seat_is_alone_again()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        await world.AdvanceAsync(TimeSpan.FromMinutes(14));
        var guest = await world.SitAsync(1002);
        await world.AdvanceAsync(TimeSpan.FromSeconds(30));
        await world.LeaveAsync(guest);

        await world.AdvanceAsync(Policy.AloneKept - Instant);
        Assert.False(world.Table.Glance.Closed);
        await world.AdvanceAsync(Instant);
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(TableWords.ClosedAlone, owner.LeaveWords);
    }

    [Fact]
    public async Task A_table_does_not_close_for_being_alone_over_the_head_of_a_join_that_is_on_its_way()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var alone = await world.SitAsync(1001);
        await world.AdvanceAsync(Policy.AloneKept - TimeSpan.FromSeconds(2));

        // Two seconds before the quarter of an hour is over a join asks for a place: reserved, its row being written.
        var reserve = new TableAsk<Reservation>();
        Assert.Equal(Delivery.Taken, world.Table.TryPost(new Reserve(1002, reserve)));
        await world.DrainAsync();
        Assert.NotNull((await world.AnswerOfAsync(reserve)).Answer);

        await world.AdvanceAsync(TimeSpan.FromSeconds(2));
        Assert.False(world.Table.Glance.Closed);

        // The join never confirms; its reservation runs out three seconds later. From THEN the seat is alone again.
        await world.AdvanceAsync(Policy.Reservation - TimeSpan.FromSeconds(2));
        Assert.False(world.Table.Glance.Holds(1002));
        await world.AdvanceAsync(Policy.AloneKept - Instant);
        Assert.False(world.Table.Glance.Closed);
        await world.AdvanceAsync(Instant);
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(TableWords.ClosedAlone, alone.LeaveWords);
    }

    // ---- A host that retires closes its waiting tables: nothing of the policy is left to run (docs/THIET-KE-P6.md §5.16).

    [Fact]
    public async Task At_a_retiring_host_a_waiting_table_has_closed_before_any_clock_of_the_policy_could_pass_it_round()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        world.Table.Post(new Retire());
        await world.DrainAsync();
        await world.AdvanceAsync(TimeSpan.FromMinutes(2));

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.Upgraded, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        Assert.Equal(0, world.Meter.Sum("tables.idle.policy"));
    }
}
