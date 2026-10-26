using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// THE VOID and THE QUARANTINE (docs/THIET-KE-P6.md §5.6; seam 1, <see cref="ITableMoney.VoidAsync"/>,
/// <see cref="ITableMoney.QuarantineAsync"/>) on real PostgreSQL, through the runtime role: every hold back whole, once,
/// with the words every seat reads — and, for a round that can be neither settled nor voided, a state that moves no coin
/// and freezes nobody.
/// </summary>
public sealed class CardTableVoidTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_void_gives_every_hold_back_whole_ends_the_round_with_its_reason_and_leaves_each_seat_its_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(300_000), await world.PlayerAsync(100_000));
        var (_, round) = await world.HeldAsync(ann, bob, cho);
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var voided = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.RetireLimit, CardTableWorld.Refunded, Ct));

        Assert.False(voided.Replayed);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, bob.Id, 300_000, 0), new SeatFunds(2, cho.Id, 100_000, 0)], voided.Value.Seats);
        Assert.Equal((1_000_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal((300_000, 0), (await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal((100_000, 0), (await world.MainAsync(cho), await world.StackAsync(cho)));
        Assert.Equal(0, await world.HouseRakeAsync());
        Assert.Equal(coins, await world.CoinsAsync());
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 6, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await world.TransactionsOfAsync(round));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Voided, null, null, VoidReason.RetireLimit, Ended: true, Quarantined: false, Dealt: 3, CardTableWorld.Hold, CardTableWorld.Rate),
            await world.RoundAsync(round));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(bob));
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(cho));

        // Nothing of a voided round's play was ever written: no result on a seat, no record.
        Assert.Equal(3L, await world.CountAsync($"game.card_round_seat WHERE round_id = {round} AND net IS NULL"));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    /// <summary>
    /// The void's intent is the round id ALONE (V32): a second honest voider — another reason, other words — meets a
    /// REPLAY, not a conflict. The round keeps the first reason, and each seat has its notice ONCE.
    /// </summary>
    [Fact]
    public async Task A_second_void_of_a_round_with_another_reason_is_a_replay_and_writes_no_second_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var first = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.HostDied, CardTableWorld.Refunded, Ct));
        await world.StrandAsync(ann, 5);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var again = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.TableFault, "other words: refunded", Ct));

        Assert.True(again.Replayed);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, bob.Id, 1_000_000, 0)], again.Value.Seats);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(VoidReason.HostDied, (await world.RoundAsync(round))!.Reason);
        Assert.Equal([CardTableWorld.Refunded], await world.NoticesAsync(ann));
        Assert.Equal(2L, await world.CountAsync("game.player_notice"));
    }

    /// <summary>A void is refused for a round that is not playing — and never told as a refund of a round whose result stands.</summary>
    [Theory]
    [InlineData("settled", VoidRefusal.RoundSettled)]
    [InlineData("quarantined", VoidRefusal.RoundQuarantined)]
    [InlineData("no such round", VoidRefusal.NoSuchRound)]
    public async Task A_round_that_is_not_playing_is_not_voided_and_no_notice_is_written(string how, VoidRefusal expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var asked = round;
        switch (how)
        {
            case "settled":
                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct));
                break;
            case "quarantined":
                Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(round, CardTableWorld.UnderReview, Ct));
                break;
            default:
                asked = round + 1;
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var notices = await world.CountAsync("game.player_notice");

        var outcome = await world.Store.VoidAsync(asked, VoidReason.Stop, CardTableWorld.Refunded, Ct);

        Assert.Equal(expected, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(outcome).Why);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(notices, await world.CountAsync("game.player_notice"));
        Assert.DoesNotContain(CardTableWorld.Refunded, await world.NoticesAsync(ann));
    }

    /// <summary>
    /// V32, the void's brake: a table stack that no longer holds its hold (drained by hand) makes the void INVALID —
    /// nobody is refunded in part, no notice says "refunded" — while a stack that holds MORE is no reason to refuse.
    /// </summary>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(7, true)]
    public async Task A_void_is_invalid_when_a_table_stack_is_below_its_hold_and_goes_through_when_one_is_above(long byHand, bool voids)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        await world.StrandAsync(bob, byHand);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.VoidAsync(round, VoidReason.TableFault, CardTableWorld.Refunded, Ct);

        if (voids)
        {
            Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(outcome);
            Assert.Equal((1_000_000 - byHand, byHand), (await world.MainAsync(bob), await world.StackAsync(bob)));
            Assert.Equal((1_000_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann)));
        }
        else
        {
            Assert.Contains("below its hold", Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Invalid>(outcome).Detail, StringComparison.Ordinal);
            LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
            Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
            Assert.Equal(0L, await world.CountAsync("game.player_notice"));
            Assert.Equal(100_000, await world.StackAsync(ann));
        }
    }

    /// <summary>
    /// V32, the last rung. A round that can be neither settled nor voided is QUARANTINED: no coin moves, its holds stay
    /// held, each of its seats reads words that do not say "refunded" — and its table is closed and EVERY open seat of
    /// that table ended, by row, the seat of a player who only watched too: nobody stays frozen at it.
    /// </summary>
    [Fact]
    public async Task A_quarantine_moves_no_coin_tells_the_rounds_seats_closes_its_table_and_ends_every_open_seat_of_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, watcher, elsewhere) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        await world.SitAsync(table, 3, watcher);
        var otherTable = await world.TableOfAsync(elsewhere);
        var round = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(round, table, ann, bob), Ct));
        await world.StrandAsync(bob, -30_000);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Invalid>(await world.Store.VoidAsync(round, VoidReason.TableFault, CardTableWorld.Refunded, Ct));
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var first = await world.Store.QuarantineAsync(round, CardTableWorld.UnderReview, Ct);
        var again = await world.Store.QuarantineAsync(round, "other words", Ct);

        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(first).Value);
        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(again).Value);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Quarantined, null, null, null, Ended: false, Quarantined: true, Dealt: 2, CardTableWorld.Hold, CardTableWorld.Rate),
            await world.RoundAsync(round));
        Assert.Equal((100_000, 70_000), (await world.StackAsync(ann), await world.StackAsync(bob)));

        // The words, once each, for the seats OF THE ROUND; the watcher's seat is ended and it reads nothing of a round.
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(ann));
        Assert.Equal([CardTableWorld.UnderReview], await world.NoticesAsync(bob));
        Assert.Empty(await world.NoticesAsync(watcher));
        Assert.Equal(0L, await world.CountAsync($"game.card_seat WHERE table_id = {table} AND left_at IS NULL"));
        Assert.Equal(1L, await world.CountAsync($"game.card_table WHERE id = {table} AND status = 2 AND closed_at IS NOT NULL"));
        Assert.Equal(1L, await world.CountAsync($"game.card_seat WHERE table_id = {otherTable} AND left_at IS NULL"));
        Assert.Equal(1L, await world.CountAsync($"game.card_table WHERE id = {otherTable} AND status = 1"));

        // A seat that is free again may sit down elsewhere; a seat of the round is refused at its next hold — its stack
        // is not empty — and nothing of the quarantined round is touched by it.
        await world.SitAsync(otherTable, 1, watcher);
    }

    /// <summary>A quarantine reads the status somebody else gave the round, and changes nothing then; a round that does not exist is its caller's bug.</summary>
    [Fact]
    public async Task A_quarantine_of_a_round_that_is_no_longer_playing_answers_its_status_and_changes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (voidedTable, voidedRound) = await world.HeldAsync(ann, bob);
        var (settledTable, settledRound) = await world.HeldAsync(cho, dan);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voidedRound, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settledRound, 7_000, -7_000, 7_000), Ct));

        Assert.Equal(CardRoundStatus.Voided, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(voidedRound, CardTableWorld.UnderReview, Ct)).Value);
        Assert.Equal(CardRoundStatus.Settled, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(settledRound, CardTableWorld.UnderReview, Ct)).Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.QuarantineAsync(settledRound + 1, CardTableWorld.UnderReview, Ct));

        Assert.Equal(2L, await world.CountAsync($"game.card_table WHERE id IN ({voidedTable}, {settledTable}) AND status = 1"));
        Assert.Equal(4L, await world.CountAsync("game.card_seat WHERE left_at IS NULL"));
        Assert.Equal(0L, await world.CountAsync($"game.player_notice WHERE body = '{CardTableWorld.UnderReview}'"));
    }

    /// <summary>
    /// FM2-4: the key of a round's void is applied by ANOTHER intent — money moved under it for something else. The
    /// void answers "conflict", with the ledger transaction an operator must look at, and moves nothing.
    /// </summary>
    [Fact]
    public async Task A_void_whose_key_is_applied_by_another_intent_is_a_conflict_and_nothing_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var stolen = await db.Ledger.PostAsync(Commands.Transfer($"tx:card-void:{round}", ann.Main, bob.Main, 1), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.VoidAsync(round, VoidReason.TableFault, CardTableWorld.Refunded, Ct);

        Assert.Equal(stolen.TransactionId, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Conflict>(outcome).AppliedTransactionId);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal(0L, await world.CountAsync("game.player_notice"));
    }

    [Fact]
    public async Task A_void_that_cannot_be_throws()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);

        await Assert.ThrowsAsync<ArgumentNullException>(() => world.Store.VoidAsync(1, VoidReason.Stop, null!, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.VoidAsync(1, (VoidReason)99, CardTableWorld.Refunded, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => world.Store.QuarantineAsync(1, null!, Ct));
    }
}
