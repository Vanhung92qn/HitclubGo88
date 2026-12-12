using System.Globalization;
using Games.Xeng;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.Xeng;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Xèng's rounds in the ledger compaction and the statistics (V251): over 30 days they go as Baccarat's do — whole, with their bets,
/// gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is kept. Not one
/// balance moves and not one player's lifetime changes by a coin: what a settled round staked and won and what a voided round gave
/// back is in the statistics before the detail goes. A request of a compacted round sent again after it — a bet batch, the
/// settlement, the freeze, the void — moves no money: the round's absence refuses it.
/// </summary>
public sealed class XengCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Xeng_rounds_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var xeng = await XengWorld.CreateAsync(db, Ct);
        var lease = await xeng.LeaseAsync(cancellationToken: Ct);
        var a = await xeng.Players.PlayerAsync(1_000_000, Ct);
        var b = await xeng.Players.PlayerAsync(1_000_000, Ct);

        // A settled round LUCKY lit for a, a voided one, a settled JACKPOT round, and the newest, settled: kept. The bet batches of
        // the three compacted are kept as sent — their keys, request ids and command ids —, to be sent again.
        var sent = new List<XengBetBatch>();
        var lucky = await PlayAsync(xeng, sent, lease, a, b, RoundResult.Of(9, [Ring.LuckyCell, 6, 9]));
        var voided = await xeng.BettingAsync(lease, Ct);
        await BetAsync(xeng, sent, XengWorld.Batch(voided.Id, XengWorld.Request(a, "c-1", (Gate.Big, 4_000)), XengWorld.Request(b, "c-1", (Gate.Bar, 2_000))));
        Assert.True(await xeng.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await xeng.Store.VoidAsync(lease, voided.Id, Ct));
        await xeng.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var jackpot = await PlayAsync(xeng, sent, lease, a, b, RoundResult.Of(4, [Ring.JackpotCell]));
        var newest = await PlayAsync(xeng, [], lease, a, b, RoundResult.Of(7, [8]));

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Xèng: game 404's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 404 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.XengRound);
        Assert.Equal("xeng", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.xeng_round"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.xeng_round_player"]);
        Assert.Equal(10L, compacted.RowsDeleted["game.xeng_bet"]);
        Assert.Equal(10L, compacted.RowsDeleted["game.xeng_round_gate"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the three compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.xeng_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XengRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XengRoundEscrow} AND owner_id IN ({lucky.Id}, {voided.Id}, {jackpot.Id})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XengRoundEscrow} AND owner_id = {newest.Id}
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every money request of the three sent again: its key went with its round, and the round's absence refuses it. The lease
        // is held as ever, so nothing else refuses the driver's steps.
        var transactions = await world.TransactionsAsync();
        Assert.True(await xeng.Store.RenewLeaseAsync(lease, TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(5, sent.Count);
        foreach (var batch in sent)
        {
            await RefusedAsync(() => xeng.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct));
        }

        Assert.False(await xeng.Store.SettleAsync(lease, lucky.Id, Ct));
        Assert.False(await xeng.Store.SettleAsync(lease, jackpot.Id, Ct));
        Assert.False(await xeng.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.False(await xeng.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Refused before any account is touched: not even an empty escrow comes back to be told.
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>One round played to its settlement on <paramref name="result"/>: a on BAR, Orange and Tai; b on Xiu. Its batches go into <paramref name="sent"/>.</summary>
    private static async Task<XengRoundRecord> PlayAsync(XengWorld world, List<XengBetBatch> sent, XengLease lease, TestPlayer a, TestPlayer b, RoundResult result)
    {
        var round = await world.BettingAsync(lease, Ct);
        await BetAsync(world, sent, XengWorld.Batch(round.Id, XengWorld.Request(a, "c-1", (Gate.Bar, 1_000), (Gate.Big, 2_000)), XengWorld.Request(b, "c-1", (Gate.Small, 5_000))));
        await BetAsync(world, sent, XengWorld.Batch(round.Id, XengWorld.Request(a, "c-2", (Gate.Orange, 3_000))));
        await world.CloseAndSettleOnAsync(lease, round.Id, result, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }

    /// <summary>A batch posted as the world posts its own, and kept in <paramref name="sent"/> as it was sent.</summary>
    private static async Task BetAsync(XengWorld world, List<XengBetBatch> sent, XengBetBatch batch)
    {
        await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);
        sent.Add(batch);
    }

    /// <summary>A request refused because its round is gone: the store throws before it touches an account.</summary>
    private static async Task RefusedAsync(Func<Task> resend) =>
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(resend)).Message, StringComparison.Ordinal);
}
