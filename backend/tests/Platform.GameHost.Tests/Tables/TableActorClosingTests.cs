using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// How a table ends, and the SIX things that end a round without a result (docs/THIET-KE-P6.md §5.2): each test names who
/// can cause it. None of them is a player: what a player can send is fuzzed in <see cref="TableActorTotalityTests"/>. The
/// words a seat reads are chosen by what really became of its round — "refunded" only where a void committed.
/// </summary>
public sealed class TableActorClosingTests
{
    /// <summary>A round of the turn game in progress at a table of four: two seats play, one watches.</summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest, TestSeat Viewer)> InMidRoundAsync(ToyFaults? faults = null)
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        return (world, owner, guest, viewer);
    }

    /// <param name="words">What the seats OF THE ROUND read: the round's refund.</param>
    /// <param name="viewerWords">What a seat that only watched reads: that the table closed — nothing of it was held, so nothing was "refunded".</param>
    private static void AssertVoided(TableWorld world, VoidReason reason, string words, string viewerWords, params TestSeat[] seats)
    {
        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, reason), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "settle" or "quarantine");
        Assert.All(seats.Take(2), seat => Assert.Equal(words, seat.LeaveWords));
        Assert.All(seats.Skip(2), seat => Assert.Equal(viewerWords, seat.LeaveWords));
        Assert.All(seats.Skip(2), seat => Assert.DoesNotContain("hoàn", seat.LeaveWords!, StringComparison.Ordinal));
        Assert.All(seats, seat => Assert.Equal((1_000_000, 0), (world.Store.MainOf(seat.PlayerId), world.Store.StackOf(seat.PlayerId))));
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(seats.Length, world.Writes.SeatsEnded.Count);
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.Equal((world.Table, false), world.Ended.Single());
    }

    // 1 — the host dies. Who: the infrastructure (kill -9, OOM, a reboot), an operator, a bug that kills the process.

    [Fact]
    public async Task One_the_host_dies_and_the_table_does_nothing_more_its_round_is_left_for_the_slots_next_start_to_void()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        using var hostDies = new CancellationTokenSource();
        var loop = world.Table.RunAsync(hostDies.Token);

        await hostDies.CancelAsync();
        await loop;

        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "settle" or "quarantine");
        Assert.Equal((null, null), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(world.Writes.SeatsEnded);
        Assert.Empty(world.Ended);
        Assert.Equal(300, world.Store.StackOf(1001));
    }

    // 2 — the limit of a retiring host. Who: an operator (a deploy, "retire now").

    [Fact]
    public async Task Two_at_a_retiring_hosts_limit_a_round_still_running_is_voided_with_reason_2_and_its_seats_read_refunded_for_the_upgrade()
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await using var _ = world;

        // Retiring alone does not touch a round in progress.
        world.Table.Post(new Retire());
        await world.DrainAsync();
        Assert.False(world.Table.Glance.Closed);
        Assert.False(world.Table.Glance.TakesSeats);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");

        world.Table.Post(new RetireLimit());
        await world.DrainAsync();

        AssertVoided(world, VoidReason.RetireLimit, TableWords.RoundVoidedForUpgrade, TableWords.Upgraded, owner, guest, viewer);
    }

    [Fact]
    public async Task A_retiring_host_closes_a_waiting_table_at_once_and_a_table_in_play_when_its_result_phase_ends_no_round_lost()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var waiting = world.Open();
        var alone = await world.SitAsync(1003, at: waiting);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        world.Table.Post(new Retire());
        waiting.Post(new Retire());
        await world.DrainAsync();

        Assert.True(waiting.Glance.Closed);
        Assert.Equal(TableWords.Upgraded, alone.LeaveWords);
        Assert.False(world.Table.Glance.Closed);

        // The round in progress plays to its end and is settled; a join is refused meanwhile; then the table closes.
        Assert.Null(await world.TrySitAsync(1004));
        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        Assert.Null(owner.LeaveWords);
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.Upgraded, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");
    }

    // 3 — a fault of the table. Who: only a bug of the code on a path no player's input reaches.

    [Fact]
    public async Task Three_a_fault_in_a_rounds_clock_closes_THAT_table_voids_its_round_once_with_reason_3_and_every_other_table_plays_on()
    {
        var faults = new ToyFaults();
        var (world, owner, guest, viewer) = await InMidRoundAsync(faults);
        await using var _ = world;

        // Another table of the same host, in mid-round too.
        var other = world.Open();
        var a = await world.SitAsync(2001, at: other);
        var b = await world.SitAsync(2002, at: other);
        await world.PastQuietAsync();
        await world.SayAsync(b, TableWire.Ready, at: other);
        await world.SayAsync(a, TableWire.Ready, at: other);
        await world.SayAsync(a, TakeTurns.Take, new JsonObject { ["n"] = 3 }, at: other);
        Assert.Equal(2, world.Store.Rounds.Count);

        // The first table's clock runs out and the game's rules throw there — once: the other table's clock is fine.
        var thrown = 0;
        faults.Elapsed = () => thrown++ == 0 ? new InvalidOperationException("card 3 of spades in hand") : null;
        await world.AdvanceAsync(TakeTurns.Turn);

        var broken = world.Store.Rounds[0];
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(broken), world.Store.VoidReasonOf(broken)));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));

        // The seat that only watched reads that the table closed: nothing of it was held, so nothing of it was "refunded".
        Assert.Equal(TableWords.ClosedByFault, viewer.LeaveWords);
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((1_000_000, 0), (world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal(1, world.Meter.Sum("tables.actor.faults"));
        var error = Assert.Single(world.Log.Errors);
        Assert.DoesNotContain("spades", error, StringComparison.Ordinal);

        // The other table: its clock came due in the same instant, the machine moved, and its round goes on to its end.
        Assert.False(other.Glance.Closed);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds[1]));
        Assert.Equal(2, a.Watch.Of(TakeTurns.Took).Count);
        await world.SayAsync(a, TakeTurns.Take, new JsonObject { ["n"] = 3 }, at: other);
        await world.SayAsync(b, TakeTurns.Take, new JsonObject { ["n"] = 1 }, at: other);
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds[1]));
        Assert.Null(a.LeaveWords);
    }

    [Fact]
    public async Task A_fault_in_the_deal_after_the_hold_has_committed_voids_the_round_nobody_has_seen_a_card_of()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(new ToyFaults { Begin = () => new InvalidOperationException("boom") }), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        await world.ReadyAsync(owner);

        AssertVoided(world, VoidReason.TableFault, TableWords.RoundVoidedByFault, TableWords.ClosedByFault, owner, guest);
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
    }

    // 4 — the host stops while a round runs. Who: an operator (SIGTERM), or the host itself when a background loop died.

    [Fact]
    public async Task Four_a_stop_voids_a_round_still_running_with_reason_4_before_the_table_closes()
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await using var _ = world;

        world.Table.Post(new Stop());
        await world.DrainAsync();

        AssertVoided(world, VoidReason.Stop, TableWords.RoundVoidedByFault, TableWords.Upgraded, owner, guest, viewer);
    }

    // 5 — an operator closes the table. Who: an operator's command.

    [Fact]
    public async Task Five_an_operators_close_voids_a_round_still_running_with_reason_5_and_a_table_without_one_reads_no_refund()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        var idle = world.Open();
        var alone = await world.SitAsync(3001, at: idle);

        world.Table.Post(new CloseRequested());
        idle.Post(new CloseRequested());
        await world.DrainAsync();

        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Operator), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((TableWords.ClosedByOperatorRefunded, TableWords.ClosedByOperatorRefunded), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(TableWords.ClosedByOperator, alone.LeaveWords);
        Assert.DoesNotContain("hoàn", alone.LeaveWords!, StringComparison.Ordinal);
        Assert.True(idle.Glance.Closed);
    }

    // 6 — a round that can be neither settled nor voided is QUARANTINED: TableActorSettlementTests, and here for a void
    // that the brake refuses on a table that closes under a round.

    [Fact]
    public async Task Six_a_void_the_brake_refuses_quarantines_the_round_and_the_seats_read_that_it_is_under_review()
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await using var __ = world;

        // Who: a balance edited by hand — the table stack no longer covers the hold.
        world.Store.SetStack(1002, 10);
        world.Table.Post(new Stop());
        await world.DrainAsync();

        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(300, world.Store.StackOf(1001));
        Assert.True(world.Table.Glance.Closed);

        // "The round's held amount will be handled" is not for a seat that held nothing in it.
        Assert.Equal(TableWords.Upgraded, viewer.LeaveWords);
    }

    [Fact]
    public async Task The_quarantine_is_sent_again_while_it_gets_no_answer_and_says_so_to_an_operator()
    {
        var (world, owner, _, _) = await InMidRoundAsync();
        await using var __ = world;
        world.Store.SetStack(1002, 10);
        world.Store.Script("quarantine", Scripted.Unavailable, Scripted.Unavailable, Scripted.Unavailable);
        world.Table.Post(new Stop());

        Assert.Equal(3, await world.ThroughPausesAsync(world.TurnAsync()));

        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Equal(TableWords.RoundUnderReview, owner.LeaveWords);
        Assert.Equal(3, world.Meter.Sum("tables.money.resends", "quarantine"));

        // A table that stands there writes that it does: at its first, second and fourth attempt, not at every one.
        Assert.Equal(2, world.Log.Lines.Count(line => line.Level == Microsoft.Extensions.Logging.LogLevel.Warning && line.Line.Contains("quarantine", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_pause_before_a_quarantine_is_sent_again_doubles_from_its_first_to_its_most()
    {
        var (world, owner, _, _) = await InMidRoundAsync();
        await using var __ = world;
        world.Store.SetStack(1002, 10);
        world.Store.Script("quarantine", Enumerable.Repeat(Scripted.Unavailable, 6).ToArray());
        world.Table.Post(new Stop());
        var turn = world.TurnAsync();

        // As a hold or a settlement that is sent again: 200 ms, 400, 800, 1,600, then 3,000 and 3,000 — a database that
        // is away is not asked five times a second by every table that stands at its last rung.
        var sent = 1;
        foreach (var pause in new[] { 200, 400, 800, 1_600, 3_000, 3_000 })
        {
            await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
            Assert.Equal(sent, world.Store.Calls.Count(call => call.What == "quarantine"));
            world.Time.Advance(TimeSpan.FromMilliseconds(pause - 1));
            await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
            Assert.Equal(sent, world.Store.Calls.Count(call => call.What == "quarantine"));
            world.Time.Advance(TimeSpan.FromMilliseconds(1));
            await StagedClock.InRealTimeAsync(() => world.Store.Calls.Count(call => call.What == "quarantine") == sent + 1, () => $"The quarantine was not sent again after a pause of {pause} ms.");
            sent++;
        }

        await turn;
        Assert.Equal(TableWords.RoundUnderReview, owner.LeaveWords);
    }

    // ---- What a void, or a quarantine, FINDS: somebody else got to the round first. The words follow what the round IS
    // (review FM-3): a settled round is never told as a refund, a quarantined one never either.

    /// <summary>The round of <see cref="InMidRoundAsync"/> settled behind the table's back, with numbers that balance.</summary>
    private static async Task SettleBehindAsync(TableWorld world)
    {
        var request = new SettleRequest(
            TableWorld.Host, world.Store.Rounds.Single(), [new SeatSettlement(0, 98, 2, 2, 0), new SeatSettlement(1, -100, 0, 2, 0)], Collected: 100, Rake: 2, RecordFormat: 2, new byte[] { 0, 1, 1 });
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_void_that_finds_its_round_SETTLED_tells_no_refund_the_result_stands()
    {
        foreach (var (close, words) in new (InternalMessage, string)[] { (new Stop(), TableWords.Upgraded), (new CloseRequested(), TableWords.ClosedByOperator), (new RetireLimit(), TableWords.Upgraded) })
        {
            var (world, owner, guest, viewer) = await InMidRoundAsync();
            await using var _ = world;
            await SettleBehindAsync(world);

            world.Table.Post(close);
            await world.DrainAsync();

            Assert.True(world.Table.Glance.Closed);
            Assert.Equal((words, words, words), (owner.LeaveWords, guest.LeaveWords, viewer.LeaveWords));
            Assert.DoesNotContain("hoàn", owner.LeaveWords!, StringComparison.Ordinal);
            Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
            Assert.Single(world.Store.Calls, call => call.What == "void");
            Assert.DoesNotContain(world.Store.Calls, call => call.What == "quarantine");
            Assert.Equal(0, world.Meter.Sum("tables.rounds", "in doubt"));
        }
    }

    [Fact]
    public async Task A_fault_that_finds_its_round_settled_tells_the_seats_of_the_round_that_the_result_stands()
    {
        var faults = new ToyFaults();
        var (world, owner, guest, viewer) = await InMidRoundAsync(faults);
        await using var _ = world;
        await SettleBehindAsync(world);
        faults.Elapsed = () => new InvalidOperationException("boom");

        await world.AdvanceAsync(TakeTurns.Turn);

        Assert.Equal((TableWords.ClosedByFaultResultStands, TableWords.ClosedByFaultResultStands), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(TableWords.ClosedByFault, viewer.LeaveWords);
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
    }

    [Fact]
    public async Task A_void_that_finds_its_round_QUARANTINED_tells_under_review_and_quarantines_nothing_again()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        await world.Store.QuarantineAsync(world.Store.Rounds.Single(), "by an operator", TestContext.Current.CancellationToken);

        world.Table.Post(new Stop());
        await world.DrainAsync();

        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.Single(world.Store.Calls, call => call.What == "quarantine");
        Assert.Equal(300, world.Store.StackOf(1001));
    }

    [Fact]
    public async Task A_void_that_finds_NO_SUCH_ROUND_tells_under_review_and_is_in_doubt()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();

        // The table was told its hold was applied, and the ledger knows no such round: two things that cannot both be.
        world.Store.Forget(round);
        world.Table.Post(new Stop());
        await world.DrainAsync();

        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "in doubt"));
        Assert.Contains(world.Log.Errors, line => line.Contains("NoSuchRound", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "quarantine");
    }

    [Fact]
    public async Task A_quarantine_that_finds_its_round_VOIDED_tells_the_refund_and_one_that_finds_it_SETTLED_tells_none()
    {
        foreach (var settled in new[] { false, true })
        {
            var (world, owner, guest, _) = await InMidRoundAsync();
            await using var __ = world;
            var round = world.Store.Rounds.Single();

            // The table's own void is refused by the brake (scripted); by the time it quarantines, somebody else has
            // ended the round — a sweep voided it, or a settlement landed.
            world.Store.Script("void", Scripted.Invalid);
            world.Store.GateOnly = (what, _, _) => what == "quarantine";
            world.Store.Gate = new TaskCompletionSource();
            world.Table.Post(new Stop());
            var turn = world.TurnAsync();
            await world.Store.ArrivedAsync();
            world.Store.GateOnly = (_, _, _) => false;
            if (settled)
            {
                await SettleBehindAsync(world);
            }
            else
            {
                await world.Store.VoidAsync(round, VoidReason.HostDied, "swept", TestContext.Current.CancellationToken);
            }

            world.Store.Gate.SetResult();
            await turn;

            var words = settled ? TableWords.Upgraded : TableWords.RoundVoidedByFault;
            Assert.Equal((words, words), (owner.LeaveWords, guest.LeaveWords));
            Assert.Equal(settled ? CardRoundStatus.Settled : CardRoundStatus.Voided, world.Store.StatusOf(round));
            Assert.Equal(settled, !owner.LeaveWords!.Contains("hoàn", StringComparison.Ordinal));
        }
    }

    // ---- The void itself.

    [Fact]
    public async Task A_void_whose_outcome_is_not_known_is_sent_again_unchanged_and_the_seats_read_nothing_before_it_has_committed()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        world.Store.Script("void", Scripted.Unavailable, Scripted.UnknownApplied, Scripted.UnknownNotApplied);
        world.Table.Post(new CloseRequested());

        var turn = world.TurnAsync();
        await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
        Assert.Null(owner.LeaveWords);
        Assert.Equal(3, await world.ThroughPausesAsync(turn));

        var voids = world.Store.Calls.Where(call => call.What == "void").ToList();
        Assert.Equal(4, voids.Count);
        Assert.All(voids, call => Assert.Equal(voids[0].Request, call.Request));
        Assert.Equal((TableWords.ClosedByOperatorRefunded, TableWords.ClosedByOperatorRefunded), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal((1_000_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
    }

    [Theory]
    [InlineData(Scripted.Conflict)]
    [InlineData(Scripted.Throws)]
    public async Task A_void_that_conflicts_or_throws_leaves_the_round_in_doubt_and_the_seats_read_that_it_is_under_review(Scripted failure)
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        world.Store.Script("void", failure);

        world.Table.Post(new Stop());
        await world.DrainAsync();

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "quarantine");

        // A conflict names the ledger transaction that holds the key: it is what an operator looks at (review FM-7).
        Assert.Equal(failure == Scripted.Conflict, world.Log.Errors.Any(line => line.Contains("void", StringComparison.Ordinal) && line.Contains("ledger transaction 13", StringComparison.Ordinal)));
    }

    // ---- The words: nothing a seat reads after a settlement's COMMIT, and nothing a table without a round says, speaks of a refund.

    [Fact]
    public async Task Whatever_closes_a_table_whose_last_round_is_settled_no_seat_reads_refunded()
    {
        foreach (var close in new InternalMessage[] { new Stop(), new CloseRequested(), new RetireLimit(), new Retire() })
        {
            await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
            var owner = await world.SitAsync(1001);
            var guest = await world.SitAsync(1002);
            await world.ReadyAsync(guest);
            await world.ReadyAsync(owner);
            await world.AdvanceAsync(LowCardPays.TableClock);
            Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));

            // In the result phase, and (for "retire") at its end.
            world.Table.Post(close);
            await world.DrainAsync();
            await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));

            Assert.True(world.Table.Glance.Closed, close.GetType().Name);
            Assert.NotNull(owner.LeaveWords);
            Assert.DoesNotContain("hoàn", owner.LeaveWords, StringComparison.Ordinal);
            Assert.Equal(owner.LeaveWords, guest.LeaveWords);
            Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        }
    }

    [Fact]
    public void Only_the_four_sentences_of_a_committed_void_say_refunded()
    {
        var sentences = typeof(TableWords).GetFields().Where(field => field.IsLiteral).ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

        Assert.True(sentences.Count >= 17);
        Assert.Equal(
            [nameof(TableWords.ClosedByOperatorRefunded), nameof(TableWords.RoundNotDealt), nameof(TableWords.RoundVoidedByFault), nameof(TableWords.RoundVoidedForUpgrade)],
            sentences.Where(sentence => sentence.Value.Contains("hoàn", StringComparison.Ordinal)).Select(sentence => sentence.Key).Order());
    }

    // ---- After the end.

    [Fact]
    public async Task What_waited_in_the_lanes_of_a_table_that_closed_is_answered_and_nothing_more_is_taken()
    {
        var (world, owner, guest, _) = await InMidRoundAsync();
        await using var __ = world;
        var reserve = new TableAsk<Reservation>();
        var leave = new TableAsk<LeaveAnswer>();
        var rejoin = new TableAsk<RoomJoin.Joined>();
        world.Table.Post(new Stop());
        world.Table.TryPost(new Reserve(4001, reserve));
        world.Table.TryPost(new Leave(guest.Session, guest.Binding, leave));
        world.Table.TryPost(new Rejoin(owner.Session, new RecordingWatch(), rejoin));
        world.Post(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });

        await world.DrainAsync();

        var none = TimeSpan.Zero;
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal((false, false), ((await reserve.WithinAsync(none, world.Time, ct)).Answered, (await reserve.WithinAsync(none, world.Time, ct)).GaveUp));
        Assert.Equal((true, true), ((await leave.WithinAsync(none, world.Time, ct)).Answered, (await leave.WithinAsync(none, world.Time, ct)).Answer.Left));
        Assert.False((await rejoin.WithinAsync(none, world.Time, ct)).Answered);
        Assert.Equal(0, world.Table.Waiting);
        Assert.Equal(Delivery.Closed, world.Post(owner, TakeTurns.Take));
        Assert.False(world.Table.Post(new Stop()));
        Assert.Single(world.Ended);
    }

    [Fact]
    public async Task The_loop_of_a_table_ends_by_itself_once_the_table_has_closed()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var only = await world.SitAsync(1001);
        using var never = new CancellationTokenSource();
        var loop = world.Table.RunAsync(never.Token);
        Assert.False(loop.IsCompleted);

        world.Table.TryPost(new Leave(only.Session, only.Binding, new TableAsk<LeaveAnswer>()));
        await loop.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(world.Table.Glance.Closed);
    }
}
