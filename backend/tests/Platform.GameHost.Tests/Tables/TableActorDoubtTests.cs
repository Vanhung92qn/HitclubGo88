using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A ROUND IN DOUBT (docs/THIET-KE-P6.md §5.2; review FM-1): a hold, a settlement or a void of the round was sent and
/// nobody knows what became of it — the call threw, or answered that its key is applied by another intent. The table may
/// not void such a round (it may be settled; a hold may still commit): it closes, its seats read "under review", and the
/// round is handed to THE RESOLVER (<see cref="ITableSlots.SweepRoundsInDoubtAsync"/>, the worker's reaper), which needs
/// no restart of the host. Each origin is played here to its END, through the resolver, for both truths: nothing was
/// applied — the round is voided, every stack is 0, and every seat of the round has its notice, the seat without a socket
/// included; or it was in fact settled — it stays settled and nobody reads "refunded".
/// </summary>
public sealed class TableActorDoubtTests
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Three seats of the turn game in a round, at its last move: the owner and the guest play, the third seat's socket
    /// dropped after the deal (the machine plays its turns), and the guest is to make the move that ends the round.
    /// </summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest, TestSeat Absent)> AtTheLastMoveAsync()
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var absent = await world.SitAsync(1002);
        var guest = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(absent);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.DetachAsync(absent);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.AdvanceAsync(TakeTurns.Turn);
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.AdvanceAsync(TakeTurns.Turn);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        return (world, owner, guest, absent);
    }

    private static JsonObject LastMove => new() { ["n"] = 1L };

    private static async Task<DoubtSweep> ResolveAsync(TableWorld world) =>
        ((StoreAnswer<DoubtSweep>.Done)await world.Store.SweepRoundsInDoubtAsync(Grace, TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, Ct)).Value;

    /// <summary>The table closed with its round in doubt: what its seats read, what an operator reads, and that nothing voided it.</summary>
    private static void AssertInDoubt(TableWorld world, long roundId, params TestSeat[] withSockets)
    {
        Assert.True(world.Table.Glance.Closed);
        Assert.All(withSockets, seat => Assert.Equal(TableWords.RoundUnderReview, seat.LeaveWords));
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "in doubt"));
        Assert.Contains(world.Log.Errors, line => line.Contains("IN DOUBT", StringComparison.Ordinal) && line.Contains(roundId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.False(world.Store.TableIsOpen(world.Table.TableId));
    }

    // ---- The settlement threw.

    [Fact]
    public async Task A_settlement_that_threw_and_was_not_applied_is_voided_by_the_resolver_after_its_grace_and_every_seat_has_its_notice()
    {
        var (world, owner, guest, absent) = await AtTheLastMoveAsync();
        await using var _ = world;
        var round = world.Store.Rounds.Single();
        var total = world.Store.Total;
        world.Store.Script("settle", Scripted.Throws);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        // At the table: closed, "under review" for the seats with a socket, nothing for the one without, and NO void.
        AssertInDoubt(world, round, owner, guest);
        Assert.Null(absent.LeaveWords);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));
        Assert.Equal((300, 300, 300), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003)));
        Assert.Empty(world.Store.Notices);

        // Within the grace the resolver leaves it: a settlement in flight gets its chance to land.
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));

        // After it: voided — with the host still alive, and no restart.
        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(1, 0, 0), await ResolveAsync(world));
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((0, 0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003)));
        Assert.Equal((1_000_000, 1_000_000, 1_000_000), (world.Store.MainOf(1001), world.Store.MainOf(1002), world.Store.MainOf(1003)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal(
            [(1001L, TableWords.RoundVoidedByFault), (1002L, TableWords.RoundVoidedByFault), (1003L, TableWords.RoundVoidedByFault)],
            world.Store.Notices);

        // And once more: nothing is left, nothing is done twice.
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Equal(3, world.Store.Notices.Count);
    }

    [Fact]
    public async Task A_settlement_that_threw_after_it_was_applied_stays_settled_the_resolver_finds_nothing_and_nobody_reads_refunded()
    {
        var (world, owner, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();
        world.Store.Script("settle", Scripted.AppliedThenThrows);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        AssertInDoubt(world, round, owner, guest);
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round));
        world.Time.Advance(Grace + Grace);
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round));
        Assert.Equal((0, 0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003)));
        Assert.DoesNotContain(world.Store.Notices, notice => notice.Body.Contains("hoàn", StringComparison.Ordinal));
        Assert.DoesNotContain("hoàn", owner.LeaveWords!, StringComparison.Ordinal);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "quarantine");
    }

    // ---- The settlement answered "conflict".

    [Fact]
    public async Task A_settlement_that_conflicts_with_nothing_applied_is_voided_by_the_resolver()
    {
        var (world, owner, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();
        world.Store.Script("settle", Scripted.Conflict);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        AssertInDoubt(world, round, owner, guest);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");

        // The operator finds the ledger transaction the conflict named.
        Assert.Contains(world.Log.Errors, line => line.Contains("settlement", StringComparison.Ordinal) && line.Contains("ledger transaction 13", StringComparison.Ordinal));

        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(1, 0, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Voided, world.Store.StatusOf(round));
        Assert.Equal(3, world.Store.Notices.Count);
    }

    [Fact]
    public async Task A_settlement_that_conflicts_because_the_round_was_settled_with_other_numbers_stays_settled()
    {
        var (world, owner, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();

        // Somebody settled the round under its key with OTHER numbers (a bug: the contract's "conflict").
        var other = new SettleRequest(
            TableWorld.Host, round, [new SeatSettlement(0, -100, 0, 2, 0), new SeatSettlement(1, -100, 0, 2, 2), new SeatSettlement(2, 200, 0, 2, 0)], Collected: 200, Rake: 0, RecordFormat: 9, new byte[] { 1 });
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(other, Ct));

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        AssertInDoubt(world, round, owner, guest);
        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round));
        Assert.DoesNotContain(world.Store.Notices, notice => notice.Body.Contains("hoàn", StringComparison.Ordinal));
    }

    // ---- The hold threw after it was sent, or answered "conflict".

    [Fact]
    public async Task A_hold_that_threw_after_it_was_applied_leaves_a_round_nobody_was_dealt_and_the_resolver_voids_it()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Scripted.AppliedThenThrows);

        await world.ReadyAsync(owner);

        var round = world.Store.Rounds.Single();
        AssertInDoubt(world, round, owner, guest);
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.Equal((100, 100), (world.Store.StackOf(1001), world.Store.StackOf(1002)));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");

        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(1, 0, 0), await ResolveAsync(world));
        Assert.Equal((0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002)));
        Assert.Equal([(1001L, TableWords.RoundVoidedByFault), (1002L, TableWords.RoundVoidedByFault)], world.Store.Notices);
    }

    [Theory]
    [InlineData(Scripted.Throws)]
    [InlineData(Scripted.Conflict)]
    public async Task A_hold_that_threw_or_conflicted_with_nothing_applied_leaves_no_round_and_nothing_for_the_resolver(Scripted failure)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", failure);

        await world.ReadyAsync(owner);

        // The table cannot know that nothing was applied: it closes with the id it sent the hold under in doubt.
        var sent = ((HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!).RoundId;
        AssertInDoubt(world, sent, owner, guest);
        Assert.Empty(world.Store.Rounds);
        Assert.Equal((0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002)));

        // A conflict names the ledger transaction that holds the key: it is what an operator looks at.
        Assert.Equal(failure == Scripted.Conflict, world.Log.Errors.Any(line => line.Contains("hold", StringComparison.Ordinal) && line.Contains("ledger transaction 13", StringComparison.Ordinal)));

        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Empty(world.Store.Notices);
    }

    // ---- The void threw (the table was closing under a round).

    [Fact]
    public async Task A_void_that_threw_and_was_not_applied_is_done_by_the_resolver_and_one_that_was_applied_is_not_done_twice()
    {
        foreach (var applied in new[] { false, true })
        {
            var (world, owner, guest, absent) = await AtTheLastMoveAsync();
            await using var _ = world;
            var round = world.Store.Rounds.Single();
            world.Store.Script("void", applied ? Scripted.AppliedThenThrows : Scripted.Throws);

            world.Table.Post(new Stop());
            await world.DrainAsync();

            AssertInDoubt(world, round, owner, guest);
            Assert.Null(absent.LeaveWords);
            Assert.Single(world.Store.Calls, call => call.What == "void");
            Assert.Equal(applied ? CardRoundStatus.Voided : CardRoundStatus.Playing, world.Store.StatusOf(round));

            world.Time.Advance(Grace);
            Assert.Equal(new DoubtSweep(applied ? 0 : 1, 0, 0), await ResolveAsync(world));
            Assert.Equal(CardRoundStatus.Voided, world.Store.StatusOf(round));
            Assert.Equal((0, 0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003)));

            // One notice a seat, whoever voided: the void that committed wrote them, and nothing wrote them again.
            Assert.Equal([1001L, 1002L, 1003L], world.Store.Notices.Select(notice => notice.PlayerId));
            Assert.All(world.Store.Notices, notice => Assert.Contains("hoàn", notice.Body, StringComparison.Ordinal));
        }
    }

    // ---- The resolver itself, as the contract words it.

    [Fact]
    public async Task The_resolver_touches_no_round_whose_table_is_open_and_quarantines_one_whose_void_the_brake_refuses()
    {
        var (world, _, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();

        // A healthy round: playing, its table open. However long ago: not the resolver's.
        world.Time.Advance(Grace + Grace);
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));

        // In doubt, and a stack edited by hand below its hold: the void is invalid, the round is quarantined.
        world.Store.Script("settle", Scripted.Throws);
        await world.SayAsync(guest, TakeTurns.Take, LastMove);
        world.Store.SetStack(1003, 10);
        world.Time.Advance(Grace);

        Assert.Equal(new DoubtSweep(0, 1, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(round));
        Assert.Equal(300, world.Store.StackOf(1001));
        Assert.Equal(
            [(1001L, TableWords.RoundUnderReview), (1002L, TableWords.RoundUnderReview), (1003L, TableWords.RoundUnderReview)],
            world.Store.Notices);
    }

    [Fact]
    public async Task The_resolver_quarantines_a_round_whose_voids_key_is_applied_by_another_intent_no_void_can_ever_answer_for_it()
    {
        // The contract's words on SweepRoundsInDoubtAsync (review FM2-4, closed by the store's author and the lead): a
        // void that answers "conflict" will answer it for ever. Left "playing", the round would be counted at every
        // pass and its holds never be anybody's to look at.
        var (world, _, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        var round = world.Store.Rounds.Single();
        world.Store.Script("settle", Scripted.Throws);
        await world.SayAsync(guest, TakeTurns.Take, LastMove);
        world.Store.VoidKeyTakenByAnother(round);
        world.Time.Advance(Grace);

        Assert.Equal(new DoubtSweep(0, 1, 0), await ResolveAsync(world));
        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(round));
        Assert.Equal(300, world.Store.StackOf(1001));
        Assert.Equal(
            [(1001L, TableWords.RoundUnderReview), (1002L, TableWords.RoundUnderReview), (1003L, TableWords.RoundUnderReview)],
            world.Store.Notices);
        Assert.Equal(new DoubtSweep(0, 0, 0), await ResolveAsync(world));
    }

    [Fact]
    public async Task While_its_statement_gets_no_answer_the_resolver_says_so_and_does_it_at_the_next_pass()
    {
        var (world, _, guest, _) = await AtTheLastMoveAsync();
        await using var __ = world;
        world.Store.Script("settle", Scripted.Throws);
        await world.SayAsync(guest, TakeTurns.Take, LastMove);
        world.Time.Advance(Grace);

        world.Store.SlotsUnavailable = true;
        Assert.IsType<StoreAnswer<DoubtSweep>.Unavailable>(await world.Store.SweepRoundsInDoubtAsync(Grace, TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, Ct));
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));

        world.Store.SlotsUnavailable = false;
        Assert.Equal(new DoubtSweep(1, 0, 0), await ResolveAsync(world));
    }

    // ---- A definitive answer after "unknown" is final for the key (the contract's words on HoldAsync; review FM-9).

    [Theory]
    [InlineData(Scripted.Invalid, false)]
    [InlineData(Scripted.Conflict, true)]
    public async Task A_hold_answered_unknown_and_then_definitively_is_taken_at_that_word(Scripted then, bool inDoubt)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("hold", Scripted.UnknownNotApplied, then);
        world.Post(owner, TableWire.Ready);

        Assert.Equal(1, await world.ThroughPausesAsync(world.TurnAsync()));

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(2, world.Store.Calls.Count(call => call.What == "hold"));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Equal(inDoubt ? TableWords.RoundUnderReview : TableWords.ClosedByFault, guest.LeaveWords);
        Assert.Equal(inDoubt ? 1 : 0, world.Meter.Sum("tables.rounds", "in doubt"));
    }

    // ---- A refusal is REMEMBERED for its key (the contract's words on HoldAsync; review FM2-3).

    [Fact]
    public async Task A_hold_answered_unknown_and_then_refused_is_refused_for_good_its_first_attempt_arriving_late_holds_nothing()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        // The first attempt of the hold is given up on its connection — "unknown": its bytes may still be on their way.
        // The second is examined, and refused: the operator has closed the game's switch.
        world.Store.SetSwitch(LowCardPays.Id, open: false);
        world.Store.Script("hold", Scripted.UnknownNotApplied);
        world.Post(owner, TableWire.Ready);
        Assert.Equal(1, await world.ThroughPausesAsync(world.TurnAsync()));

        // The table takes the refusal as "this id holds nothing, and never will": it waits again; nobody is debited.
        var attempts = world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
        Assert.Equal(2, attempts.Count);
        Assert.Same(attempts[0], attempts[1]);
        Assert.Equal([TableWords.GameClosed], owner.Errors);
        Assert.False(world.Table.Glance.InPlay);
        Assert.False(world.Table.Glance.Closed);
        Assert.Empty(world.Store.Rounds);

        // The reason goes away — the switch is open again — and only THEN do the bytes of the first attempt arrive.
        world.Store.SetSwitch(LowCardPays.Id, open: true);
        var late = await world.Store.HoldAsync(attempts[0], Ct);

        // The refusal was recorded for the key: the same answer whenever it is asked, and nothing held under that id.
        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(late).Why);
        Assert.Empty(world.Store.Rounds);
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001), world.Store.MainOf(1002), world.Store.StackOf(1002)));

        // The next start takes a NEW id, and deals.
        await world.ReadyAsync(owner);
        Assert.NotEqual(attempts[0].RoundId, world.Store.Rounds.Single());
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
    }
}
