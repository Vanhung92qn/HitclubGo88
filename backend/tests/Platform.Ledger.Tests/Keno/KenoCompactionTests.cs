using System.Globalization;
using Games.Keno;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// Keno's rounds in the ledger compaction and the statistics (V241): over 30 days they go as Roulette's do — whole, with their side bets,
/// tickets, gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is kept. Not one
/// balance moves and not one player's lifetime changes by a coin: what a settled round staked and won and what a voided round gave back
/// is in the statistics before the detail goes (N3). The players' saved sets belong to no round, and stay. A request of a compacted
/// round sent again after it — a bet batch, a ticket order, the settlement, the freeze, the void — moves no money: the round's
/// absence refuses it.
/// </summary>
public sealed class KenoCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static readonly int[] Total205 = [3, 7, 11, 15, 19, 22, 26, 30, 34, 38];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keno_rounds_over_thirty_days_go_whole_with_their_tickets_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var keno = await KenoWorld.CreateAsync(db, Ct);
        var lease = await keno.LeaseAsync(cancellationToken: Ct);
        var a = await keno.Players.PlayerAsync(100_000, Ct);
        var b = await keno.Players.PlayerAsync(100_000, Ct);

        // A settled round, a voided one with a ticket, and the newest, settled: kept. The bet batches and ticket orders of the two
        // compacted are kept as sent, to be sent again.
        var sent = new Sent(keno);
        var settled = await PlayAsync(keno, sent, lease, a, b);
        var voided = await keno.BettingAsync(lease, Ct);
        await sent.BetAsync(KenoWorld.Batch(voided.Id, KenoWorld.Request(a, 1, (KenoWorld.Tai, 4_000))));
        await sent.BuyAsync(KenoWorld.Order(voided.Id, b, KenoWorld.Line(1, 20_000, 5, 6, 7) with { Save = true }));
        Assert.True(await keno.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await keno.Store.VoidAsync(lease, voided.Id, Ct));
        await keno.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlayAsync(keno, new Sent(keno), lease, a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Keno: game 415's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 415 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.KenoRound);
        Assert.Equal("keno", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.keno_round"]);
        Assert.Equal(3L, compacted.RowsDeleted["game.keno_ticket"]);
        Assert.Equal(2L, compacted.RowsDeleted["game.keno_bet"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted. The saved set stays.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.keno_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.KenoRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.KenoRoundEscrow} AND owner_id IN ({settled.Id}, {voided.Id})
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_ticket WHERE round_id <> {newest.Id}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_saved_set WHERE player_id = {b.Id}"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every money request of the two sent again: its key went with its round, and the round's absence refuses it. The lease is
        // held as ever, so nothing else refuses the driver's steps.
        var transactions = await world.TransactionsAsync();
        Assert.True(await keno.Store.RenewLeaseAsync(lease, TimeSpan.FromMinutes(5), Ct));
        Assert.Equal((2, 3), (sent.Batches.Count, sent.Orders.Count));
        foreach (var batch in sent.Batches)
        {
            await RefusedAsync(() => keno.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct));
        }

        foreach (var order in sent.Orders)
        {
            await RefusedAsync(() => keno.BuyAsync(order, Ct));
        }

        Assert.False(await keno.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await keno.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.False(await keno.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Refused before any account is touched: not even an empty escrow comes back to be told.
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>
    /// One round played to its settlement on balls of total 205: a backs Lẻ and buys [3, 7], b backs Tài and buys [1, 2]. Its batch and
    /// orders go through <paramref name="sent"/>.
    /// </summary>
    private static async Task<KenoRoundRecord> PlayAsync(KenoWorld world, Sent sent, KenoLease lease, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, Ct);
        await sent.BetAsync(KenoWorld.Batch(round.Id, KenoWorld.Request(a, 1, (KenoWorld.Odd, 1_000))));
        await sent.BuyAsync(KenoWorld.Order(round.Id, a, KenoWorld.Line(1, 10_000, 3, 7)));
        await sent.BuyAsync(KenoWorld.Order(round.Id, b, KenoWorld.Line(1, 10_000, 1, 2)));
        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }

    /// <summary>A request refused because its round is gone: the store throws before it touches an account.</summary>
    private static async Task RefusedAsync(Func<Task> resend) =>
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(resend)).Message, StringComparison.Ordinal);

    /// <summary>The bet batches and ticket orders sent to the store, each kept as it was sent: what is sent again once its round is gone.</summary>
    private sealed class Sent(KenoWorld world)
    {
        public List<KenoBetBatch> Batches { get; } = [];

        public List<KenoTicketRequest> Orders { get; } = [];

        public async Task BetAsync(KenoBetBatch batch)
        {
            await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);
            Batches.Add(batch);
        }

        public async Task BuyAsync(KenoTicketRequest order)
        {
            await world.BuyAsync(order, Ct);
            Orders.Add(order);
        }
    }
}
