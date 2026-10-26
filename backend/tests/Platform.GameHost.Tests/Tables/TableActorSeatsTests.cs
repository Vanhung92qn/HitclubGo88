using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Seats, bindings, the owner, readiness and leaving (docs/THIET-KE-P6.md §5.8 the actor's side, §5.9–5.12): who owns a
/// table and when that may change, whose "ready" counts, what a socket that comes back reads, who may leave and whose
/// seat a leave touches.
/// </summary>
public sealed class TableActorSeatsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- V33: a seat with nobody behind it is never dealt in.

    [Fact]
    public async Task A_seat_whose_socket_dropped_after_it_said_ready_is_not_dealt_in_and_not_held_a_coin()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var gone = await world.SitAsync(1002);
        var stays = await world.SitAsync(1003);
        await world.ReadyAsync(gone);
        await world.ReadyAsync(stays);

        await world.DetachAsync(gone);

        // No frame turns ONE seat's ready mark off: the others read the table afresh — a snapshot in which the seat is not
        // ready, then "ready" for the seat that still is — so no screen shows "ready" for a seat nobody is behind.
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], stays.Watch.Commands.TakeLast(2));
        Assert.Equal([false, false, true], owner.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray().Select(row => (bool)row!["r"]!));
        Assert.Equal("1003", (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);

        await world.ReadyAsync(owner);

        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1001L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal((1_000_000, 0), (world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Single(stays.Watch.Of(LowCardPays.Hand));
        Assert.Empty(gone.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_game_renders_its_table_snapshot_with_its_own_state_number_and_fields()
    {
        // Sâm's tfbs, Mậu Binh's gS: the game builds the table 202 (ITableGame.Snapshot) with its own gS and extra fields.
        var faced = new LowCardPays(new ToyFaults
        {
            SnapshotAs = table => TableFrames.Snapshot(table, gameState: 7, extras: new JsonObject { ["tfbs"] = 10_000 }),
        });
        await using var world = await TableWorld.CreateAsync(faced, stake: 100, seats: 2);
        await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        var snapshot = guest.Watch.Of(TableWire.Snapshot)[^1];
        Assert.Equal(7L, (long)snapshot["gS"]!);
        Assert.Equal(10_000L, (long)snapshot["tfbs"]!);
        Assert.Equal(100L, (long)snapshot["b"]!);
    }

    [Fact]
    public async Task At_a_table_of_two_the_owner_reads_nobody_is_ready_once_the_ready_seat_has_no_socket_and_the_seat_comes_back_not_ready()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var gone = await world.SitAsync(1002);
        await world.ReadyAsync(gone);
        await world.DetachAsync(gone);

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");

        // It comes back: a snapshot, and no "ready" of its own to hear — the flag went with the socket that said it.
        var back = await world.RejoinAsync(gone);
        Assert.Equal([TableWire.Snapshot], back.Watch.Commands);
        Assert.False((bool)back.Watch.Of(TableWire.Snapshot).Single()["ps"]![1]!["r"]!);
        await world.ReadyAsync(back);
        await world.ReadyAsync(owner);
        Assert.Single(world.Store.Rounds);
    }

    // ---- Bindings: the newest socket wins, silently; a late "detached" never touches the binding that replaced it.

    [Fact]
    public async Task The_newest_socket_wins_the_seat_the_one_replaced_is_told_nothing_and_its_late_end_changes_nothing()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var first = await world.SitAsync(1002);
        var told = first.Watch.Frames.Count;

        var second = await world.RejoinAsync(first);

        Assert.True(first.Watch.Cancelled);
        Assert.False(first.Watch.Sealed);
        Assert.Equal(told, first.Watch.Frames.Count);
        Assert.NotSame(first.Binding, second.Binding);
        Assert.Equal((first.Binding.TableId, first.Binding.Seat, first.Binding.PlayerId), (second.Binding.TableId, second.Binding.Seat, second.Binding.PlayerId));

        // The gateway's "detached" for the OLD binding arrives after the new one was made: the new one stays bound.
        await world.DetachAsync(first);
        await world.ReadyAsync(second);
        Assert.Equal(["1002"], owner.Watch.Of(TableWire.Ready).Select(body => (string)body["uid"]!));

        // A room command through the old binding is nothing.
        await world.SayAsync(first, TableWire.Ready);
        Assert.Single(owner.Watch.Of(TableWire.Ready));
        Assert.Equal(1, world.Meter.Sum("tables.moves", "dropped: not bound"));
    }

    // ---- The owner.

    [Fact]
    public async Task When_the_owner_leaves_a_waiting_table_the_next_seat_with_a_socket_owns_it_and_every_seat_reads_203_then_a_snapshot_then_the_ready_marks()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(second);
        await world.ReadyAsync(third);
        var before = third.Watch.Frames.Count;

        Assert.True((await world.LeaveAsync(owner)).Answer.Left);

        // [S1] 200 (the seat is empty), 203 (the new owner), a NEW snapshot, then "ready" once for each seat that is.
        // The new owner is not "ready" any more: an owner starts.
        Assert.Equal([TableWire.SeatChange, TableWire.OwnerChange, TableWire.Snapshot, TableWire.Ready], third.Watch.Commands.Skip(before));
        Assert.Equal("1002", (string)third.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        var snapshot = third.Watch.Of(TableWire.Snapshot)[^1];
        Assert.Equal([("1002", true, false), ("1003", false, true)], snapshot["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (bool)row["C"]!, (bool)row["r"]!)));
        Assert.Equal("1003", (string)third.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.Equal([TableWire.SeatChange, TableWire.OwnerChange, TableWire.Snapshot, TableWire.Ready], second.Watch.Commands.TakeLast(4));

        // The new owner starts with the seat that is still ready.
        await world.ReadyAsync(second);
        Assert.Equal([1002L, 1003L], ((HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!).Seats.Select(seat => seat.PlayerId));
    }

    [Fact]
    public async Task An_owner_whose_socket_drops_at_a_waiting_table_passes_the_ownership_on_at_once()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await world.DetachAsync(owner);

        Assert.Equal("1002", (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        var back = await world.RejoinAsync(owner);
        Assert.Equal([false, true], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (bool)row!["C"]!));
        Assert.Empty(back.Watch.Of(TableWire.OwnerChange));
    }

    [Fact]
    public async Task An_owner_with_no_socket_stays_the_owner_while_nobody_else_has_one()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.DetachAsync(guest);
        await world.DetachAsync(owner);

        var back = await world.RejoinAsync(owner);

        Assert.Equal([true, false], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (bool)row!["C"]!));
        Assert.Empty(back.Watch.Of(TableWire.OwnerChange));
    }

    [Fact]
    public async Task The_owner_is_never_changed_while_a_round_is_played_or_shown_and_passes_on_when_the_result_phase_ends()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // The owner's socket drops in mid-round: a snapshot now would wipe the hand the other seat holds.
        await world.DetachAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.AdvanceAsync(TakeTurns.Turn);
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        }

        Assert.Single(guest.Watch.Of(TakeTurns.Result));
        await world.AdvanceAsync(TakeTurns.ResultPhase - TimeSpan.FromMilliseconds(1));
        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        Assert.Single(guest.Watch.Of(TableWire.Snapshot));

        // The phase ends: the absent owner — the machine played every turn it had — is taken away, and the ownership passes.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal("1002", (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal([TakeTurns.Result, TableWire.SeatChange, TableWire.OwnerChange, TableWire.Snapshot], guest.Watch.Commands.TakeLast(4));
        Assert.True((bool)guest.Watch.Of(TableWire.Snapshot)[^1]["ps"]![0]!["C"]!);
    }

    // ---- Leaving.

    [Fact]
    public async Task A_seat_of_a_running_round_may_not_leave_a_seat_that_watches_may_and_a_waiting_seat_is_freed_at_once()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var playing = await world.SitAsync(1002);
        var watching = await world.SitAsync(1003);
        await world.ReadyAsync(playing);
        await world.ReadyAsync(owner);

        // Dealt in: refused — the gateway answers with the one sentence the client knows — and the seat stays.
        var refused = await world.LeaveAsync(playing);
        Assert.Equal((true, false), (refused.Answered, refused.Answer.Left));
        Assert.Same(playing.Binding, playing.Watch.Named[0]);
        Assert.False(playing.Watch.Cancelled);
        Assert.Empty(world.Writes.SeatsEnded);

        // Watching: it leaves; its row goes to the registry writer and the others read that the place is empty.
        Assert.True((await world.LeaveAsync(watching)).Answer.Left);
        Assert.Equal([new SeatKey(world.Table.TableId, 2, 1003)], world.Writes.SeatsEnded);
        Assert.Equal(("1003", 2L), ((string)owner.Watch.Of(TableWire.SeatChange)[^1]["p"]!["uid"]!, (long)owner.Watch.Of(TableWire.SeatChange)[^1]["t"]!));
        Assert.True(watching.Watch.Cancelled);
        Assert.Null(watching.LeaveWords);
        Assert.Equal(2, world.Table.Glance.Free);
    }

    [Fact]
    public async Task A_leave_from_a_socket_that_was_replaced_does_not_touch_the_seat_and_one_from_no_socket_at_all_is_the_seats_own()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        await world.SitAsync(1001);
        var old = await world.SitAsync(1002);
        var current = await world.RejoinAsync(old);

        // The replaced tab asks to leave: its page goes back to the table list; the seat the other tab plays is untouched.
        Assert.True((await world.LeaveAsync(old, unbound: true)).Answer.Left);
        Assert.Equal(0, world.Table.Glance.Free);
        Assert.False(current.Watch.Cancelled);

        // The same from the replaced tab while it still CARRIES its old binding (the gateway has not seen the cancel
        // yet): a binding that is not the one holding the seat is no better than none (review FC-11).
        Assert.True((await world.LeaveAsync(old)).Answer.Left);
        Assert.Equal(0, world.Table.Glance.Free);
        Assert.False(current.Watch.Cancelled);
        Assert.Empty(world.Writes.RowsEnded);

        // Nobody holds the seat (the socket dropped): a leave of the player, from a socket bound to nothing, is the seat's own.
        await world.DetachAsync(current);
        Assert.True((await world.LeaveAsync(current, unbound: true)).Answer.Left);
        Assert.Equal(1, world.Table.Glance.Free);
        Assert.Equal([new SeatKey(world.Table.TableId, 1, 1002)], world.Writes.SeatsEnded);
    }

    [Fact]
    public async Task A_seat_a_game_lets_go_in_mid_round_keeps_its_place_and_its_row_until_the_round_has_settled()
    {
        // The toy lets a seat of its deal leave. Its hold is still in the round: nothing of the seat is given up before
        // the settlement, or the player's table stack would be found "stranded" at the next table it sits at.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var leaver = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(leaver);
        await world.ReadyAsync(third);
        await world.ReadyAsync(owner);

        Assert.True((await world.LeaveAsync(leaver)).Answer.Left);

        Assert.True(leaver.Watch.Cancelled);
        Assert.Empty(world.Writes.SeatsEnded);
        Assert.Equal(1, world.Table.Glance.Free);
        Assert.Equal(3, (await world.SitAsync(1005)).Place);
        Assert.DoesNotContain(owner.Watch.Of(TableWire.SeatChange), body => (long)body["t"]! == 2 && (string)body["p"]!["uid"]! == "1002");

        await world.AdvanceAsync(LowCardPays.TableClock);
        var settle = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal([0, 1, 2], settle.Seats.Select(seat => seat.Seat));
        Assert.Equal(0, world.Store.StackOf(1002));

        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.Contains(new SeatKey(world.Table.TableId, 1, 1002), world.Writes.SeatsEnded);
    }

    // ---- Reservations.

    [Fact]
    public async Task A_reservation_keeps_a_place_for_five_seconds_and_no_longer_and_a_confirmation_after_it_ran_out_is_declined()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        await world.SitAsync(1001);
        var reserve = new TableAsk<Reservation>();
        world.Table.TryPost(new Reserve(1002, reserve));
        await world.DrainAsync();
        var reservation = (await reserve.WithinAsync(TimeSpan.Zero, world.Time, Ct)).Answer!;
        Assert.Equal(1, reservation.Seat);
        Assert.Equal(0, world.Table.Glance.Free);
        Assert.True(world.Table.Glance.Holds(1002));

        // The table is full while the place is kept: a third join finds no place.
        Assert.Null(await world.TrySitAsync(1003));

        await world.AdvanceAsync(TablePolicy.Default.Reservation - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, world.Table.Glance.Free);
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, world.Table.Glance.Free);
        Assert.False(world.Table.Glance.Holds(1002));

        // The join's row was written too late: the table declines, and the join ends the row itself.
        var confirm = new TableAsk<RoomJoin.Joined>();
        world.Table.TryPost(new Confirm(reservation.Id, SeatRowId: 77, new(1002, 9, "u", "p"), new PlayerBalances(1002, 5, 1, 0, 0), new RecordingWatch(), confirm));
        await world.DrainAsync();
        var asked = await confirm.WithinAsync(TimeSpan.Zero, world.Time, Ct);
        Assert.Equal((false, false), (asked.Answered, asked.GaveUp));
        Assert.Equal(1, world.Table.Glance.Free);
    }

    [Fact]
    public async Task A_reservation_is_confirmed_by_the_player_it_was_made_for_and_by_nobody_else()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var reserve = new TableAsk<Reservation>();
        world.Table.TryPost(new Reserve(1002, reserve));
        await world.DrainAsync();
        var reservation = (await reserve.WithinAsync(TimeSpan.Zero, world.Time, Ct)).Answer!;
        var read = owner.Watch.Frames.Count;

        // The reservation is live, and the confirmation names it, with the session of ANOTHER player. (The rooms
        // cannot build such a message; the table does not rest on that: review FC-11.)
        var stranger = new RecordingWatch();
        var wrong = new TableAsk<RoomJoin.Joined>();
        world.Table.TryPost(new Confirm(reservation.Id, SeatRowId: 77, new(1003, 9, "u", "p"), new PlayerBalances(1003, 5, 1, 0, 0), stranger, wrong));
        await world.DrainAsync();
        var asked = await wrong.WithinAsync(TimeSpan.Zero, world.Time, Ct);

        // Declined: nobody sits, nobody is told, and the place is still kept for the player it was reserved for.
        Assert.Equal((false, false), (asked.Answered, asked.GaveUp));
        Assert.Empty(stranger.Frames);
        Assert.Equal(read, owner.Watch.Frames.Count);
        Assert.True(world.Table.Glance.Holds(1002));
        Assert.False(world.Table.Glance.Holds(1003));

        var right = new TableAsk<RoomJoin.Joined>();
        world.Table.TryPost(new Confirm(reservation.Id, SeatRowId: 78, new(1002, 10, "u", "p"), new PlayerBalances(1002, 5, 1, 0, 0), new RecordingWatch(), right));
        await world.DrainAsync();
        Assert.True((await right.WithinAsync(TimeSpan.Zero, world.Time, Ct)).Answered);
        Assert.True(world.Table.Glance.Keeps(78));
    }

    [Fact]
    public async Task A_table_closes_when_its_last_seat_leaves_and_when_the_only_reservation_of_a_new_one_lapses()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var only = await world.SitAsync(1001);
        Assert.True((await world.LeaveAsync(only)).Answer.Left);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.Equal((world.Table, false), world.Ended.Single());
        Assert.Equal(Delivery.Closed, world.Table.TryPost(new Reserve(1002, new TableAsk<Reservation>())));

        var fresh = world.Open();
        fresh.TryPost(new Reserve(1003, new TableAsk<Reservation>()));
        await world.DrainAsync();
        Assert.False(fresh.Glance.Closed);
        await world.AdvanceAsync(TablePolicy.Default.Reservation);
        Assert.True(fresh.Glance.Closed);
    }

    // ---- A seat that fell behind, what a seat shows, a seat that sits down in mid-round, the quiet.

    [Fact]
    public async Task A_seat_whose_watch_refuses_a_frame_is_unbound_at_once_and_nobody_else_misses_anything()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var behind = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(behind);

        // Its line is full: the gateway's watch takes no more and closes its socket. The table treats the seat as one
        // with no socket — "ready" is gone with it — and the others read every frame.
        behind.Watch.Refuses = true;
        await world.ReadyAsync(third);

        // The third seat's "ready", then the table afresh: the seat that fell behind is no longer shown as ready.
        Assert.Equal([TableWire.Ready, TableWire.Ready, TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.TakeLast(4));
        Assert.Equal([false, false, true], owner.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray().Select(row => (bool)row!["r"]!));
        Assert.Equal(1, world.Meter.Sum("tables.seat.behind"));
        await world.ReadyAsync(owner);
        Assert.Equal([1001L, 1003L], ((HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!).Seats.Select(seat => seat.PlayerId));
    }

    [Fact]
    public async Task What_a_seat_shows_follows_the_news_of_its_players_balance_when_the_news_is_newer_and_only_then()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 500_000);
        await world.SitAsync(1002);

        world.Table.TryPost(new BalanceSeen(new PlayerBalances(1001, Gold: 420_000, GoldSeq: 7, Safe: 0, SafeSeq: 0)));
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(1001, Gold: 999, GoldSeq: 3, Safe: 0, SafeSeq: 0)));
        await world.DrainAsync();

        var back = await world.RejoinAsync(owner);
        Assert.Equal(420_000, (long)back.Watch.Of(TableWire.Snapshot).Single()["ps"]![0]!["m"]!);
    }

    [Fact]
    public async Task Somebody_who_sits_down_in_mid_round_watches_it_no_command_of_theirs_reaches_the_game_and_they_wait_for_the_next_round_after_it()
    {
        var game = new TakeTurns();
        var reached = new List<int>();
        game.Faults.Handle = (seat, _) =>
        {
            reached.Add(seat);
            return null;
        };
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        var late = await world.SitAsync(1003);

        // [S3] The table's plain snapshot, "a round is on": no "resume", no card, nothing of the game.
        var snapshot = late.Watch.Of(TableWire.Snapshot).Single();
        Assert.Equal(3, (long)snapshot["gS"]!);
        Assert.Equal(["cmd", "b", "gS", "rmT", "aid", "Mu", "hpwd", "tfeg", "ps"], snapshot.Select(pair => pair.Key));
        Assert.Empty(game.Faults.Viewed);

        // What it sends is nothing to the round; what the round tells everybody reaches it too.
        await world.SayAsync(late, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        Assert.Empty(reached);
        Assert.Empty(late.Errors);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        Assert.Single(late.Watch.Of(TakeTurns.Took));
        Assert.Empty(late.Watch.Of(TakeTurns.Secret));

        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        Assert.Single(late.Watch.Of(TakeTurns.Result));
        Assert.Equal([0, 1, 0, 1], reached);

        // The result phase ends: the seat that watched reads a fresh waiting snapshot (and is not removed for a round it was not in).
        await world.AdvanceAsync(TakeTurns.ResultPhase);
        Assert.Equal([3L, 1L], late.Watch.Of(TableWire.Snapshot).Select(body => (long)body["gS"]!));
        Assert.Null(late.LeaveWords);
        Assert.Single(owner.Watch.Of(TableWire.Snapshot));
    }

    [Fact]
    public async Task A_turn_that_begins_in_the_quiet_after_a_seats_snapshot_is_longer_by_what_is_left_of_the_quiet_and_never_shorter()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // The guest switches tabs: its snapshot starts the quiet. 400 ms into it the owner moves: the guest's turn begins
        // while its page still holds every frame back.
        var back = await world.RejoinAsync(guest);
        var into = TimeSpan.FromMilliseconds(400);
        var left = TablePolicy.Default.SnapshotQuiet - into;
        Assert.True(left > TimeSpan.FromMilliseconds(1));
        await world.AdvanceAsync(into);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });

        // The game asked for 4 s: the machine moves after 4 s and what was left of the quiet — to the millisecond.
        await world.AdvanceAsync(TakeTurns.Turn + left - TimeSpan.FromMilliseconds(1));
        Assert.Single(back.Watch.Of(TakeTurns.Took));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, back.Watch.Of(TakeTurns.Took).Count);
        Assert.Equal(1, world.Meter.Sum("tables.machine.turns"));

        // The owner's next turn begins outside any quiet: exactly what the game asked for.
        await world.AdvanceAsync(TakeTurns.Turn - TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, back.Watch.Of(TakeTurns.Took).Count);
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(3, back.Watch.Of(TakeTurns.Took).Count);
    }

    [Fact]
    public async Task The_quiet_after_one_seats_snapshot_never_lengthens_the_turn_of_another_seat()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // The OWNER switches tabs: its snapshot starts ITS quiet. 400 ms into it the owner moves: the GUEST's turn
        // begins, and the guest's page holds nothing back: its bar started at once.
        var back = await world.RejoinAsync(owner);
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(400));
        await world.SayAsync(back, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        Assert.Single(guest.Watch.Of(TakeTurns.Took));

        // Exactly what the game asked for, to the millisecond: the 200 ms left of the owner's quiet are the owner's.
        await world.AdvanceAsync(TakeTurns.Turn - TimeSpan.FromMilliseconds(1));
        Assert.Single(guest.Watch.Of(TakeTurns.Took));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, guest.Watch.Of(TakeTurns.Took).Count);
        Assert.Equal(1, world.Meter.Sum("tables.machine.turns"));
    }

    [Fact]
    public async Task A_seat_that_comes_back_to_a_turn_the_table_made_longer_is_told_no_more_of_the_clock_than_the_round_asked_for()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // The guest's turn begins 400 ms into the quiet after its snapshot: the table runs it for 4 s and the 200 ms left.
        var back = await world.RejoinAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(400));
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });

        // It comes back once more, at once. 4.2 s are left on the TABLE's clock; the game is told a remainder of ITS
        // clock: the whole 4 s, never more. A game that draws a bar of 4 s is not handed 4.2 (review FC-6; for Tien
        // Len the frame of the snapshot clamps the same number again, at the bar the client draws).
        var again = await world.RejoinAsync(back);
        Assert.Equal(4_000, (long)again.Watch.Of(TableWire.Snapshot).Single()["left"]!);

        // With less left than the round asked for, it is told what is left.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1_200));
        var third = await world.RejoinAsync(again);
        Assert.Equal(3_000, (long)third.Watch.Of(TableWire.Snapshot).Single()["left"]!);

        // And the turn itself is not touched by any of it: the machine moves 4.2 s after the turn began.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(3_000 - 1));
        Assert.Equal(0, world.Meter.Sum("tables.machine.turns"));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, world.Meter.Sum("tables.machine.turns"));
    }

    [Fact]
    public async Task A_leave_frame_told_inside_the_quiet_after_a_snapshot_goes_through_the_seats_watch_and_waits_out_the_quiet_there()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();

        // The guest comes back; 100 ms later the operator closes the table. The table does not know a quiet is on: it
        // seals the seat through its watch like any other, and the watch, as seam 3 says of Seal, holds the last frame
        // behind the quiet. A leave frame that overtook it would throw the page to the main lobby with no words (probe S8-b2).
        var back = await world.RejoinAsync(guest);
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(100));
        world.Table.Post(new CloseRequested());
        await world.DrainAsync();

        Assert.Equal(TableWords.ClosedByOperator, back.LeaveWords);
        Assert.True(back.Watch.Sealed);
        Assert.DoesNotContain(back.Watch.Read, frame => (long)frame[0]! == TableWire.LeaveRoomResponse);
        Assert.Contains(owner.Watch.Read, frame => (long)frame[0]! == TableWire.LeaveRoomResponse);

        world.Time.Advance(TablePolicy.Default.SnapshotQuiet - TimeSpan.FromMilliseconds(100) - TimeSpan.FromMilliseconds(1));
        Assert.DoesNotContain(back.Watch.Read, frame => (long)frame[0]! == TableWire.LeaveRoomResponse);
        world.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Contains(back.Watch.Read, frame => (long)frame[0]! == TableWire.LeaveRoomResponse);
    }

    [Fact]
    public async Task A_seat_that_watches_a_round_may_say_ready_in_it_its_own_page_hears_it_at_once_and_everybody_else_when_the_result_phase_ends()
    {
        // Probe S3: the ready button of a seat that watches shows all through the round, and a tap sends the command.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var watching = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        var ownerRead = owner.Watch.Frames.Count;

        await world.ReadyAsync(watching);
        await world.ReadyAsync(watching);

        // Its own echo, each time (the mark on, the button gone); the seats in the round read nothing: an owner's start
        // button is only looked at when a "ready" arrives, and one that arrives in mid-round is never looked at again.
        Assert.Equal([TableWire.Ready, TableWire.Ready], watching.Watch.Commands.TakeLast(2));
        Assert.Equal(["1003", "1003"], watching.Watch.Of(TableWire.Ready).TakeLast(2).Select(body => (string)body["uid"]!));
        Assert.Equal(ownerRead, owner.Watch.Frames.Count);

        // A seat OF the round has no ready button: its "ready" in mid-round is nothing.
        await world.ReadyAsync(guest);
        Assert.Single(guest.Watch.Of(TableWire.Ready));

        await world.AdvanceAsync(LowCardPays.TableClock);
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));

        // The result phase is over: the seats of the round are told; the seat that watched reads the table afresh, its
        // own mark with it. And the owner starts a round the three of them are dealt in.
        Assert.Equal("1003", (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.Equal("1003", (string)guest.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], watching.Watch.Commands.TakeLast(2));
        Assert.True((bool)watching.Watch.Of(TableWire.Snapshot)[^1]["ps"]![2]!["r"]!);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Equal([1001L, 1002L, 1003L], ((HoldRequest)world.Store.Calls.Last(call => call.What == "hold").Request!).Seats.Select(seat => seat.PlayerId));
    }

    [Fact]
    public async Task A_seat_that_comes_back_on_a_new_socket_after_it_said_ready_gets_ONE_snapshot_and_the_others_read_the_table_afresh()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var first = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(first);
        await world.ReadyAsync(third);

        // A second tab takes the seat over: the "ready" of the first socket does not carry over to it.
        var second = await world.RejoinAsync(first);

        Assert.Equal([TableWire.Snapshot, TableWire.Ready], second.Watch.Commands);
        Assert.Equal("1003", (string)second.Watch.Of(TableWire.Ready).Single()["uid"]!);
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
        Assert.Equal([false, false, true], owner.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray().Select(row => (bool)row!["r"]!));
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], third.Watch.Commands.TakeLast(2));
    }

}
