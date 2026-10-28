using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Lô Đề's draws in the ledger compaction and the statistics (V131): over 30 days they go as Rồng Hổ's rounds do — whole,
/// with their tickets, every ledger transaction that names them and their escrow — and the newest draw of EACH stream is
/// kept. Not one balance moves and not one player's lifetime changes by a coin: what a settled draw's tickets cost and got
/// back, and what a voided one gave back, is in the statistics before the detail goes. A request sent again after its draw
/// is gone moves nothing (docs/THIET-KE-P7B.md §3).
/// </summary>
public sealed class LoDeCompactionTests(PostgresFixture fixture)
{
    private const short Lo2 = 1;
    private const short DeDacBiet = 9;

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lo_De_draws_over_thirty_days_go_whole_each_stream_s_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var lode = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await lode.LeaseAsync(cancellationToken: Ct);
        var a = await lode.Players.PlayerAsync(100_000, Ct);
        var b = await lode.Players.PlayerAsync(100_000, Ct);

        // The one-minute stream: a settled draw (a's lô 75 twice back; b's đề lost), a voided one (both refunded), one nobody
        // bought, and the newest, settled: kept. The three-minute stream: its one draw, the newest of its own: kept.
        var aSettled = LoDeWorld.Order(a, 0, Lo2, 1_000, 27_000, "75");
        var settled = await SettledAsync(lode, lease, 751, "60", aSettled, LoDeWorld.Order(b, 0, DeDacBiet, 2_000, 2_000, "99"));
        var voided = await lode.OpenAsync(lease, LoDeWorld.Plan(752, "60"), Ct);
        Assert.True((await lode.Store.SellAsync(LoDeWorld.Order(a, voided.Id, DeDacBiet, 3_000, 3_000, "11"), Ct)).IsSold);
        Assert.True((await lode.Store.SellAsync(LoDeWorld.Order(b, voided.Id, Lo2, 1_000, 27_000, "22"), Ct)).IsSold);
        Assert.True(await lode.Store.VoidAsync(lease, voided.Id, Ct));
        var empty = await SettledAsync(lode, lease, 753, "60");
        var newest = await SettledAsync(lode, lease, 754, "60", LoDeWorld.Order(a, 0, DeDacBiet, 1_000, 1_000, "75"));
        var otherStream = await SettledAsync(lode, lease, 251, "180", LoDeWorld.Order(b, 0, DeDacBiet, 1_000, 1_000, "45"));

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Lô Đề: game 303's draws of a and b.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 303 "), StringComparison.Ordinal));
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{b.Id} 303 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.LoDeDraw);
        Assert.Equal("lode", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.lode_draw"]);
        Assert.Equal(4L, compacted.RowsDeleted["game.lode_ticket"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only each stream's newest draw is left, with its own tickets, transactions and escrow; nothing of the three compacted.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{newest.Id},{otherStream.Id}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.lode_draw"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
        var gone = string.Create(CultureInfo.InvariantCulture, $"{settled.Id}, {voided.Id}, {empty.Id}");
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LoDeDraw} AND reference_id IN ({gone})"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.LoDeDrawEscrow} AND owner_id IN ({gone})"));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LoDeDraw} AND reference_id = {newest.Id}"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Sent again, under its own request id: a's sale of the settled draw finds no draw, before any account is touched;
        // the settlement and the void of a draw that is gone apply to nothing.
        var balanceOfA = await lode.BalanceAsync(a.Main, Ct);
        var again = await lode.Store.SellAsync(aSettled with { DrawId = settled.Id }, Ct);
        Assert.Equal(LoDeSaleRefusal.NoSuchDraw, again.Refusal);
        Assert.False(await lode.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await lode.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(balanceOfA, await lode.BalanceAsync(a.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.LoDeDrawEscrow} AND owner_id IN ({gone})"));
        Assert.Equal(balances, await world.BalancesAsync());
    }

    /// <summary>
    /// Draw <paramref name="sequence"/> of <paramref name="stream"/>, its tickets sold (each order's draw id set here), closed on
    /// the 28 October sheet and settled. The orders keep their request ids: a test sends one again.
    /// </summary>
    private static async Task<LoDeDrawRecord> SettledAsync(
        LoDeWorld world, LoDeLease lease, int sequence, string stream, params LoDeTicketOrder[] orders)
    {
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(sequence, stream), Ct);
        foreach (var order in orders)
        {
            Assert.True((await world.Store.SellAsync(order with { DrawId = draw.Id }, Ct)).IsSold);
        }

        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));
        return draw;
    }
}
