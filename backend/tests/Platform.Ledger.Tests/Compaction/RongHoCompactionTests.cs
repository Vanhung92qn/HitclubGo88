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
/// refunds included), and what a voided one gave back, is in the statistics before the detail goes.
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
        var settled = await PlaySettledAsync(rongHo, lease, RongHoWorld.Deal("qs", "qh"), a, b);
        var voided = await rongHo.BettingAsync(lease, RongHoWorld.Deal("2s", "3s"), Ct);
        await rongHo.BetAsync(voided.Id, Ct, RongHoWorld.Request(a, 1, (Gate.Tiger, 4_000)), RongHoWorld.Request(b, 1, (Gate.DragonRed, 6_000)));
        Assert.True(await rongHo.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await rongHo.Store.VoidAsync(lease, voided.Id, Ct));
        await rongHo.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlaySettledAsync(rongHo, lease, RongHoWorld.Deal("ks", "9h"), a, b);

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
    }

    /// <summary>One round played to its settlement: a on the Dragon and the tie, b on the Tiger.</summary>
    private static async Task<RongHoRoundRecord> PlaySettledAsync(RongHoWorld world, RongHoLease lease, Coup coup, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, coup, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(a, 1, (Gate.Dragon, 5_000), (Gate.Tie, 1_000)), RongHoWorld.Request(b, 1, (Gate.Tiger, 3_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }
}
