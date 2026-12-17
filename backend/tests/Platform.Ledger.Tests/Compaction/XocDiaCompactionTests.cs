using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XocDia;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Xóc Đĩa's rounds in the ledger compaction and the statistics (V024): over 30 days they go as Sicbo's do - whole, with
/// their bets, gate totals, positions, every ledger transaction that names them and their escrow - but the newest round of
/// EACH ROOM is kept: six tables play at once, each numbering its own rounds and opening its next from its own newest
/// (XocDiaRoundStore.OpenAsync). A room whose newest round is older than every round of another room keeps it all the same.
/// Not one balance moves and not one player's lifetime changes by a coin. A request of a compacted round sent again after it -
/// a bet batch under its own key, the close, the settlement, the freeze, the void - moves no money (THIET-KE-P7B §3).
/// </summary>
public sealed class XocDiaCompactionTests(PostgresFixture fixture)
{
    private const int FourRed = 0;
    private const int Even = 2;
    private const int Odd = 5;

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Xoc_Dia_rounds_over_thirty_days_go_whole_and_each_rooms_newest_stays_however_old()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var xocDia = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await xocDia.LeaseAsync(cancellationToken: Ct);
        var a = await xocDia.Players.PlayerAsync(1_000_000, Ct);
        var b = await xocDia.Players.PlayerAsync(1_000_000, Ct);

        // The 1K table first: two settled rounds, the second its newest - older than every round of the 100 table.
        var (table1KOld, table1KOldBets) = await PlaySettledAsync(xocDia, lease, XocDiaWorld.Table1K, a, b);
        var (table1KNewest, _) = await PlaySettledAsync(xocDia, lease, XocDiaWorld.Table1K, a, b);
        // Then the 100 table: a settled round, a voided one (every stake back), and its newest.
        var (table100Settled, table100SettledBets) = await PlaySettledAsync(xocDia, lease, XocDiaWorld.Table100, a, b);
        var table100Voided = await xocDia.BettingAsync(lease, XocDiaWorld.Table100, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var table100VoidedBets = XocDiaWorld.Batch(table100Voided.Id, XocDiaWorld.Request(a, (Even, 4_000)), XocDiaWorld.Request(b, (Odd, 6_000)));
        await xocDia.Store.PostBetBatchAsync(table100VoidedBets, Ct);
        Assert.True(await xocDia.Store.FreezeForVoidAsync(lease, table100Voided.Id, Ct));
        Assert.True(await xocDia.Store.VoidAsync(lease, table100Voided.Id, Ct));
        await xocDia.ShiftAsync(table100Voided.Id, TimeSpan.FromSeconds(120), Ct);
        var (table100Newest, _) = await PlaySettledAsync(xocDia, lease, XocDiaWorld.Table100, a, b);
        Assert.True(table1KNewest.Id < table100Settled.Id);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} {XocDiaWorld.GameId} "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.XocDiaRound);
        Assert.Equal("xocdia", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.xocdia_round"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Each room keeps its newest round - the 1K table's although it is older than all of the 100 table's - with its own
        // transactions; nothing of the three compacted is left, escrows included.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{table1KNewest.Id},{table100Newest.Id}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.xocdia_round"));
        long[] gone = [table1KOld.Id, table100Settled.Id, table100Voided.Id];
        var goneList = string.Join(", ", gone.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XocDiaRound} AND reference_id IN ({goneList})
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XocDiaRoundEscrow} AND owner_id IN ({goneList})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // A second run finds nothing more: the horizon check asks per room, so neither kept round is "overdue".
        var again = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(again.Verdict == CompactionVerdict.Done, again.Refusal ?? string.Join("; ", again.After?.FirstBooksViolations ?? []));
        Assert.Null(again.RunId);
        Assert.DoesNotContain(again.Compacted, kind => kind.Rounds > 0);

        // Every request the store took for the three compacted rounds, sent again as it was - each batch under its own key, which
        // went with its round: still no coin moves. Last, so that the second run above had nothing to sweep.
        var transactions = await world.TransactionsAsync();
        var keptEscrowsSql = string.Create(CultureInfo.InvariantCulture, $"""
            SELECT coalesce(string_agg(owner_id || ' ' || balance, ',' ORDER BY owner_id), '') FROM ledger.account
             WHERE kind = {(short)AccountKind.XocDiaRoundEscrow} AND owner_id NOT IN ({goneList})
            """);
        var keptEscrows = await db.ScalarAsync<string>(keptEscrowsSql);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{table1KNewest.Id} 0,{table100Newest.Id} 0"), keptEscrows);
        foreach (var bets in new[] { table1KOldBets, table100SettledBets, table100VoidedBets })
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => xocDia.Store.PostBetBatchAsync(bets, Ct));
            Assert.Contains("does not exist", refused.Message, StringComparison.Ordinal);
        }

        foreach (var settled in new[] { table1KOld, table100Settled })
        {
            Assert.False(await xocDia.Store.CloseAsync(lease, settled.Id, Ct));
            Assert.False(await xocDia.Store.SettleAsync(lease, settled.Id, Ct));
        }

        Assert.False(await xocDia.Store.FreezeForVoidAsync(lease, table100Voided.Id, Ct));
        Assert.False(await xocDia.Store.VoidAsync(lease, table100Voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(keptEscrows, await db.ScalarAsync<string>(keptEscrowsSql));
        // The only trace: the empty escrow each batch opened before its round was read (XocDiaRoundStore.PostBetBatchAsync ensures
        // it first) - told, not a fault of the books; the next run sweeps it.
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.Equal(
            gone.Order(),
            report.Notices.Where(n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal)).Select(n => n.Subject!.Value).Order());
    }

    /// <summary>
    /// One round of <paramref name="room"/> played to its settlement (four red: a wins on 4 Đỏ and Chẵn, b loses on Lẻ); with the
    /// batch its bets came in, the very one to send again.
    /// </summary>
    private static async Task<(XocDiaRoundRecord Round, XocDiaBetBatch Bets)> PlaySettledAsync(
        XocDiaWorld world, XocDiaLease lease, short room, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, room, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        var bets = XocDiaWorld.Batch(round.Id, XocDiaWorld.Request(a, (FourRed, 1_000), (Even, 2_000)), XocDiaWorld.Request(b, (Odd, 3_000)));
        await world.Store.PostBetBatchAsync(bets, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(120), Ct);
        return (round, bets);
    }
}
