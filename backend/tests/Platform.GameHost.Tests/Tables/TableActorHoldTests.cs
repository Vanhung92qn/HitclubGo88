using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The hold at the deal (docs/THIET-KE-P6.md §5.6, §5.10) and every outcome it can have (<see cref="MoneyOutcome{TDone, TRefusal}"/>):
/// awaited inside the table's turn, sent again unchanged while its outcome is not known, a card only after its COMMIT,
/// nobody debited by a refusal, and never a void after a hold that is not known to be applied.
/// </summary>
public sealed class TableActorHoldTests
{
    [Fact]
    public async Task A_seat_that_cannot_cover_the_hold_is_stood_up_with_its_words_nobody_is_debited_and_the_rest_are_dealt_under_a_new_round_id()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001, balance: 50_000);
        var poor = await world.SitAsync(1002, balance: 50_000);
        var third = await world.SitAsync(1003, balance: 50_000);
        await world.ReadyAsync(poor);
        await world.ReadyAsync(third);

        // It lost elsewhere since it sat down; the table still shows the old number — and decides nothing on it.
        world.Store.SetMain(1002, 150);
        world.Store.SetMain(1003, 49_000);
        await world.ReadyAsync(owner);

        var holds = world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
        Assert.Equal(2, holds.Count);
        Assert.Equal((200, 3), (holds[0].Hold, holds[0].Seats.Length));
        Assert.Equal((100, 2), (holds[1].Hold, holds[1].Seats.Length));
        Assert.NotEqual(holds[0].RoundId, holds[1].RoundId);
        Assert.Equal([holds[1].RoundId], world.Store.Rounds);
        Assert.Equal((150, 0), (world.Store.MainOf(1002), world.Store.StackOf(1002)));

        // The seat reads why in ONE leave frame; its row goes to the registry writer; the others read that it left.
        Assert.Equal(TableWords.CannotCoverNextRound, poor.LeaveWords);
        Assert.Empty(poor.Watch.Of(LowCardPays.Hand));
        Assert.Equal([new SeatKey(world.Table.TableId, 1, 1002)], world.Writes.SeatsEnded);
        Assert.Equal("1002", (string)third.Watch.Of(TableWire.SeatChange)[^1]["p"]!["uid"]!);
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Single(third.Watch.Of(LowCardPays.Hand));
        Assert.Equal(1, world.Meter.Sum("tables.hold.refused", "cannot cover"));

        // What the table shows of the other seats is what the hold that then SUCCEEDED read. (That the refusal's own read
        // refreshes it too is pinned where no hold follows: the next test.)
        var back = await world.RejoinAsync(third);
        Assert.Equal([50_000L, 49_000L], back.Watch.Of(TableWire.Snapshot).Single()["ms"]!.AsArray().Select(shown => (long)shown!));
    }

    [Fact]
    public async Task When_too_few_seats_are_left_after_a_refusal_the_table_waits_again_and_the_owner_reads_why()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var poor = await world.SitAsync(1002, balance: 99);
        await world.ReadyAsync(poor);

        // The owner won elsewhere since it sat down: the table still shows the old number.
        world.Store.SetMain(1001, 1_234_000);
        await world.ReadyAsync(owner);

        Assert.Equal(TableWords.CannotCoverNextRound, poor.LeaveWords);
        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.Empty(world.Store.Rounds);
        Assert.Equal((1_234_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
        Assert.False(world.Table.Glance.InPlay);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");

        // No hold followed the refusal, so only what the refusal's own lock read can have told the table the owner's new
        // balance: the error path refreshes what is shown too (CLAUDE.md rule 12).
        var back = await world.RejoinAsync(owner);
        Assert.Equal(1_234_000, (long)back.Watch.Of(TableWire.Snapshot).Single()["ps"]![0]!["m"]!);
    }

    [Fact]
    public async Task A_seat_with_table_money_stranded_by_a_fault_is_stood_up_an_error_is_written_and_the_rest_play()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var stranded = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(stranded);
        await world.ReadyAsync(third);
        world.Store.SetStack(1002, 100_000);

        await world.ReadyAsync(owner);

        Assert.Equal(TableWords.StrandedStack, stranded.LeaveWords);
        Assert.Equal(100_000, world.Store.StackOf(1002));
        Assert.Single(world.Store.Rounds);
        Assert.Single(third.Watch.Of(LowCardPays.Hand));
        Assert.Equal(1, world.Meter.Sum("tables.hold.refused", "stranded"));
        Assert.Contains(world.Log.Errors, line => line.Contains("player 1002", StringComparison.Ordinal) && line.Contains("stranded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_seat_whose_login_ended_is_stood_up_and_the_rest_play()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var kicked = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(kicked);
        await world.ReadyAsync(third);
        world.Store.EndLogin(kicked.Session.LoginId);

        await world.ReadyAsync(owner);

        Assert.Equal(TableWords.Busy, kicked.LeaveWords);
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Equal(1, world.Meter.Sum("tables.hold.refused", "login not live"));
    }

    [Fact]
    public async Task A_seat_of_memory_without_its_row_is_a_fault_of_the_table_which_closes_with_nothing_held_and_nothing_voided()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        await world.Store.EndSeatAsync(world.Store.OpenRowOf(new SeatKey(world.Table.TableId, 1, 1002))!.Value, TestContext.Current.CancellationToken);

        await world.ReadyAsync(owner);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.ClosedByFault, TableWords.ClosedByFault), (owner.LeaveWords, guest.LeaveWords));

        // No round was ever played at this table: the words speak of no result, and of no refund.
        Assert.DoesNotContain("Kết quả", owner.LeaveWords!, StringComparison.Ordinal);
        Assert.DoesNotContain("hoàn", owner.LeaveWords!, StringComparison.Ordinal);
        Assert.Empty(world.Store.Rounds);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Equal(1, world.Meter.Sum("tables.actor.faults"));
    }

    [Fact]
    public async Task While_the_games_switch_is_closed_the_owner_reads_so_the_table_keeps_waiting_and_deals_as_soon_as_it_is_open()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.SetSwitch(LowCardPays.Id, open: false);

        await world.ReadyAsync(owner);

        // "The game is closed" is an OUTCOME of the hold: read inside its transaction, not by the table.
        Assert.Equal([TableWords.GameClosed], owner.Errors);
        Assert.Empty(world.Store.Rounds);
        Assert.False(world.Table.Glance.Closed);
        Assert.Null(guest.LeaveWords);
        Assert.Equal(1, world.Meter.Sum("tables.hold.refused", "game closed"));

        // The owner's page HID its start button when it was pressed, and looks at it again only when a "ready" of
        // somebody else arrives (probe S11): after the words, the owner is told the ready marks again. Without them the
        // table could never start — nobody has a button left to press (review FC-1).
        Assert.Equal([TableWire.Error, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
        Assert.Equal("1002", (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.Single(guest.Watch.Of(TableWire.Ready));

        // Nobody has to say "ready" again: the button is back, and the owner presses it.
        world.Store.SetSwitch(LowCardPays.Id, open: true);
        await world.ReadyAsync(owner);
        Assert.Single(world.Store.Rounds);
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_hold_refused_because_the_table_is_not_open_under_the_hosts_epoch_tells_the_owner_busy_and_holds_nothing()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Fence();

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Empty(world.Store.Rounds);
        Assert.Equal(0, world.Store.StackOf(1001));
        Assert.Equal([TableWire.Error, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
    }

    [Theory]
    [InlineData(Scripted.Unavailable)]
    [InlineData(Scripted.UnknownNotApplied)]
    [InlineData(Scripted.UnknownApplied)]
    public async Task A_hold_whose_outcome_is_not_known_is_sent_again_unchanged_until_it_is_and_the_round_is_dealt_once(Scripted lost)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", lost, lost, lost);
        var total = world.Store.Total;

        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();

        // The table sleeps between the attempts — nothing of a deal is told meanwhile — and sends the SAME request again.
        await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
        Assert.False(turn.IsCompleted);
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.Equal(3, await world.ThroughPausesAsync(turn));

        var holds = world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
        Assert.Equal(4, holds.Count);
        Assert.All(holds, hold => Assert.Same(holds[0], hold));
        Assert.Equal([holds[0].RoundId], world.Store.Rounds);
        Assert.Equal((999_900, 100), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
        Assert.Equal(total, world.Store.Total);
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");
        Assert.Equal(3, world.Meter.Sum("tables.money.resends", "hold"));
    }

    [Theory]
    [InlineData(Scripted.Invalid, TableWords.ClosedByFault)]
    [InlineData(Scripted.Conflict, TableWords.RoundUnderReview)]
    [InlineData(Scripted.Throws, TableWords.RoundUnderReview)]
    [InlineData(Scripted.AppliedThenThrows, TableWords.RoundUnderReview)]
    public async Task A_hold_that_fails_closes_the_table_and_NO_void_follows_a_hold_that_is_not_known_to_be_applied(Scripted failure, string words)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", failure);

        await world.ReadyAsync(owner);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((words, words), (owner.LeaveWords, guest.LeaveWords));
        Assert.Single(world.Store.Calls, call => call.What == "hold");
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine" or "settle");
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.DoesNotContain("hoàn", owner.LeaveWords!, StringComparison.Ordinal);
        Assert.Equal(1, world.Meter.Sum("tables.actor.faults"));

        // The one case where a round IS live behind a hold nobody heard of: it stays "playing", with its table closed —
        // for the resolver of rounds in doubt to void after its grace (TableActorDoubtTests). Voiding here would be
        // compensating on a call that said nothing about its key.
        Assert.Equal(failure == Scripted.AppliedThenThrows ? CardRoundStatus.Playing : (CardRoundStatus?)null, world.Store.Rounds.Select(world.Store.StatusOf).SingleOrDefault());
    }

    [Fact]
    public async Task With_no_round_id_left_the_owner_reads_busy_and_nothing_is_sent_to_the_ledger()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2, withIds: false);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
        Assert.False(world.Table.Glance.InPlay);
        Assert.Equal([TableWire.Error, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
    }

    // ---- Before the hold is sent: a start that fails is the owner's command that failed, and the table waits (FM-4, FM-7, FM-8).

    [Fact]
    public async Task A_start_that_throws_before_its_hold_is_sent_fails_alone_the_owner_reads_busy_and_the_ready_marks_and_the_table_waits()
    {
        var faults = new ToyFaults { ParametersOf = () => new InvalidOperationException("boom") };
        await using var world = await TableWorld.CreateAsync(new LowCardPays(faults), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        await world.ReadyAsync(owner);

        // Nothing of this attempt reached the ledger: no hold, no round in doubt, no void, the table open and waiting.
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "hold" or "void");
        Assert.False(world.Table.Glance.Closed);
        Assert.False(world.Table.Glance.InPlay);
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Equal([TableWire.Error, TableWire.Ready], owner.Watch.Commands.TakeLast(2));
        Assert.Equal(1, world.Meter.Sum("tables.command.faults"));
        Assert.Equal(0, world.Meter.Sum("tables.rounds", "in doubt"));

        // The fault gone, the same press deals.
        faults.ParametersOf = null;
        await world.ReadyAsync(owner);
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(99L)]
    [InlineData(9_007_199_254_740_992L)]
    public async Task A_game_that_asks_for_a_hold_below_its_stake_or_beyond_what_a_frame_can_carry_starts_no_round(long hold)
    {
        var faults = new ToyFaults { HoldFor = (_, _) => hold };
        await using var world = await TableWorld.CreateAsync(new LowCardPays(faults), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        await world.ReadyAsync(owner);

        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.False(world.Table.Glance.Closed);
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));
    }

    // ---- The outcome of a hold becomes STATE before anything that can throw (FM-4).

    [Fact]
    public async Task A_meter_that_throws_right_after_a_hold_was_applied_does_not_leave_the_round_playing_behind_a_waiting_table()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        using var failing = world.FailingMeter("tables.hold.duration");

        await world.ReadyAsync(owner);

        // The hold IS applied and the table knows it: the fault closes the table and the round is voided, once.
        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002)));
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
    }

    // ---- What the ledger may not answer, and what the table does when it does (FM-7).

    [Fact]
    public async Task A_hold_answered_as_a_replay_on_its_FIRST_attempt_deals_no_card_the_id_was_used_before_and_the_round_is_in_doubt()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Scripted.AppliedAsAReplay);

        await world.ReadyAsync(owner);

        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "settle");
        Assert.Contains(world.Log.Errors, line => line.Contains("replayed", StringComparison.Ordinal) && line.Contains("ledger transaction", StringComparison.Ordinal));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "in doubt"));
    }

    [Fact]
    public async Task A_hold_replayed_after_a_resend_is_the_tables_own_and_is_dealt()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Scripted.UnknownApplied);
        world.Post(owner, TableWire.Ready);

        Assert.Equal(1, await world.ThroughPausesAsync(world.TurnAsync()));

        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.False(world.Table.Glance.Closed);
    }

    [Fact]
    public async Task A_refusal_for_seats_that_names_no_seat_is_a_fault_of_the_table_and_not_a_loop_that_burns_round_ids()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Enumerable.Repeat(Scripted.RefusedNamingNoSeat, 20).ToArray());

        await world.ReadyAsync(owner);

        Assert.Single(world.Store.Calls, call => call.What == "hold");
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.ClosedByFault, TableWords.ClosedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(world.Store.Rounds);
        Assert.Equal(1, world.Meter.Sum("tables.actor.faults"));
    }

    [Fact]
    public async Task The_pause_before_a_hold_is_sent_again_doubles_from_its_first_to_its_most()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Enumerable.Repeat(Scripted.Unavailable, 6).ToArray());
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();

        // 200 ms, 400, 800, 1,600, then 3,000 and 3,000: each pause ends exactly when it is over, not a millisecond before.
        var sent = 1;
        foreach (var pause in new[] { 200, 400, 800, 1_600, 3_000, 3_000 })
        {
            await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
            Assert.Equal(sent, world.Store.Calls.Count(call => call.What == "hold"));
            world.Time.Advance(TimeSpan.FromMilliseconds(pause - 1));
            await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
            Assert.Equal(sent, world.Store.Calls.Count(call => call.What == "hold"));
            world.Time.Advance(TimeSpan.FromMilliseconds(1));
            await StagedClock.InRealTimeAsync(() => world.Store.Calls.Count(call => call.What == "hold") == sent + 1, () => $"The hold was not sent again after a pause of {pause} ms.");
            sent++;
        }

        await turn;
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task While_the_hold_is_awaited_everything_else_waits_in_the_lanes_and_is_handled_after_it_the_tables_own_messages_first()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var watching = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();

        // In the phase "dealing" no move is valid; what arrives meanwhile is neither lost nor handled before the hold.
        world.Post(guest, LowCardPays.Show);
        world.Table.Post(new BindingDetached(watching.Binding));
        Assert.Equal(2, world.Table.Waiting);
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));

        world.Store.Gate.SetResult();
        await turn;

        // After the hold: the round was dealt, THEN the guest's command was taken by it.
        Assert.Equal([LowCardPays.Hand, LowCardPays.YouShowed], guest.Watch.Commands.TakeLast(2));
        Assert.Single(owner.Watch.Of(LowCardPays.Shown));
    }

    [Fact]
    public async Task When_the_host_ends_while_a_hold_waits_to_be_sent_again_the_table_stops_where_it_is_and_voids_nothing()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Enumerable.Repeat(Scripted.UnknownApplied, 50).ToArray());
        world.Post(owner, TableWire.Ready);
        using var hostEnds = new CancellationTokenSource();
        var loop = world.Table.RunAsync(hostEnds.Token);
        await world.Time.AsleepAsync(1);

        await hostEnds.CancelAsync();
        await loop;

        // The hold IS applied (its answer was lost): the round stays "playing" for the slot's next start-up to void.
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "settle");
        Assert.Null(owner.LeaveWords);
        Assert.Empty(world.Ended);
    }
}
