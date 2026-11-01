using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Aviator's rounds in the ledger compaction and the statistics (V201): over 30 days they go whole, with their bets, every ledger
/// transaction that names them, cash-outs included, and their escrow; the game's newest is kept. Not one balance moves and not one
/// player's lifetime changes by a coin.
/// </summary>
public sealed class AviatorCompactionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Aviator_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var aviator = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await aviator.LeaseAsync(cancellationToken: Ct);
        var a = await aviator.Players.PlayerAsync(100_000, Ct);
        var b = await aviator.Players.PlayerAsync(100_000, Ct);

        // A settled round with a hand's cash-out, an automatic one and a lost one; then a round voided in the air; then the newest.
        var settled = await PlaySettledAsync(aviator, lease, a, b);
        var voided = await aviator.OpenAsync(lease, Ct);
        await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(a, 1, 4_000), Ct);
        await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(b, 1, 3_000), Ct);
        await aviator.LiftAsync(lease, voided.Id, 900, flownMs: 2_000, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await aviator.Store.CashOutAsync(a.Id, 1, Ct)).Fate);
        await using (var expire = db.Admin.CreateCommand("UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = 506"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await aviator.LeaseAsync("host-b", Ct);
        Assert.True(await aviator.Store.FreezeAbsentAsync(successor, voided.Id, Ct));
        Assert.True(await aviator.Store.VoidAsync(successor, voided.Id, Ct));
        await aviator.ShiftAsync(voided.Id, TimeSpan.FromSeconds(5), Ct);
        var newest = await PlaySettledAsync(aviator, successor, a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 506 "), StringComparison.Ordinal));
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.AviatorRound);
        Assert.Equal("aviator", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.aviator_round"]);
        Assert.True(compacted.RowsDeleted["game.aviator_bet"] >= 5);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.aviator_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.AviatorRound} AND reference_id <> {newest}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.AviatorRoundEscrow} AND owner_id IN ({settled}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>One round played to its crash: a by hand and automatically, b lost.</summary>
    private static async Task<long> PlaySettledAsync(AviatorWorld world, AviatorLease lease, TestPlayer a, TestPlayer b)
    {
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(a, 1, 5_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(a, 2, 1_001, 150), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(b, 1, 2_000), Ct);
        await world.LiftAsync(lease, round.Id, 300, flownMs: 2_000, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await world.Store.CashOutAsync(a.Id, 1, Ct)).Fate);
        await world.CrashAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        return round.Id;
    }
}
