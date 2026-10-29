using System.Globalization;
using Games.Baccarat;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Baccarat;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Baccarat's rounds in the ledger compaction and the statistics (V151): over 30 days they go as Rồng Hổ's do — whole, with
/// their bets, gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is
/// kept. Not one balance moves and not one player's lifetime changes by a coin: what a settled round staked and won (a tie's
/// Player and Banker refunds included), and what a voided one gave back, is in the statistics before the detail goes.
/// </summary>
public sealed class BaccaratCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Baccarat_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var baccarat = await BaccaratWorld.CreateAsync(db, Ct);
        var lease = await baccarat.LeaseAsync(cancellationToken: Ct);
        var a = await baccarat.Players.PlayerAsync(100_000, Ct);
        var b = await baccarat.Players.PlayerAsync(100_000, Ct);

        // A settled tie (refunds and a tie win), a voided round (both stakes back), and the newest, settled: kept.
        var settled = await PlaySettledAsync(baccarat, lease, BaccaratWorld.Deal("3h 4c", "2d 5s"), a, b);
        var voided = await baccarat.BettingAsync(lease, BaccaratWorld.Deal("4h 5d", "Ks 7c"), Ct);
        await baccarat.BetAsync(voided.Id, Ct, BaccaratWorld.Request(a, 1, (Gate.Banker, 4_000)), BaccaratWorld.Request(b, 1, (Gate.BankerPair, 6_000)));
        Assert.True(await baccarat.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await baccarat.Store.VoidAsync(lease, voided.Id, Ct));
        await baccarat.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlaySettledAsync(baccarat, lease, BaccaratWorld.Deal("2c 3d", "4h 4s"), a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Baccarat: game 420's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 420 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BaccaratRound);
        Assert.Equal("baccarat", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.baccarat_round"]);
        Assert.True(compacted.RowsDeleted["game.baccarat_bet"] >= 4);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.baccarat_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BaccaratRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.BaccaratRoundEscrow} AND owner_id IN ({settled.Id}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>One round played to its settlement: a on the Player and the tie, b on the Banker.</summary>
    private static async Task<BaccaratRoundRecord> PlaySettledAsync(BaccaratWorld world, BaccaratLease lease, Coup coup, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, coup, Ct);
        await world.BetAsync(round.Id, Ct, BaccaratWorld.Request(a, 1, (Gate.Player, 5_000), (Gate.Tie, 1_000)), BaccaratWorld.Request(b, 1, (Gate.Banker, 3_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }
}
