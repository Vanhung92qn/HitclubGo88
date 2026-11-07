using System.Globalization;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Chắn's reconciliation (docs/THIET-KE-CHAN.md §11): rounds played as the store plays them reconcile clean; each check goes red on the fault it
/// guards — a seat's stored net that its cards do not give, a round's transaction that moves a stranger's money, an ended round's escrow left
/// with money in it, a live round whose escrow does not hold its holds.
/// </summary>
public sealed class ChanReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_played_by_the_store_reconcile_clean_and_each_check_sees_its_fault()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var world = await ChanWorld.CreateAsync(db, Ct);
        var (owner, other, won) = await ChanRounds.HeavenWinAsync(world, 2, 1_000);
        var voided = await ChanRounds.VoidedAsync(world, 2, 5_000);
        var (_, _, _, live) = await ChanRounds.StartedAsync(world, 2, 2_000, new Games.Chan.CryptoRandomSource());
        Assert.Empty(Chan(await compaction.Reconciler().RunAsync(Ct)));

        // A seat's net its cards do not give, in its row and the round's alike, the ledger left as it was: the round played again says so, and
        // so do the money checks.
        await AsOwnerAsync(db, string.Create(CultureInfo.InvariantCulture, $"UPDATE game.chan_round_seat SET net = net + 100 WHERE round_id = {won} AND place = 1"));
        await AsOwnerAsync(db, string.Create(CultureInfo.InvariantCulture, $"UPDATE game.chan_round SET nets[2] = nets[2] + 100 WHERE id = {won}"));
        var found = Chan(await compaction.Reconciler().RunAsync(Ct));
        Assert.Contains(ReconciliationCheck.ChanRoundGotWhatItsCardsSay, found);
        Assert.Contains(ReconciliationCheck.ChanRoundPaidEachSeatItsNet, found);
        Assert.Contains(ReconciliationCheck.ChanRoundRakeIsTheHouses, found);
        await AsOwnerAsync(db, string.Create(CultureInfo.InvariantCulture, $"UPDATE game.chan_round_seat SET net = net - 100 WHERE round_id = {won} AND place = 1"));
        Assert.Equal(
            new HashSet<ReconciliationCheck> { ReconciliationCheck.ChanRoundGotWhatItsCardsSay, ReconciliationCheck.ChanRoundRakeIsTheHouses },
            Chan(await compaction.Reconciler().RunAsync(Ct)).ToHashSet());
        await AsOwnerAsync(db, string.Create(CultureInfo.InvariantCulture, $"UPDATE game.chan_round SET nets[2] = nets[2] - 100 WHERE id = {won}"));
        Assert.Empty(Chan(await compaction.Reconciler().RunAsync(Ct)));

        // A transaction naming the round that moves a stranger's money; then coins left in an ended round's escrow; then a live round's escrow short.
        var stranger = await world.Players.PlayerAsync(10_000, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:chan:stranger"), TransactionKind.Transfer,
                [new Posting(stranger.Main, -100), new Posting(owner.Main, 100)], new LedgerReference(LedgerReferenceKind.ChanRound, won)),
            Ct);
        found = Chan(await compaction.Reconciler().RunAsync(Ct));
        Assert.Contains(ReconciliationCheck.ChanRoundMovesOnlyItsOwn, found);
        Assert.Contains(ReconciliationCheck.ChanRoundPaidEachSeatItsNet, found);

        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, voided, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:chan:escrow"), TransactionKind.Transfer, [new Posting(other.Main, -50), new Posting(escrow, 50)]),
            Ct);
        Assert.Contains(ReconciliationCheck.ChanEndedRoundEscrowIsEmpty, Chan(await compaction.Reconciler().RunAsync(Ct)));

        var liveEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, live, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:chan:live"), TransactionKind.Transfer, [new Posting(liveEscrow, -1), new Posting(other.Main, 1)]),
            Ct);
        Assert.Contains(ReconciliationCheck.ChanLiveRoundEscrowHoldsItsHolds, Chan(await compaction.Reconciler().RunAsync(Ct)));
    }

    private static List<ReconciliationCheck> Chan(ReconciliationReport report) =>
        [.. report.Violations.Select(violation => violation.Check).Where(check => check.ToString().StartsWith("Chan", StringComparison.Ordinal)).Distinct()];

    /// <summary>A statement as the database's owner, the triggers off (the seat's result is written once by the store).</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string text)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var update = new NpgsqlCommand(text, connection, transaction))
        {
            Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
