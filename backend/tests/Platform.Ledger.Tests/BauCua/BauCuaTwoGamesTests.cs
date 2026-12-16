using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Two Bầu Cua versions on one database (CLAUDE.md, a game's family and its versions): FourReels (2012) and Bonus (3012) share
/// the family's tables, kinds and reconciler, each through its own store, and neither ever reads or writes the other's rows — the
/// guarantee the store's game id carries. Their rounds live side by side and the same players bet in both.
/// </summary>
public sealed class BauCuaTwoGamesTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;

    // Deer, fish and shrimp show once each (each pays 2x); gourd, rooster and crab show on no die (they lose).
    private static readonly Dice OneEach = new(Animal.Deer, Animal.Fish, Animal.Shrimp);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_versions_play_side_by_side_each_through_its_own_store_and_neither_moves_the_others_rows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var fourReels = await BauCuaWorld.CreateAsync(db, Ct);
        // No round of it closes here: no cell is drawn.
        var bonus = await BauCuaBonusStoreTests.BonusWorldAsync(db, new BonusSetting(BauCuaBonusStoreTests.TwoCells), new BauCuaBonusStoreTests.ScriptedDraws());
        var lease2012 = await fourReels.LeaseAsync(cancellationToken: Ct);
        var lease3012 = await bonus.LeaseAsync(cancellationToken: Ct);
        var a = await fourReels.Players.PlayerAsync(500_000, Ct);
        var b = await fourReels.Players.PlayerAsync(500_000, Ct);

        // One live round each, side by side, each numbered by its own game and each its store's latest.
        var round2012 = await fourReels.BettingAsync(lease2012, OneEach, Ct);
        var round3012 = await bonus.BettingAsync(lease3012, OneEach, Ct);
        Assert.Equal("2012:1,3012:1", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || gn, ',' ORDER BY game_id) FROM game.baucua_round"));
        Assert.Equal(round2012.Id, (await fourReels.Store.ReadLatestRoundAsync(Ct))!.Id);
        Assert.Equal(round3012.Id, (await bonus.Store.ReadLatestRoundAsync(Ct))!.Id);

        // A store takes no bet for the other game's round, and the attempt leaves that round nothing — not even an escrow.
        var cross = await Assert.ThrowsAsync<InvalidOperationException>(() => bonus.BetAsync(round2012.Id, Ct, BauCuaWorld.Request(a, 9, (Deer, 1_000))));
        Assert.Contains("is game 2012's", cross.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fourReels.BetAsync(round3012.Id, Ct, BauCuaWorld.Request(b, 9, (Gourd, 1_000))));
        Assert.Null(await fourReels.EscrowAsync(round2012.Id, Ct));
        Assert.Null(await bonus.EscrowAsync(round3012.Id, Ct));
        Assert.Equal(500_000, await fourReels.BalanceAsync(a.Main, Ct));
        Assert.Equal(500_000, await fourReels.BalanceAsync(b.Main, Ct));

        // The same players bet in both: each round's escrow holds its own bets.
        await fourReels.BetAsync(round2012.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 10_000)), BauCuaWorld.Request(b, 1, (Gourd, 5_000)));
        await bonus.BetAsync(round3012.Id, Ct, BauCuaWorld.Request(a, 1, (Gourd, 20_000)), BauCuaWorld.Request(b, 1, (Deer, 7_000)));
        Assert.Equal(15_000, await fourReels.EscrowAsync(round2012.Id, Ct));
        Assert.Equal(27_000, await bonus.EscrowAsync(round3012.Id, Ct));

        // One game's lease moves none of the other's rounds: through the other's store or through its own.
        await fourReels.ShiftAsync(round2012.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.False(await bonus.Store.CloseAsync(lease3012, round2012.Id, Ct));
        Assert.False(await bonus.Store.CloseAsync(lease2012, round2012.Id, Ct));
        Assert.False(await fourReels.Store.CloseAsync(lease3012, round2012.Id, Ct));
        Assert.False(await fourReels.Store.FreezeForVoidAsync(lease2012, round3012.Id, Ct));
        Assert.False(await bonus.Store.FreezeForVoidAsync(lease2012, round3012.Id, Ct));

        // 2012's round settles, 3012's is refunded whole: each moves its own money and none of the other's.
        Assert.True(await fourReels.Store.CloseAsync(lease2012, round2012.Id, Ct));
        await fourReels.ShiftAsync(round2012.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await fourReels.Store.SettleAsync(lease2012, round2012.Id, Ct));
        Assert.Equal(27_000, await bonus.EscrowAsync(round3012.Id, Ct));
        Assert.True(await bonus.Store.FreezeForVoidAsync(lease3012, round3012.Id, Ct));
        Assert.True(await bonus.Store.VoidAsync(lease3012, round3012.Id, Ct));

        Assert.Equal("2012:3,3012:4", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || status, ',' ORDER BY game_id) FROM game.baucua_round"));
        Assert.Equal(0, await fourReels.EscrowAsync(round2012.Id, Ct));
        Assert.Equal(0, await bonus.EscrowAsync(round3012.Id, Ct));
        // a: deer 10,000 back 20,000 in 2012; gourd 20,000 refunded in 3012. b: gourd 5,000 lost in 2012; deer 7,000 refunded in 3012.
        Assert.Equal(510_000, await fourReels.BalanceAsync(a.Main, Ct));
        Assert.Equal(495_000, await fourReels.BalanceAsync(b.Main, Ct));

        // Each game's history, results and winners are its own: the voided round of 3012 shows nowhere.
        var history2012 = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var history3012 = new BauCuaHistoryStore(db.App, 3012);
        Assert.Equal([1L], (await history2012.ReadLastResultsAsync(10, Ct)).Select(result => result.Gn));
        Assert.Empty(await history3012.ReadLastResultsAsync(10, Ct));
        Assert.Equal(1, (await history2012.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Total);
        Assert.Equal(0, (await history3012.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Total);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal([(a.Id, 10_000L)], (await history2012.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct)).Select(w => (w.PlayerId, w.Net)));
        Assert.Empty(await history3012.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct));

        // The books of both reconcile clean.
        var report = await new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // The next round of 2012 is its number 2; 3012's latest is still its own first.
        await fourReels.ShiftAsync(round2012.Id, TimeSpan.FromSeconds(10), Ct);
        var next2012 = await fourReels.OpenAsync(lease2012, OneEach, Ct);
        Assert.Equal(2, next2012.Gn);
        Assert.Equal(round3012.Id, (await bonus.Store.ReadLatestRoundAsync(Ct))!.Id);
    }
}
