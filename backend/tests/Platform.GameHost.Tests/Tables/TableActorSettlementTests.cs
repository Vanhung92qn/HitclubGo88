using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The settlement at a round's end (docs/THIET-KE-P6.md §5.6) and every outcome it can have: awaited inside the table's
/// turn and sent again unchanged while its outcome is not known — never let go for a void meanwhile; the result told only
/// after its COMMIT; an invalid one taken one rung down (void, then quarantine); and after its COMMIT no sentence anybody
/// reads says "refunded".
/// </summary>
public sealed class TableActorSettlementTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Two seats of the turn game play a whole round but its last move: the guest (seat 1) is to make it, and the owner wins by it.</summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest)> AtTheLastMoveAsync(ToyFaults? faults = null)
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        return (world, owner, guest);
    }

    private static JsonObject LastMove => new() { ["n"] = 1L };

    [Theory]
    [InlineData(Scripted.Unavailable)]
    [InlineData(Scripted.UnknownNotApplied)]
    [InlineData(Scripted.UnknownApplied)]
    public async Task A_settlement_whose_outcome_is_not_known_is_sent_again_unchanged_until_it_is_and_never_let_go_for_a_void(Scripted lost)
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Script("settle", lost, lost, lost, lost, lost);
        var total = world.Store.Total;

        world.Post(guest, TakeTurns.Take, LastMove);
        var turn = world.TurnAsync();

        // The database is away: the table stands in its settlement. Nobody reads a result, and nothing voids the round.
        await world.Time.AsleepAsync(1, done: () => turn.IsCompleted);
        Assert.False(turn.IsCompleted);
        Assert.Empty(owner.Watch.Of(TakeTurns.Result));

        // A stop of the host meanwhile waits its turn behind the settlement: the round is finished first.
        world.Table.Post(new Stop());
        Assert.Equal(5, await world.ThroughPausesAsync(turn));

        var settles = world.Store.Calls.Where(call => call.What == "settle").Select(call => (SettleRequest)call.Request!).ToList();
        Assert.Equal(6, settles.Count);
        Assert.All(settles, settle => Assert.Same(settles[0], settle));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(settles[0].RoundId));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal((1_000_098, 0, 999_900, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001), world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal(2, world.Store.HouseRake);

        // The result, once, from the rows the settlement wrote — the same whether this call applied it or an earlier one did.
        var result = owner.Watch.Of(TakeTurns.Result).Single();
        Assert.Equal([(1_000_098L, 98L), (999_900L, -100L)], result["ps"]!.AsArray().Select(row => ((long)row!["m"]!, (long)row["mX"]!)));

        // Then the stop: the round is settled, so the words say nothing of a refund.
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.Upgraded, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(5, world.Meter.Sum("tables.money.resends", "settlement"));

        // A table that stood there said so — at its first, second and fourth attempt — and said WHICH "not known" kept
        // it: the ledger's own cause, as the answer carried it (seam revision 2, point 5).
        var why = lost switch
        {
            Scripted.Unavailable => "unavailable",
            Scripted.UnknownNotApplied => nameof(Platform.Core.Ledger.UnknownOutcomeCause.KeyHeldByAnotherAttempt),
            _ => nameof(Platform.Core.Ledger.UnknownOutcomeCause.CommitUnanswered),
        };
        var said = world.Log.Lines.Where(line => line.Level == Microsoft.Extensions.Logging.LogLevel.Warning && line.Line.Contains("the settlement has no known outcome", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, said.Count);
        Assert.All(said, line => Assert.Contains($"({why})", line.Line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_result_tells_each_seat_the_balance_its_settlement_wrote_never_one_the_table_worked_out()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;

        // The guest's main balance moved outside this table while the round was on (a bet of another game paid out). The
        // table still shows what the hold read; nothing it could add up from that is the balance now.
        world.Store.SetMain(1002, world.Store.MainOf(1002) + 40_000);
        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.Equal(1_039_900, world.Store.MainOf(1002));
        var result = owner.Watch.Of(TakeTurns.Result).Single();
        Assert.Equal([(1_000_098L, 98L), (1_039_900L, -100L)], result["ps"]!.AsArray().Select(row => ((long)row!["m"]!, (long)row["mX"]!)));

        // And that number is what the table shows of the seat from now on.
        var back = await world.RejoinAsync(guest);
        Assert.Equal([1_000_098L, 1_039_900L], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (long)row!["m"]!));
    }

    [Fact]
    public async Task A_settlement_the_brake_refuses_is_taken_one_rung_down_the_round_is_voided_and_only_then_do_the_seats_read_refunded()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Script("settle", Scripted.Invalid);
        var total = world.Store.Total;

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001), world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(owner.Watch.Of(TakeTurns.Result));
        Assert.True(world.Table.Glance.Closed);

        // The void left each player the same words for its next lobby login: whoever still had a socket reads the sentence
        // twice, about two seconds each time, on the table list (probes S7, S8).
        Assert.Equal([(1001L, TableWords.RoundVoidedByFault), (1002L, TableWords.RoundVoidedByFault)], world.Store.Notices);
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "voided: TableFault"));
    }

    [Fact]
    public async Task A_round_that_can_be_neither_settled_nor_voided_is_quarantined_its_holds_stay_held_and_nobody_reads_refunded()
    {
        // Who can cause this: a fault of the money path, or a balance edited by hand. Never a player — a seat with
        // table money left over is not dealt in at all (the hold refuses it).
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Script("settle", Scripted.Invalid);
        world.Store.Script("void", Scripted.Unavailable, Scripted.Invalid);
        world.Store.Script("quarantine", Scripted.Unavailable);

        world.Post(guest, TakeTurns.Take, LastMove);
        Assert.Equal(2, await world.ThroughPausesAsync(world.TurnAsync()));

        var round = world.Store.Rounds.Single();
        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(round));
        Assert.Equal((999_700, 300), (world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain("hoàn", owner.LeaveWords!, StringComparison.Ordinal);
        Assert.All(world.Store.Notices, notice => Assert.Equal(TableWords.RoundUnderReview, notice.Body));

        // The seats are free — nobody is frozen at the table — and the table is closed; an Error names the round.
        Assert.True(world.Table.Glance.Closed);
        Assert.False(world.Store.HasOpenSeat(1001));
        Assert.Equal(2, world.Writes.SeatsEnded.Count);
        Assert.Contains(world.Log.Errors, line => line.Contains("QUARANTINED", StringComparison.Ordinal) && line.Contains(round.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "quarantined"));
    }

    [Theory]
    [InlineData(Scripted.Conflict)]
    [InlineData(Scripted.Throws)]
    [InlineData(Scripted.AppliedThenThrows)]
    public async Task A_settlement_that_conflicts_or_throws_closes_the_table_with_the_round_in_doubt_and_nothing_voids_it(Scripted failure)
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Script("settle", failure);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Single(world.Store.Calls, call => call.What == "settle");
        Assert.Empty(owner.Watch.Of(TakeTurns.Result));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "in doubt"));
    }

    [Fact]
    public async Task A_host_that_was_fenced_stops_its_table_without_a_word_a_void_or_a_write_whoever_fenced_it_voids()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Fence();

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.Equal((world.Table, true), world.Ended.Single());
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((null, null), (owner.LeaveWords, guest.LeaveWords));
        Assert.True(owner.Watch.Cancelled && guest.Watch.Cancelled);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Empty(world.Writes.SeatsEnded);
        Assert.Empty(world.Writes.TablesClosed);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
    }

    [Fact]
    public async Task A_settlement_refused_because_the_round_was_quarantined_closes_the_table_with_the_words_of_a_review_and_voids_nothing()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        await world.Store.QuarantineAsync(world.Store.Rounds.Single(), "noted", Ct);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");
        Assert.Equal(300, world.Store.StackOf(1001));
    }

    [Fact]
    public async Task A_settlement_refused_because_the_round_was_voided_closes_the_table_with_the_words_of_a_void()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        await world.Store.VoidAsync(world.Store.Rounds.Single(), VoidReason.Operator, "noted", Ct);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.Equal((1_000_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
    }

    [Fact]
    public async Task A_settlement_refused_because_no_such_round_exists_closes_the_table_with_the_round_in_doubt()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;

        // The table was told its hold was applied, and the ledger knows no such round.
        world.Store.Forget(world.Store.Rounds.Single());
        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Contains(world.Log.Errors, line => line.Contains("NoSuchRound", StringComparison.Ordinal));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "in doubt"));
    }

    [Fact]
    public async Task A_settlement_that_answers_rows_which_are_not_the_seats_of_the_deal_is_a_fault_after_its_commit_no_result_is_told_from_them()
    {
        foreach (var wrong in new Func<System.Collections.Immutable.ImmutableArray<SettledSeat>, System.Collections.Immutable.ImmutableArray<SettledSeat>>[]
        {
            rows => rows.RemoveAt(1),
            rows => rows.SetItem(1, rows[1] with { Seat = 3 }),
        })
        {
            var (world, owner, guest) = await AtTheLastMoveAsync();
            await using var _ = world;
            world.Store.SettledRowsAs = wrong;

            await world.SayAsync(guest, TakeTurns.Take, LastMove);

            // The money is paid; the rows that came back are not this round's: nothing is told from them, the table closes.
            Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
            Assert.Empty(owner.Watch.Of(TakeTurns.Result));
            Assert.True(world.Table.Glance.Closed);
            Assert.Equal((TableWords.ClosedByFaultResultStands, TableWords.ClosedByFaultResultStands), (owner.LeaveWords, guest.LeaveWords));
            Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        }
    }

    [Fact]
    public async Task A_row_of_the_settlement_for_another_player_than_the_seats_changes_nothing_that_seat_shows()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.SettledRowsAs = rows => rows.SetItem(1, rows[1] with { PlayerId = 4444, BalanceAfter = 7 });

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        // The guest's seat does not take a balance written for somebody else: it shows what it showed.
        var back = await world.RejoinAsync(owner);
        Assert.Equal([1_000_098L, 999_700L], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (long)row!["m"]!));
    }

    [Theory]
    [InlineData(Scripted.Invalid)]
    [InlineData(Scripted.Conflict)]
    public async Task A_settlement_answered_unknown_and_then_definitively_is_taken_at_that_word(Scripted then)
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        world.Store.Script("settle", Scripted.UnknownNotApplied, then);
        world.Post(guest, TakeTurns.Take, LastMove);

        Assert.Equal(1, await world.ThroughPausesAsync(world.TurnAsync()));

        // Invalid: one rung down, the void. Conflict: in doubt, and nothing voids it here.
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(then == Scripted.Invalid ? 1 : 0, world.Store.Calls.Count(call => call.What == "void"));
        Assert.Equal(then == Scripted.Invalid ? TableWords.RoundVoidedByFault : TableWords.RoundUnderReview, owner.LeaveWords);
        Assert.Equal(owner.LeaveWords, guest.LeaveWords);
    }

    [Fact]
    public async Task A_meter_that_throws_right_after_a_settlement_was_applied_sends_no_void_for_a_round_that_is_paid()
    {
        var (world, owner, guest) = await AtTheLastMoveAsync();
        await using var _ = world;
        using var failing = world.FailingMeter("tables.settle.duration");

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        // The settlement IS applied and the table knows it before anything else can fail: the fault closes the table,
        // and no void is even sent (the store would refuse it; the table must not rely on that).
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal((TableWords.ClosedByFaultResultStands, TableWords.ClosedByFaultResultStands), (owner.LeaveWords, guest.LeaveWords));
    }

    [Fact]
    public async Task A_fault_after_the_settlement_has_committed_closes_the_table_and_no_sentence_says_refunded()
    {
        // The game cannot build its result: the money is paid, the round is settled — and nothing may undo that.
        await using var lowCard = await TableWorld.CreateAsync(new LowCardPays(new ToyFaults { Result = () => new InvalidOperationException("card 7 of hearts") }), stake: 100, seats: 2);
        var a = await lowCard.SitAsync(1001);
        var b = await lowCard.SitAsync(1002);
        await lowCard.ReadyAsync(b);
        await lowCard.ReadyAsync(a);
        await lowCard.AdvanceAsync(LowCardPays.TableClock);

        Assert.Equal(CardRoundStatus.Settled, lowCard.Store.StatusOf(lowCard.Store.Rounds.Single()));
        Assert.DoesNotContain(lowCard.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.True(lowCard.Table.Glance.Closed);
        Assert.Equal((TableWords.ClosedByFaultResultStands, TableWords.ClosedByFaultResultStands), (a.LeaveWords, b.LeaveWords));
        Assert.DoesNotContain("hoàn", a.LeaveWords!, StringComparison.Ordinal);
        Assert.Equal((1_000_100, 999_900), (lowCard.Store.MainOf(1001), lowCard.Store.MainOf(1002)));

        // The line an operator reads names the fault by its type and place — never by its message (a rule's message names cards).
        var error = Assert.Single(lowCard.Log.Errors);
        Assert.Contains("System.InvalidOperationException", error, StringComparison.Ordinal);
        Assert.DoesNotContain("hearts", error, StringComparison.Ordinal);
        Assert.Equal(1, lowCard.Meter.Sum("tables.actor.faults"));
    }
}
