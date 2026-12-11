using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// What a batch refuses to compact, and what keeps a later run from being blocked (P7b review, findings F1, F2, M1). The
/// reconciliation that runs before a compaction checks the ENDED rounds of Tài Xỉu and Sicbo only through their
/// settlement and void: a round whose other transactions do not move money as its rows say reconciles clean — and a
/// compaction would delete the evidence, for good. So the batch itself checks, before it deletes anything, the three
/// things the reconciliation after it would otherwise find too late (ledger.compact_rounds, LDG08). A refused batch stops
/// its kind alone: the run goes on with the other kinds and ends partly, naming it and what the batch said (B3, V557).
/// </summary>
public sealed class CompactionGuardTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// F1 (a): a bet that took 1,000 of Tài's stake from Xỉu instead — every total still right, every balance still the sum
    /// of its entries — is not what the positions say. The batch names the player, both amounts and the round; nothing goes.
    /// </summary>
    [Fact]
    public async Task A_round_whose_players_were_not_debited_and_credited_as_its_positions_say_is_not_compacted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var bet = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"SELECT id FROM ledger.transaction WHERE reference_kind = 2 AND reference_id = {world.TaiXiuSettled} AND kind = 20"));
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            UPDATE ledger.entry SET amount = -4000, balance_after = balance_after + 1000 WHERE transaction_id = {bet} AND account_id = {world.Tai.Main.Value};
            UPDATE ledger.entry SET amount = -4000, balance_after = balance_after - 1000 WHERE transaction_id = {bet} AND account_id = {world.Xiu.Main.Value};
            UPDATE ledger.account SET balance = balance + 1000 WHERE id = {world.Tai.Main.Value};
            UPDATE ledger.account SET balance = balance - 1000 WHERE id = {world.Xiu.Main.Value};
            """));
        await world.AgeAsync(Forty);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        var refused = await RefusedAsync(world);

        Assert.StartsWith("LDG08 ", refused, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"player {world.Tai.Id}, game 100"), refused, StringComparison.Ordinal);
        Assert.Contains("debited its main account 4000 and credited it 7940", refused, StringComparison.Ordinal);
        Assert.Contains("5000 staked and 7940 returned", refused, StringComparison.Ordinal);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), refused, StringComparison.Ordinal);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.compaction_batch WHERE reference_kind = 2"));
    }

    /// <summary>
    /// F1 (b): coins minted against a round — a coin_issue that references it — are never compacted with it: minting stays
    /// recognisable (V002). The batch names the round and the transaction.
    /// </summary>
    [Fact]
    public async Task Coins_minted_against_a_round_are_not_compacted_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("compaction:minted-against-a-round"),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -500), new Posting(world.Tai.Main, 500)],
                new LedgerReference(LedgerReferenceKind.GameRound, world.TaiXiuSettled)),
            Ct);
        await world.AgeAsync(Forty);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        var refused = await RefusedAsync(world);

        Assert.StartsWith("LDG08 ", refused, StringComparison.Ordinal);
        Assert.Contains("coin_issuance", refused, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"round {world.TaiXiuSettled}"), refused, StringComparison.Ordinal);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// F1 (c): a transaction of a kind a round never posts — here a transfer between two house accounts that names a Tài
    /// Xỉu round — touches no player and no escrow: no other check sees it. The batch names it and its kind.
    /// </summary>
    [Fact]
    public async Task A_transaction_of_a_kind_no_round_posts_is_not_compacted_with_the_round_it_names()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var capital = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var promo = await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("compaction:transfer-naming-a-round"),
                TransactionKind.Transfer,
                [new Posting(capital, -10), new Posting(promo, 10)],
                new LedgerReference(LedgerReferenceKind.GameRound, world.TaiXiuSettled)),
            Ct);
        await world.AgeAsync(Forty);
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        var refused = await RefusedAsync(world);

        Assert.StartsWith("LDG08 ", refused, StringComparison.Ordinal);
        Assert.Contains("of kind 1", refused, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"round {world.TaiXiuSettled}"), refused, StringComparison.Ordinal);
        Assert.Contains(world.TaiXiuSettled.ToString(CultureInfo.InvariantCulture), await world.RoundsLeftAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// F2: a game whose newest round ended over 30 days ago — kept by the last run — opens a round again. That kept round is
    /// no longer the newest, but nothing was wrong with the run that kept it: the reconciliation stays clean, and the next
    /// run compacts it.
    /// </summary>
    [Fact]
    public async Task A_game_that_opens_a_round_again_after_a_month_idle_does_not_block_the_next_compaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);

        var resumed = await world.TaiXiu.OpenAsync(world.TaiXiuLease, Ct);

        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
        var next = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(next.Verdict == CompactionVerdict.Done, $"{next.Verdict} {next.Refusal} {string.Join(" | ", next.Before?.FirstBooksViolations ?? [])}");
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"taixiu {resumed.Id} | sicbo {world.SicboNewest} | cards {world.CardPlaying}"),
            await world.RoundsLeftAsync());
    }

    /// <summary>
    /// M1: a bet batch sent again for a compacted round opens the round's escrow before its transaction is refused (the
    /// round stores do). Empty, with no entry, of a round that is gone, it is a trace, not a fault: no violation of the
    /// books — the next run sweeps it. An orphan escrow with money or entries stays a violation (RoundOrphansSql).
    /// </summary>
    [Fact]
    public async Task An_empty_escrow_a_late_bet_reopened_for_a_compacted_round_is_swept_by_the_next_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        await OutcomeOf(() => world.TaiXiu.Store.PostBetBatchAsync(world.TaiXiuSettledBets, Ct));
        await OutcomeOf(() => world.Sicbo.Store.PostBetBatchAsync(world.SicboSettledBets, Games.Sicbo.GateLimits.Measured, Ct));
        const string Orphans = """
            SELECT count(*) FROM ledger.account AS a
             WHERE (a.kind = 20 AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = a.owner_id))
                OR (a.kind = 21 AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = a.owner_id))
            """;
        Assert.Equal(2L, await db.ScalarAsync<long>(Orphans));

        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
        var next = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(next.Verdict == CompactionVerdict.Done, $"{next.Verdict} {next.Refusal} {string.Join(" | ", next.Before?.FirstBooksViolations ?? [])}");
        Assert.Equal(0L, await db.ScalarAsync<long>(Orphans));

        // With money in it, an orphan escrow is a fault the sweep never touches.
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, world.TaiXiuSettled, Ct);
        await db.Ledger.PostAsync(OutboxTestSupport.Transfer("compaction:orphan-escrow-with-money", world.Tai.Main, escrow, 100), Ct);
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound && v.Subject == world.TaiXiuSettled);
        Assert.Equal(CompactionVerdict.Refused, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        Assert.Equal(1L, await db.ScalarAsync<long>(Orphans));
    }

    private static async Task<object?> OutcomeOf<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ex;
        }
    }

    /// <summary>
    /// The run over the world: the Tài Xỉu rounds stopped — their batch refused — and nothing else, so the run ended partly, not
    /// finished. What the batch said, as the summary names it.
    /// </summary>
    private static async Task<string> RefusedAsync(CompactionWorld world)
    {
        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(
            summary.Verdict == CompactionVerdict.DonePartly,
            $"{summary.Verdict} {summary.Refusal} {string.Join(" | ", summary.Compacted.Select(kind => $"{kind.Game} {kind.Failed}"))}");
        Assert.Null(summary.CompactedUntil);
        var stopped = Assert.Single(summary.FailedKinds);
        Assert.Equal("taixiu", stopped.Game);
        Assert.Equal(0, stopped.Batches);
        return stopped.Failed!;
    }
}
