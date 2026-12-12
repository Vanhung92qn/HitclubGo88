using System.Globalization;
using Games.RongHo;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.RongHo;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Rồng Hổ's rounds in the ledger compaction and the statistics (V101): over 30 days they go as Bầu Cua's do — whole, with
/// their bets, gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is
/// kept. Not one balance moves and not one player's lifetime changes by a coin: what a settled round staked and won (a tie's
/// refunds included), and what a voided one gave back, is in the statistics before the detail goes. A request of a compacted
/// round sent again after it — a bet batch under its own key, the close, the settlement, the freeze, the void — moves no money
/// (THIET-KE-P7B §3).
/// </summary>
public sealed class RongHoCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rong_Ho_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var rongHo = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await rongHo.LeaseAsync(cancellationToken: Ct);
        var a = await rongHo.Players.PlayerAsync(100_000, Ct);
        var b = await rongHo.Players.PlayerAsync(100_000, Ct);

        // A settled tie (refunds and a tie win), a voided round (both stakes back), and the newest, settled: kept.
        var (settled, settledBets) = await PlaySettledAsync(rongHo, lease, RongHoWorld.Deal("qs", "qh"), a, b);
        var voided = await rongHo.BettingAsync(lease, RongHoWorld.Deal("2s", "3s"), Ct);
        var voidedBets = RongHoWorld.Batch(voided.Id, RongHoWorld.Request(a, 1, (Gate.Tiger, 4_000)), RongHoWorld.Request(b, 1, (Gate.DragonRed, 6_000)));
        await rongHo.Store.PostBetBatchAsync(voidedBets, GateLimits.Default, Ct);
        Assert.True(await rongHo.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await rongHo.Store.VoidAsync(lease, voided.Id, Ct));
        await rongHo.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var (newest, _) = await PlaySettledAsync(rongHo, lease, RongHoWorld.Deal("ks", "9h"), a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Rồng Hổ: game 507's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 507 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.RongHoRound);
        Assert.Equal("rongho", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.rongho_round"]);
        Assert.True(compacted.RowsDeleted["game.rongho_bet"] >= 4);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.rongho_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RongHoRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.RongHoRoundEscrow} AND owner_id IN ({settled.Id}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request the store took for the two compacted rounds, sent again as it was — each batch under its own key, which
        // went with its round: still no coin moves. A batch reads its round before anything (EnsureOwnRoundAsync), so not even
        // an escrow is opened again; the settlement pays the round's jackpot shares first, and these rounds never popped.
        var transactions = await world.TransactionsAsync();
        var escrowsSql = string.Create(CultureInfo.InvariantCulture, $"""
            SELECT coalesce(string_agg(owner_id || ' ' || balance, ',' ORDER BY owner_id), '') FROM ledger.account WHERE kind = {(short)AccountKind.RongHoRoundEscrow}
            """);
        var escrows = await db.ScalarAsync<string>(escrowsSql);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{newest.Id} 0"), escrows);
        foreach (var bets in new[] { settledBets, voidedBets })
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => rongHo.Store.PostBetBatchAsync(bets, GateLimits.Default, Ct));
            Assert.Contains("does not exist", refused.Message, StringComparison.Ordinal);
        }

        Assert.False(await rongHo.Store.CloseAsync(lease, settled.Id, Ct));
        Assert.False(await rongHo.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await rongHo.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.False(await rongHo.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(escrows, await db.ScalarAsync<string>(escrowsSql));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// One round played to its settlement: a on the Dragon and the tie, b on the Tiger; with the batch its bets came in, the very
    /// one to send again.
    /// </summary>
    private static async Task<(RongHoRoundRecord Round, RongHoBetBatch Bets)> PlaySettledAsync(RongHoWorld world, RongHoLease lease, Coup coup, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, coup, Ct);
        var bets = RongHoWorld.Batch(round.Id, RongHoWorld.Request(a, 1, (Gate.Dragon, 5_000), (Gate.Tie, 1_000)), RongHoWorld.Request(b, 1, (Gate.Tiger, 3_000)));
        await world.Store.PostBetBatchAsync(bets, GateLimits.Default, Ct);
        await world.CloseAndSettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return (round, bets);
    }
}
