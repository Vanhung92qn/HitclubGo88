using System.Globalization;
using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.SunRong;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Sun Rồng's rounds in the ledger compaction and the statistics (V231): over 30 days they go as Rồng Hổ's do — whole, with their
/// bets, colour totals, positions, every ledger transaction that names them and their escrow — and the game's newest is kept. Not
/// one balance moves and not one player's lifetime changes by a coin: what a settled round staked and won and what a voided one gave
/// back is in the statistics before the detail goes. A request of a compacted round sent again after it — a bet, the settlement, the
/// freeze, the void — moves no money: the round's absence refuses it.
/// </summary>
public sealed class SunRongCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sun_Rong_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var sunRong = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await sunRong.LeaseAsync(cancellationToken: Ct);
        var a = await sunRong.Players.PlayerAsync(100_000, Ct);
        var b = await sunRong.Players.PlayerAsync(100_000, Ct);

        // A settled round, a voided one (both stakes back), and the newest, settled: kept. The bets of the two compacted are kept as
        // sent, to be sent again.
        var sent = new List<SunRongBetRequest>();
        var settled = await PlaySettledAsync(sunRong, sent, lease, Gem.Red, a, b);
        var voided = await sunRong.OpenAsync(lease, Ct);
        await BetAsync(sunRong, sent, SunRongWorld.Bet(a, voided, (Gem.Blue, 4_000)));
        await BetAsync(sunRong, sent, SunRongWorld.Bet(b, voided, (Gem.Pink, 6_000)));
        Assert.True(await sunRong.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await sunRong.Store.VoidAsync(lease, voided.Id, Ct));
        await sunRong.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlaySettledAsync(sunRong, [], lease, Gem.Green, a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Sun Rồng: game 501's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 501 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SunRongRound);
        Assert.Equal("sunrong", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        // Two requests and the settlement of the one, two requests and the void of the other.
        Assert.Equal(6L, compacted.Transactions);
        Assert.Equal(2L, compacted.RowsDeleted["game.sunrong_round"]);
        Assert.Equal(4L, compacted.RowsDeleted["game.sunrong_round_player"]);
        Assert.Equal(5L, compacted.RowsDeleted["game.sunrong_bet"]);
        Assert.Equal(5L, compacted.RowsDeleted["game.sunrong_round_gate"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.sunrong_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SunRongRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.SunRongRoundEscrow} AND owner_id IN ({settled.Id}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every money request of the two sent again: its key went with its round, and the round's absence refuses it. The lease is
        // held as ever, so nothing else refuses the driver's steps.
        var transactions = await world.TransactionsAsync();
        Assert.True(await sunRong.Store.RenewLeaseAsync(lease, TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(4, sent.Count);
        foreach (var request in sent)
        {
            await RefusedAsync(() => sunRong.Store.PlaceBetAsync(request, Ct));
        }

        Assert.False(await sunRong.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await sunRong.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.False(await sunRong.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Refused before any account is touched: not even an empty escrow comes back to be told.
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>One round played to its settlement on <paramref name="gem"/>: a on Red and Green, b on Yellow. Its requests go into <paramref name="sent"/>.</summary>
    private static async Task<SunRongRoundRecord> PlaySettledAsync(SunRongWorld world, List<SunRongBetRequest> sent, SunRongLease lease, Gem gem, TestPlayer a, TestPlayer b)
    {
        var round = await world.OpenAsync(lease, Ct);
        await BetAsync(world, sent, SunRongWorld.Bet(a, round, (Gem.Red, 5_000), (Gem.Green, 1_000)));
        await BetAsync(world, sent, SunRongWorld.Bet(b, round, (Gem.Yellow, 3_000)));
        await world.CloseAndSettleAsync(lease, round.Id, SunRongWorld.On(gem), Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Result, Ct);
        return round;
    }

    /// <summary>A request taken whole, and kept in <paramref name="sent"/> as it was sent.</summary>
    private static async Task BetAsync(SunRongWorld world, List<SunRongBetRequest> sent, SunRongBetRequest request)
    {
        Assert.True((await world.Store.PlaceBetAsync(request, Ct)).Taken);
        sent.Add(request);
    }

    /// <summary>A request refused because its round is gone: the store throws before it touches an account.</summary>
    private static async Task RefusedAsync(Func<Task> resend) =>
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(resend)).Message, StringComparison.Ordinal);
}
