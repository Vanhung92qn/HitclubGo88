using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Chan;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Chắn's rounds in the ledger compaction and the statistics (V321, docs/THIET-KE-CHAN.md §11): over 30 days they go whole — their moves,
/// seats, every ledger transaction that names them and their escrow — and the game's newest is kept; an empty escrow of a round never written
/// (a hold refused under its lock) is swept. Not one balance moves and not one player's lifetime changes by a coin when the detail goes.
/// </summary>
public sealed class ChanCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chan_rounds_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var chan = await ChanWorld.CreateAsync(db, Ct);

        // A win as dealt (paid, raked), a draw by the clock (every hold back), a void; then the newest, at another table — kept.
        var (owner, other, won) = await ChanRounds.HeavenWinAsync(chan, 2, 1_000);
        var drawn = await ChanRounds.DrawnAsync(chan, 2, 2_000);
        var voided = await ChanRounds.VoidedAsync(chan, 2, 5_000);
        var (_, _, newest) = await ChanRounds.HeavenWinAsync(chan, 1, 1_000);
        var orphan = await db.Ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, newest + 1_000, Ct);
        var moves = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM game.chan_move WHERE round_id IN ({won}, {drawn}, {voided})"));
        Assert.True(moves > 20, $"{moves} moves");

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();

        // The winner: 4 × 1,000 less 2 % — its hold of 20,000 back with 3,920; the loser its 4,000 lost.
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{owner.Id} 408 1 0 20000 0 0 3920 0 80 1000"), lifetimes);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{other.Id} 408 1 0 20000 0 0 0 4000 0 1000"), lifetimes);
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.True(summary.OrphanEscrowsSwept >= 1);
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.ChanRound);
        Assert.Equal("chan", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.chan_round"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.chan_round_seat"]);
        Assert.Equal(moves, compacted.RowsDeleted["game.chan_move"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the three compacted, nor the orphan.
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.chan_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.ChanRound} AND reference_id <> {newest}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.ChanRoundEscrow} AND (owner_id IN ({won}, {drawn}, {voided}) OR id = {orphan})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.ChanRoundEscrow} AND owner_id = {newest}
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }
}
