using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Operations;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The safes (docs/HOP-DONG-TAI-KHOAN-SANH.md §1): a safe moves only in a transfer of two entries against its owner's own
/// main account. The lobby's moves and the end-to-end harness's (no reference) reconcile clean; a safe reached any other way
/// — through the ledger itself, as a bug would reach it — is reported with its transaction, and nothing else is.
/// </summary>
public sealed class SafeReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_lobbys_moves_and_the_harnesss_transfers_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var safe = new PlayerSafe(db.App, db.Ledger, TimeProvider.System, new RecordingLogger<PlayerSafe>());
        Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Deposit, 4_000, Guid.NewGuid(), Ct));
        Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Withdrawal, 1_500, Guid.NewGuid(), Ct));
        await HarnessPlayerAsync(db);
        var harness = new HarnessTransfer(db.App, db.Ledger, TimeProvider.System);
        await harness.MoveAsync("e2e000000601", HarnessTransferDirection.ToSafe, 700, "key-safe-clean-1", Ct);
        await harness.MoveAsync("e2e000000601", HarnessTransferDirection.ToMain, 200, "key-safe-clean-2", Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The check saw what it judged: four transfers touched safes.
        Assert.Equal(4L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = 2"));
    }

    // "with two more entries": its own pair is there, the right way, and two more entries beside it — only the count of its entries
    // tells (2026-12-14: "in three entries" is told by its amounts too).
    public static TheoryData<string> WrongMoves => new() { "to another player's main", "as a bet", "in three entries", "coins issued into it", "with two more entries" };

    [Theory]
    [MemberData(nameof(WrongMoves))]
    public async Task A_safe_moved_any_other_way_is_reported_with_its_transaction(string wrongMove)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var owner = await world.PlayerAsync(10_000, Ct);
        var other = await world.PlayerAsync(10_000, Ct);
        var third = await world.PlayerAsync(10_000, Ct);
        var ownerSafe = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, owner.Id, Ct);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var safe = new PlayerSafe(db.App, db.Ledger, TimeProvider.System, new RecordingLogger<PlayerSafe>());
        Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(owner.Id, SafeMove.Deposit, 5_000, Guid.NewGuid(), Ct));
        var key = IdempotencyKey.From("wrong:safe:move");
        var command = wrongMove switch
        {
            "to another player's main" => LedgerCommand.Create(key, TransactionKind.Transfer, [new(ownerSafe, -1_000), new(other.Main, 1_000)]),
            "as a bet" => LedgerCommand.Create(key, TransactionKind.Bet, [new(ownerSafe, -1_000), new(owner.Main, 1_000)]),
            "in three entries" => LedgerCommand.Create(key, TransactionKind.Transfer, [new(ownerSafe, -2_000), new(owner.Main, 1_000), new(other.Main, 1_000)]),
            "coins issued into it" => LedgerCommand.Create(key, TransactionKind.CoinIssue, [new(issuance, -1_000), new(ownerSafe, 1_000)]),
            "with two more entries" => LedgerCommand.Create(
                key, TransactionKind.Transfer, [new(ownerSafe, -1_000), new(owner.Main, 1_000), new(other.Main, -500), new(third.Main, 500)]),
            _ => throw new ArgumentOutOfRangeException(nameof(wrongMove), wrongMove, null),
        };
        var wrong = await db.Ledger.PostAsync(command, Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Equal(
            [$"{ReconciliationCheck.SafeMovesOnlyWithItsOwnMain} {wrong.TransactionId}"],
            report.Violations.Select(v => $"{v.Check} {v.Subject}"));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(report.Violations[0].Detail, StringComparison.Ordinal));
    }

    public static TheoryData<string> WrongSafeTransfers => new() { "between two main accounts", "naming another player" };

    /// <summary>
    /// A transaction referenced as a safe move that is not its player's own move (review of step 1, finding 4): the check from
    /// the safes cannot see it — one touches no safe, the other moves a player's own accounts under another player's name.
    /// </summary>
    [Theory]
    [MemberData(nameof(WrongSafeTransfers))]
    public async Task A_safe_move_that_is_not_its_players_own_is_reported_with_its_transaction(string wrongTransfer)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var owner = await world.PlayerAsync(10_000, Ct);
        var other = await world.PlayerAsync(10_000, Ct);
        var ownerSafe = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, owner.Id, Ct);
        var key = IdempotencyKey.From("wrong:safe:transfer");
        var command = wrongTransfer switch
        {
            "between two main accounts" => LedgerCommand.Create(
                key, TransactionKind.Transfer, [new(owner.Main, -1_000), new(other.Main, 1_000)], new LedgerReference(LedgerReferenceKind.SafeTransfer, owner.Id)),
            "naming another player" => LedgerCommand.Create(
                key, TransactionKind.Transfer, [new(owner.Main, -1_000), new(ownerSafe, 1_000)], new LedgerReference(LedgerReferenceKind.SafeTransfer, other.Id)),
            _ => throw new ArgumentOutOfRangeException(nameof(wrongTransfer), wrongTransfer, null),
        };
        var wrong = await db.Ledger.PostAsync(command, Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Equal(
            [$"{ReconciliationCheck.SafeTransferIsItsPlayersOwn} {wrong.TransactionId}"],
            report.Violations.Select(v => $"{v.Check} {v.Subject}"));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(report.Violations[0].Detail, StringComparison.Ordinal));
    }

    /// <summary>A harness player (e2e000000601) as sign-up leaves one: a player row, 10,000 coins on main, an empty safe.</summary>
    private static async Task HarnessPlayerAsync(TestDatabase db)
    {
        await using (var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (601, 1, 'e2e000000601', 'harnessshow', repeat('h', 20), 'harnessb', '601')
            """))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await Accounts.PlayerAsync(db, 601, 10_000, Ct);
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, 601, Ct);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var options = Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) });
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), options, log), log);
    }
}
