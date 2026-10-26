using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// The fence, a slot's recovery at start-up and the resolver of rounds in doubt (docs/THIET-KE-P6.md §5.2, §5.16; seam 1,
/// <see cref="ITableSlots"/>) on real PostgreSQL, through the runtime role — V6, V8 and V40 as far as the store goes:
/// a host that died leaves every round voided exactly once, a host that was fenced can move nothing, a hold in flight
/// when its slot is swept is either refused or voided by that very sweep, and a round its table closed over without
/// knowing its outcome is ended by the resolver, after a grace, without a restart.
/// </summary>
public sealed class CardTableSweepTests(PostgresFixture fixture)
{
    private const string NotDealtWords = "voided before any card: refunded";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// V6, the recovery. A host dies with a round in play, a table that waited, a table whose round was just settled, a
    /// table whose last round was voided before any card, and an empty table. The slot's next start claims it and
    /// sweeps: every table closed, the live round voided ONCE with every hold back, every seat ended — and each player
    /// left the words that are true of it. A second pass changes nothing and tells nobody twice.
    /// </summary>
    [Fact]
    public async Task A_slots_next_start_closes_what_its_earlier_epoch_left_voids_the_round_that_was_playing_and_tells_each_player_what_is_true_of_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync(400_000));
        var (cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (eve, fay) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (gil, hal) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (playingTable, playing) = await world.HeldAsync(ann, bob);
        var waitingTable = await world.TableOfAsync(cho, dan);
        var (settledTable, settled) = await world.HeldAsync(eve, fay);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
        var (notDealtTable, notDealt) = await world.HeldAsync(gil, hal);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(notDealt, VoidReason.NotDealt, NotDealtWords, Ct));
        var emptyTable = await world.TableAsync();
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // The host is gone. Its slot's next start: the claim, then the sweep, then — only then — "swept".
        var next = await world.ClaimAsync();
        var unswept = Assert.IsType<StoreAnswer<TableServing>.Done>(await world.Store.ReadServingAsync(Ct)).Value.Slots.Single(slot => slot.Slot == 1);
        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;
        var again = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;
        var marked = Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(1, next.Epoch, Ct)).Value;
        var swept = Assert.IsType<StoreAnswer<TableServing>.Done>(await world.Store.ReadServingAsync(Ct)).Value.Slots.Single(slot => slot.Slot == 1);

        Assert.Equal(new SlotSweep(TablesClosed: 5, RoundsVoided: 1, RoundsQuarantined: 0, SeatsEnded: 8, LiveRoundsLeft: 0, StacksCashedOut: 0, StacksLeft: 0), sweep);
        Assert.Equal(new SlotSweep(0, 0, 0, 0, 0, 0, 0), again);
        Assert.True(marked);
        Assert.Equal((next.Epoch, true, false), (unswept.Epoch, unswept.Held, unswept.Swept));
        Assert.Equal((next.Epoch, true, true, 0), (swept.Epoch, swept.Held, swept.Swept, swept.OpenTables));

        // The round that was playing: voided for "the host died", exactly one void, every hold back.
        Assert.Equal(VoidReason.HostDied, (await world.RoundAsync(playing))!.Reason);
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await world.TransactionsOfAsync(playing));
        Assert.Equal((1_000_000, 0, 400_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann), await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal(coins, await world.CoinsAsync());
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(before.Transactions + 1, after.Transactions);
        Assert.Equal(CardRoundStatus.Settled, (await world.RoundAsync(settled))!.Status);
        Assert.Equal(0L, await world.CountAsync("ledger.account WHERE kind = 3 AND balance <> 0"));

        // The words. A seat of the round the sweep voided reads that round's words, and NOT "the table closed"; every
        // other seat reads that its table closed — the seats of a round that ended while its table was still open too.
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(bob));
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(cho));
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(dan));
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(eve));
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(fay));
        Assert.Equal([NotDealtWords, CardTableWorld.TableClosed], await world.NoticesAsync(gil));
        Assert.Equal([NotDealtWords, CardTableWorld.TableClosed], await world.NoticesAsync(hal));

        Assert.Equal(5L, await world.CountAsync($"game.card_table WHERE id IN ({playingTable}, {waitingTable}, {settledTable}, {notDealtTable}, {emptyTable}) AND status = 2"));
        Assert.Equal(0L, await world.CountAsync("game.card_seat WHERE left_at IS NULL"));
        Assert.Contains(world.Log.Lines, line => line.Level == LogLevel.Warning && line.Line.Contains($"Card round {playing} was voided by a sweep (HostDied)", StringComparison.Ordinal));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);

        // Free again: the same players sit down and play under the new claim.
        world.HostIs(next);
        await world.HeldAsync(ann, bob);
    }

    /// <summary>
    /// V8. A process that hung through a restart of its slot wakes up FENCED: under its old claim it holds nothing,
    /// settles nothing, seats nobody, opens no table, and its heartbeat tells it so. Nothing it tries moves a coin — and
    /// whoever fenced it voids its round.
    /// </summary>
    [Fact]
    public async Task A_host_whose_slot_was_claimed_again_can_hold_settle_seat_and_open_nothing_and_its_heartbeat_says_fenced()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan, eve) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var waiting = await world.TableOfAsync(cho, dan);
        var old = world.Host;
        Assert.IsType<SlotBeat.Alive>(Assert.IsType<StoreAnswer<SlotBeat>.Done>(await world.Store.BeatAsync(old, Ct)).Value);

        var next = await world.ClaimAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var hold = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), waiting, cho, dan), Ct);
        var settle = await world.Store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct);
        var seat = await world.Store.SeatAsync(old, new SeatKey(waiting, 1, eve.Id), Ct);
        var table = await world.Store.OpenTableAsync(old, CardTableWorld.Game, CardTableWorld.Stake, 2, Ct);
        var beat = await world.Store.BeatAsync(old, Ct);
        var stopped = await world.Store.MarkStoppedAsync(old, Ct);
        var released = await world.Store.ReleaseAsync(old, Ct);
        var markedByTheOld = await world.Store.MarkSweptAsync(1, old.Epoch, Ct);

        Assert.IsType<HoldRefusal.TableNotOpen>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(hold).Why);
        Assert.Equal(SettleRefusal.Fenced, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(settle).Why);
        Assert.IsType<Seating.TableNotOpen>(seat);
        Assert.IsType<TableOpening.Fenced>(table);
        Assert.IsType<SlotBeat.Fenced>(Assert.IsType<StoreAnswer<SlotBeat>.Done>(beat).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(stopped).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(released).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(markedByTheOld).Value);

        // Not a coin, not a ledger row. (The seat that was refused left an EMPTY table stack behind: the account is opened
        // before the row is asked for.)
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(before.Counts, after.Counts);
        Assert.Equal(before.Balances.Where(balance => balance.Value != 0), after.Balances.Where(balance => balance.Value != 0));
        Assert.Equal(0L, await world.CountAsync($"game.card_seat WHERE player_id = {eve.Id}"));
        Assert.Equal(2L, await world.CountAsync("game.card_table"));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);

        // The new start sweeps. From then on the old host's settlement reads "voided", and a hold of its finds its table closed.
        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;
        var settleAfter = await world.Store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct);
        var holdAfter = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), waiting, cho, dan), Ct);

        Assert.Equal((1, 0), (sweep.RoundsVoided, sweep.LiveRoundsLeft));
        Assert.Equal(SettleRefusal.RoundVoided, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(settleAfter).Why);
        Assert.IsType<HoldRefusal.TableNotOpen>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(holdAfter).Why);
        Assert.Equal(0L, await world.CountAsync("ledger.account WHERE kind = 3 AND balance <> 0"));
    }

    /// <summary>
    /// V8, the controlled interleaving. The fenced host's hold has READ everything — its claim was still good, its table
    /// open — and has not committed when the slot is claimed again and swept. The sweep's first statement closes the
    /// tables: it WAITS for that hold (the hold read its table's row FOR SHARE), and only then goes on — to find the
    /// round the hold has just committed, and void it. No round of the earlier epoch is live after the pass.
    /// </summary>
    [Fact]
    public async Task A_hold_in_flight_when_its_slot_is_swept_is_waited_for_and_voided_by_that_very_pass()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var held = new HeldPosting(LedgerFaultPoint.BeforeCommit);

        var hold = held.StoreOver(world).HoldAsync(request, Ct);
        var holder = await held.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var next = await world.ClaimAsync();
        var sweep = world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct);
        var waiting = await Backends.WaitForBlockedAsync(db.Admin, holder, atLeast: 1, Ct);
        var sweepWasWaiting = !sweep.IsCompleted;
        held.Release();

        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await hold);
        var pass = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await sweep).Value;
        Assert.True(waiting >= 1 && sweepWasWaiting, "The sweep did not wait for the hold in flight: nothing latched the table.");
        Assert.Equal(new SlotSweep(TablesClosed: 1, RoundsVoided: 1, RoundsQuarantined: 0, SeatsEnded: 2, LiveRoundsLeft: 0, StacksCashedOut: 0, StacksLeft: 0), pass);
        Assert.Equal(VoidReason.HostDied, (await world.RoundAsync(request.RoundId))!.Reason);
        Assert.Equal((1_000_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal((1_000_000, 0), (await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal(0L, await world.CountAsync($"game.card_round WHERE status = {(short)CardRoundStatus.Playing}"));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(ann));
    }

    /// <summary>
    /// Nothing of a slot's CURRENT epoch is ever swept, whatever epoch a caller names: closing a table's row hands its
    /// live round to the resolver, and a table that is alive must never be closed under its actor.
    /// </summary>
    [Fact]
    public async Task A_sweep_never_touches_the_slots_current_epoch_nor_another_slot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, round) = await world.HeldAsync(ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var beyond = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, world.Host.Epoch + 10, CardTableWorld.Notices, Ct)).Value;
        var own = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, world.Host.Epoch, CardTableWorld.Notices, Ct)).Value;
        var other = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(2, 1_000, CardTableWorld.Notices, Ct)).Value;

        Assert.Equal(new SlotSweep(0, 0, 0, 0, 0, 0, 0), beyond);
        Assert.Equal(new SlotSweep(0, 0, 0, 0, 0, 0, 0), own);
        Assert.Equal(new SlotSweep(0, 0, 0, 0, 0, 0, 0), other);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal(1L, await world.CountAsync($"game.card_table WHERE id = {table} AND status = 1"));
        Assert.Equal(2L, await world.CountAsync("game.card_seat WHERE left_at IS NULL"));
        Assert.Equal(0L, await world.CountAsync("game.player_notice"));
    }

    /// <summary>
    /// V32: a round the sweep cannot void (its stack was drained by hand) is QUARANTINED — it leaves the count, so the
    /// slot's door is not held shut by it: "swept" can be marked, and its players read that it is under review.
    /// </summary>
    [Fact]
    public async Task A_round_the_sweep_cannot_void_is_quarantined_leaves_the_count_and_the_slot_can_be_marked_swept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (_, stuck) = await world.HeldAsync(ann, bob);
        var (_, fine) = await world.HeldAsync(cho, dan);
        await world.StrandAsync(bob, -1);
        var next = await world.ClaimAsync();

        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;
        var marked = Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(1, next.Epoch, Ct)).Value;

        // (The seats of the quarantined round's table were ended by its quarantine, with its table: the pass's own
        // statement ended the other two.)
        Assert.Equal(new SlotSweep(TablesClosed: 2, RoundsVoided: 1, RoundsQuarantined: 1, SeatsEnded: 2, LiveRoundsLeft: 0, StacksCashedOut: 0, StacksLeft: 0), sweep);
        Assert.True(marked);
        Assert.Equal(0L, await world.CountAsync("game.card_seat WHERE left_at IS NULL"));
        Assert.Equal(CardRoundStatus.Quarantined, (await world.RoundAsync(stuck))!.Status);
        Assert.Equal(CardRoundStatus.Voided, (await world.RoundAsync(fine))!.Status);
        Assert.Equal((100_000, 99_999), (await world.StackAsync(ann), await world.StackAsync(bob)));
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(bob));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(cho));
        Assert.Contains(world.Log.Lines, line => line.Level == LogLevel.Error && line.Line.Contains($"Card round {stuck} could not be voided by a sweep", StringComparison.Ordinal));
    }

    /// <summary>
    /// "Swept" is the database's to keep too: while a round of an earlier epoch still plays, the slot is NOT marked —
    /// the call fails closed, loudly — and a claim that was replaced marks nothing.
    /// </summary>
    [Fact]
    public async Task A_slot_is_not_marked_swept_while_a_round_of_its_earlier_epochs_still_plays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        await world.HeldAsync(ann, bob);
        var next = await world.ClaimAsync();

        var tooEarly = await Record.ExceptionAsync(() => world.Store.MarkSweptAsync(1, next.Epoch, Ct));
        var stillUnswept = Assert.IsType<StoreAnswer<TableServing>.Done>(await world.Store.ReadServingAsync(Ct)).Value.Slots.Single(slot => slot.Slot == 1).Swept;
        Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct));
        var marked = await world.Store.MarkSweptAsync(1, next.Epoch, Ct);

        Assert.Contains("1 rounds of its earlier epochs are still playing", Assert.IsType<InvalidOperationException>(tooEarly).Message, StringComparison.Ordinal);
        Assert.False(stillUnswept);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(marked).Value);
    }

    /// <summary>
    /// The sweep against a LIVE settlement. The fenced host's settlement passed its fence before the slot was claimed
    /// and holds the round when the sweep's void arrives: the void WAITS — the two lock the same accounts — and, once
    /// the settlement has committed, finds the round settled and leaves it: the result stands, nobody is refunded.
    /// </summary>
    [Fact]
    public async Task A_settlement_in_flight_when_its_slot_is_swept_stands_and_the_sweeps_void_finds_the_round_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var held = new HeldPosting(LedgerFaultPoint.BeforeCommit);

        var settle = held.StoreOver(world).SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct);
        var settler = await held.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var next = await world.ClaimAsync();
        var sweep = world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct);
        var waiting = await Backends.WaitForBlockedAsync(db.Admin, settler, atLeast: 1, Ct);
        held.Release();

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await settle);
        var pass = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await sweep).Value;
        Assert.True(waiting >= 1, "The sweep's void did not wait for the settlement in flight.");
        Assert.Equal(new SlotSweep(TablesClosed: 1, RoundsVoided: 0, RoundsQuarantined: 0, SeatsEnded: 2, LiveRoundsLeft: 0, StacksCashedOut: 0, StacksLeft: 0), pass);
        Assert.Equal(CardRoundStatus.Settled, (await world.RoundAsync(round))!.Status);
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await world.TransactionsOfAsync(round));
        Assert.Equal((993_000, 1_006_860, 140), (await world.MainAsync(ann), await world.MainAsync(bob), await world.HouseRakeAsync()));

        // Never told as a refund: the seats read that their table closed.
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.TableClosed], await world.NoticesAsync(bob));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // V40: the resolver of rounds in doubt
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// V40. A table closed over a round whose settlement never got an answer — it was not applied. Inside the grace the
    /// resolver leaves the round alone (a settlement in flight gets its chance to land); after it, the round is voided
    /// for "table fault", every hold is back and EVERY seat of the round has its notice. The host never restarted.
    /// </summary>
    [Fact]
    public async Task A_round_left_playing_under_a_closed_table_is_left_alone_inside_the_grace_and_voided_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, round) = await world.HeldAsync(ann, bob);

        // The settlement dies at its COMMIT: "unknown", and in truth not applied. The table closes on a round in doubt —
        // it voids nothing — and its rows are given up, as the registry writer writes them.
        var doomed = new OneShotFault(LedgerFaultPoint.BeforeCommit, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = doomed.InjectAsync;
        var unknown = await world.AnotherStore(db.App, ledger).SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct);
        Assert.Equal(UnknownOutcomeCause.CommitUnanswered, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Unknown>(unknown).Cause);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var inside = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.FromHours(1), CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;
        var untouched = await LedgerProbe.SnapshotAsync(db, Ct);
        var after = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;
        var again = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;

        Assert.Equal(new DoubtSweep(RoundsVoided: 0, RoundsQuarantined: 0, RoundsLeft: 0), inside);
        LedgerProbe.AssertUnchanged(before, untouched);
        Assert.Equal(new DoubtSweep(RoundsVoided: 1, RoundsQuarantined: 0, RoundsLeft: 0), after);
        Assert.Equal(new DoubtSweep(0, 0, 0), again);
        Assert.Equal(VoidReason.TableFault, (await world.RoundAsync(round))!.Reason);
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann), await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal(coins, await world.CoinsAsync());
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(bob));
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await world.TransactionsOfAsync(round));
    }

    /// <summary>
    /// V40, the other truth and the healthy cases. A round in doubt that is in truth SETTLED is not in the predicate:
    /// its result stands and nobody reads "refunded". A round that plays under an OPEN table — every healthy round — is
    /// never named, however long it plays.
    /// </summary>
    [Fact]
    public async Task The_resolver_names_neither_a_round_that_is_settled_nor_a_round_whose_table_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (settledTable, settled) = await world.HeldAsync(ann, bob);
        var (_, healthy) = await world.HeldAsync(cho, dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
        await world.Store.CloseTableAsync(settledTable, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var pass = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;

        Assert.Equal(new DoubtSweep(0, 0, 0), pass);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Settled, (await world.RoundAsync(settled))!.Status);
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(healthy))!.Status);
        Assert.Equal(0L, await world.CountAsync("game.player_notice"));
    }

    /// <summary>
    /// The resolver's two rungs down (V40; the lead's ruling on FM2-4). A round in doubt whose void is INVALID is
    /// quarantined. So is one whose void's KEY is applied by another intent: no void can ever answer for that round —
    /// left alone it would be counted, pass after pass, for good — and the line says which ledger transaction to look at.
    /// </summary>
    [Fact]
    public async Task The_resolver_quarantines_a_round_whose_void_is_invalid_and_a_round_whose_voids_key_conflicts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (drainedTable, drained) = await world.HeldAsync(ann, bob);
        var (conflictingTable, conflicting) = await world.HeldAsync(cho, dan);
        await world.StrandAsync(ann, -50_000);
        var stolen = await db.Ledger.PostAsync(Commands.Transfer($"tx:card-void:{conflicting}", cho.Main, dan.Main, 1), Ct);
        await world.Store.CloseTableAsync(drainedTable, Ct);
        await world.Store.CloseTableAsync(conflictingTable, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var pass = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;

        Assert.Equal(new DoubtSweep(RoundsVoided: 0, RoundsQuarantined: 2, RoundsLeft: 0), pass);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Quarantined, (await world.RoundAsync(drained))!.Status);
        Assert.Equal(CardRoundStatus.Quarantined, (await world.RoundAsync(conflicting))!.Status);
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(cho));
        Assert.DoesNotContain(CardTableWorld.Refunded, await world.NoticesAsync(dan));
        Assert.Contains(world.Log.Lines, line => line.Level == LogLevel.Error
            && line.Line.Contains($"Card round {conflicting}: the key of its void is applied by another intent (ledger transaction {stolen.TransactionId})", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a pass could not end is COUNTED, by the database: a round whose void got no answer — another attempt still
    /// holds its key — is left, named in <see cref="DoubtSweep.RoundsLeft"/>, and is not in the count once that attempt
    /// has ended it.
    /// </summary>
    [Fact]
    public async Task A_round_whose_void_got_no_answer_is_left_and_counted_until_it_is_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, round) = await world.HeldAsync(ann, bob);
        await world.Store.CloseTableAsync(table, Ct);
        var held = new HeldPosting(LedgerFaultPoint.AfterKeyClaimed);

        // The resolver's own sessions give up a lock after half a second (the role's five would do: the test would only
        // take that much longer).
        await using var impatient = RuntimeLedger.CreateDataSource(db, builder => builder.Options = "-c lock_timeout=500");
        var resolver = world.AnotherStore(impatient, TestDatabase.LedgerOver(impatient));

        // Another voider — an operator, the table's own void whose answer was lost — holds the key of this round's void.
        var other = held.StoreOver(world).VoidAsync(round, VoidReason.Operator, CardTableWorld.Refunded, Ct);
        await held.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var blocked = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await resolver.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;
        held.Release();
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await other);
        var after = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await resolver.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value;

        Assert.Equal(new DoubtSweep(RoundsVoided: 0, RoundsQuarantined: 0, RoundsLeft: 1), blocked);
        Assert.Contains(world.Log.Lines, line => line.Level == LogLevel.Warning
            && line.Line.Contains($"Card round {round} was left by a sweep: its void got no answer (KeyHeldByAnotherAttempt)", StringComparison.Ordinal));
        Assert.Equal(new DoubtSweep(0, 0, 0), after);
        Assert.Equal(VoidReason.Operator, (await world.RoundAsync(round))!.Reason);
        Assert.Equal(2L, await world.CountAsync("game.player_notice"));
    }

    /// <summary>
    /// A NOTICE THE NOTICE TABLE WOULD REFUSE IS ITS CALLER'S BUG — thrown before anything is asked of the database
    /// (review rs1, L2). Left to the database it made a void "invalid", and the rung down from an invalid void is the
    /// quarantine: a wrong constant turned a refund into frozen holds.
    /// </summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("over a thousand characters")]
    [InlineData("a character no text can hold")]
    public async Task A_notice_that_cannot_be_stored_is_thrown_back_at_its_caller_and_no_refund_becomes_a_quarantine(string wrong)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, round) = await world.HeldAsync(ann, bob);
        var notice = wrong switch
        {
            "empty" => string.Empty,
            "over a thousand characters" => new string('x', 1_001),
            _ => "a notice\0cut short",
        };
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);

        Func<Task>[] calls =
        [
            () => world.Store.VoidAsync(round, VoidReason.Stop, notice, Ct),
            () => world.Store.QuarantineAsync(round, notice, Ct),
            () => world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, notice, CardTableWorld.UnderReview, Ct),
            () => world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, notice, Ct),
            () => world.Store.SweepEarlierEpochsAsync(1, world.Host.Epoch + 1, CardTableWorld.Notices with { RoundVoided = notice }, Ct),
            () => world.Store.SweepEarlierEpochsAsync(1, world.Host.Epoch + 1, CardTableWorld.Notices with { RoundQuarantined = notice }, Ct),
            () => world.Store.SweepEarlierEpochsAsync(1, world.Host.Epoch + 1, CardTableWorld.Notices with { TableClosed = notice }, Ct),
        ];
        foreach (var call in calls)
        {
            Assert.IsAssignableFrom<ArgumentException>(await Record.ExceptionAsync(call));
        }

        // Nothing was asked of the database: the round plays on, both holds held, nobody was told anything.
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal((CardTableWorld.Hold, CardTableWorld.Hold), (await world.StackAsync(ann), await world.StackAsync(bob)));
        Assert.Equal(0L, await world.CountAsync("game.player_notice"));

        // A thousand characters is a notice like any other: the round in doubt is refunded with it.
        var longest = new string('x', 1_000);
        Assert.Equal(
            new DoubtSweep(RoundsVoided: 1, RoundsQuarantined: 0, RoundsLeft: 0),
            Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, longest, CardTableWorld.UnderReview, Ct)).Value);
        Assert.Equal((0L, 0L), (await world.StackAsync(ann), await world.StackAsync(bob)));
        Assert.Equal([longest], await world.NoticesAsync(ann));
    }
}
