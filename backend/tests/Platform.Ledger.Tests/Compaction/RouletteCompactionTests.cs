using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Roulette;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Roulette's rounds in the ledger compaction and the statistics (V191): over 30 days they go as Baccarat's do — whole, with their
/// bets, cancels, gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is kept.
/// Not one balance moves and not one player's lifetime changes by a coin: what a settled round staked and won, what a cancel gave
/// back and what a voided round gave back is in the statistics before the detail goes.
/// </summary>
public sealed class RouletteCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Roulette_rounds_over_thirty_days_go_whole_with_their_cancels_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var roulette = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await roulette.LeaseAsync(cancellationToken: Ct);
        var a = await roulette.Players.PlayerAsync(100_000, Ct);
        var b = await roulette.Players.PlayerAsync(100_000, Ct);

        // A settled round with a cancel and a bet after it, a round whose only bet was cancelled, a voided one with a cancel, and
        // the newest, settled: kept.
        var settled = await PlayAsync(roulette, lease, a, b, number: 17);
        var cancelledOnly = await roulette.BettingAsync(lease, Ct);
        await roulette.BetAsync(cancelledOnly.Id, Ct, RouletteWorld.Request(a, 1, (RouletteWorld.Red, 7_000)));
        await roulette.Store.CancelBetsAsync(RouletteWorld.Cancel(cancelledOnly.Id, a), Ct);
        await roulette.CloseAndSettleOnAsync(lease, cancelledOnly.Id, 1, Ct);
        await roulette.ShiftAsync(cancelledOnly.Id, TimeSpan.FromSeconds(10), Ct);
        var voided = await roulette.BettingAsync(lease, Ct);
        await roulette.BetAsync(voided.Id, Ct, RouletteWorld.Request(a, 1, (1, 4_000)), RouletteWorld.Request(b, 1, (2, 2_000)));
        await roulette.Store.CancelBetsAsync(RouletteWorld.Cancel(voided.Id, b), Ct);
        Assert.True(await roulette.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await roulette.Store.VoidAsync(lease, voided.Id, Ct));
        await roulette.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlayAsync(roulette, lease, a, b, number: 2);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Roulette: game 427's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 427 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.RouletteRound);
        Assert.Equal("roulette", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.roulette_round"]);
        Assert.Equal(3L, compacted.RowsDeleted["game.roulette_cancel"]);
        Assert.True(compacted.RowsDeleted["game.roulette_bet"] >= 5);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the three compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.roulette_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RouletteRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.RouletteRoundEscrow} AND owner_id IN ({settled.Id}, {cancelledOnly.Id}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>One round played to its settlement: a cancels a first bet then bets again, b stays.</summary>
    private static async Task<RouletteRoundRecord> PlayAsync(RouletteWorld world, RouletteLease lease, TestPlayer a, TestPlayer b, int number)
    {
        var round = await world.BettingAsync(lease, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(a, 1, (RouletteWorld.Red, 3_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, a), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(a, 2, (Gates(number), 1_000)), RouletteWorld.Request(b, 1, (RouletteWorld.Black, 5_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, number, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }

    private static int Gates(int number) => global::Games.Roulette.Gates.StraightOf(number);
}
