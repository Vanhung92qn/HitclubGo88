using Games.Poker.Aof;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// Poker AOF's books (docs/THIET-KE-POKER-AOF.md §9): clean after a buy-in, a showdown, a cash-out and a sitting ended — and each check sees
/// its break: a seat's net rewritten (the hand no longer nets to its rake, its postings no longer its rows), a stack moved by a transfer.
/// </summary>
public sealed class PokerReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ReconciliationCheck[] Poker =
    [
        ReconciliationCheck.PokerHandNetsToItsRake,
        ReconciliationCheck.PokerHandPostedAsItsRows,
        ReconciliationCheck.PokerStackMovesOnlyAtTheTables,
        ReconciliationCheck.PokerStackEmptyOffTheTables,
        ReconciliationCheck.PokerStackStillWhileDealt,
    ];

    [Fact]
    public async Task The_books_of_a_played_table_are_clean_and_each_check_sees_its_break()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var aces = await world.SeatedAsync(table, 10_000, 1, Ct);
        var kings = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, shift: false, "A♠ A♥", "K♣ K♦");
        Assert.True((await world.ActAsync(table, aces, Command(), AofMove.AllIn)).IsDone);
        Assert.True((await world.ActAsync(table, kings, Command(), AofMove.AllIn)).IsDone);
        await world.CloseAndSettleAsync(lease, hand, "2♣ 7♦ 9♠ J♥ 3♣");
        Assert.True((await world.Store.CashOutAsync(aces.Id, Command(), 1_000, Ct)).IsDone);
        Assert.True((await world.Store.EndSittingAsync((await world.Store.ReadSittingAsync(kings.Id, Ct))!.Id, Platform.Infrastructure.Games.Poker.PokerLeft.LeftTable, Ct)).IsDone);

        var clean = await ReconcileAsync(db);
        Assert.DoesNotContain(clean.Violations, v => Poker.Contains(v.Check));

        // The aces' net rewritten behind the books: the hand no longer nets to its rake, and its settlement no longer posts its rows.
        await world.AsOwnerAsync($"UPDATE game.poker_hand_seat SET net = net + 1, won = won + 1, chips_after = chips_after + 1 WHERE hand_id = {hand} AND seat_no = 1");
        var broken = await ReconcileAsync(db);
        Assert.Contains(broken.Violations, v => v.Check == ReconciliationCheck.PokerHandNetsToItsRake && v.Subject == hand);
        Assert.Contains(broken.Violations, v => v.Check == ReconciliationCheck.PokerHandPostedAsItsRows && v.Subject == hand);

        // The settlement's transaction taken off the hand behind the books: the hand moved chips with no settlement.
        await world.AsOwnerAsync($"UPDATE game.poker_hand_seat SET net = net - 1, won = won - 1, chips_after = chips_after - 1 WHERE hand_id = {hand} AND seat_no = 1");
        await world.AsOwnerAsync($"UPDATE ledger.transaction SET reference_id = -{hand} WHERE reference_kind = {Platform.Core.Ledger.LedgerReferenceKind.PokerHand} AND reference_id = {hand}");
        Assert.Contains((await ReconcileAsync(db)).Violations, v => v.Check == ReconciliationCheck.PokerHandPostedAsItsRows && v.Subject == hand);
        await world.AsOwnerAsync($"UPDATE ledger.transaction SET reference_id = {hand} WHERE reference_kind = {Platform.Core.Ledger.LedgerReferenceKind.PokerHand} AND reference_id = -{hand}");

        // A plain transfer out of the aces' stack: no table moved it.
        var stack = await db.Ledger.EnsureAccountAsync(Platform.Core.Ledger.AccountKind.PokerSeatStack, aces.Id, Ct);
        await db.Ledger.PostAsync(
            Platform.Core.Ledger.LedgerCommand.Create(
                Platform.Core.Ledger.IdempotencyKey.From("test:stack-out"), Platform.Core.Ledger.TransactionKind.Transfer,
                [new Platform.Core.Ledger.Posting(stack, -1), new Platform.Core.Ledger.Posting(aces.Main, 1)]),
            Ct);
        Assert.Contains((await ReconcileAsync(db)).Violations, v => v.Check == ReconciliationCheck.PokerStackMovesOnlyAtTheTables);
    }

    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db)
    {
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), new RecordingLogger<LedgerReconciler>()).RunAsync(Ct);
    }
}
