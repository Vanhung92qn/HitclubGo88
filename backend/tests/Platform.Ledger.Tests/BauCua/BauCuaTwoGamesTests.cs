using Games.BauCua;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Two Bầu Cua versions on one database (CLAUDE.md, a game's family and its versions; the lead, 2026-10-16, before gid 12 takes
/// a bet): Lộc Thú (16) and Classic (12) share the family's tables, kinds and reconciler, each through its own store, and
/// neither ever reads or writes the other's rows — the guarantee the store's game id carries. Their rounds live side by side
/// and the same players bet in both.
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
        var locThu = await BauCuaWorld.CreateAsync(db, Ct);
        var classic = await BauCuaWorld.CreateAsync(db, Ct, BauCuaWorld.ClassicGameId);
        var lease16 = await locThu.LeaseAsync(cancellationToken: Ct);
        var lease12 = await classic.LeaseAsync(cancellationToken: Ct);
        var a = await locThu.Players.PlayerAsync(500_000, Ct);
        var b = await locThu.Players.PlayerAsync(500_000, Ct);

        // One live round each, side by side, each numbered by its own game and each its store's latest.
        var round16 = await locThu.BettingAsync(lease16, OneEach, Ct);
        var round12 = await classic.BettingAsync(lease12, OneEach, Ct);
        Assert.Equal("12:1,16:1", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || gn, ',' ORDER BY game_id) FROM game.baucua_round"));
        Assert.Equal(round16.Id, (await locThu.Store.ReadLatestRoundAsync(Ct))!.Id);
        Assert.Equal(round12.Id, (await classic.Store.ReadLatestRoundAsync(Ct))!.Id);

        // A store takes no bet for the other game's round, and the attempt leaves that round nothing — not even an escrow.
        var cross = await Assert.ThrowsAsync<InvalidOperationException>(() => classic.BetAsync(round16.Id, Ct, BauCuaWorld.Request(a, 9, (Deer, 1_000))));
        Assert.Contains("is game 16's", cross.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => locThu.BetAsync(round12.Id, Ct, BauCuaWorld.Request(b, 9, (Gourd, 1_000))));
        Assert.Null(await locThu.EscrowAsync(round16.Id, Ct));
        Assert.Null(await classic.EscrowAsync(round12.Id, Ct));
        Assert.Equal(500_000, await locThu.BalanceAsync(a.Main, Ct));
        Assert.Equal(500_000, await locThu.BalanceAsync(b.Main, Ct));

        // The same players bet in both: each round's escrow holds its own bets.
        await locThu.BetAsync(round16.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 10_000)), BauCuaWorld.Request(b, 1, (Gourd, 5_000)));
        await classic.BetAsync(round12.Id, Ct, BauCuaWorld.Request(a, 1, (Gourd, 20_000)), BauCuaWorld.Request(b, 1, (Deer, 7_000)));
        Assert.Equal(15_000, await locThu.EscrowAsync(round16.Id, Ct));
        Assert.Equal(27_000, await classic.EscrowAsync(round12.Id, Ct));

        // One game's lease moves none of the other's rounds: through the other's store or through its own.
        await locThu.ShiftAsync(round16.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.False(await classic.Store.CloseAsync(lease12, round16.Id, Ct));
        Assert.False(await classic.Store.CloseAsync(lease16, round16.Id, Ct));
        Assert.False(await locThu.Store.CloseAsync(lease12, round16.Id, Ct));
        Assert.False(await locThu.Store.FreezeForVoidAsync(lease16, round12.Id, Ct));
        Assert.False(await classic.Store.FreezeForVoidAsync(lease16, round12.Id, Ct));

        // Lộc Thú's round settles, Classic's is refunded whole: each moves its own money and none of the other's.
        Assert.True(await locThu.Store.CloseAsync(lease16, round16.Id, Ct));
        await locThu.ShiftAsync(round16.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await locThu.Store.SettleAsync(lease16, round16.Id, Ct));
        Assert.Equal(27_000, await classic.EscrowAsync(round12.Id, Ct));
        Assert.True(await classic.Store.FreezeForVoidAsync(lease12, round12.Id, Ct));
        Assert.True(await classic.Store.VoidAsync(lease12, round12.Id, Ct));

        Assert.Equal("12:4,16:3", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || status, ',' ORDER BY game_id) FROM game.baucua_round"));
        Assert.Equal(0, await locThu.EscrowAsync(round16.Id, Ct));
        Assert.Equal(0, await classic.EscrowAsync(round12.Id, Ct));
        // a: deer 10,000 back 20,000 in 16; gourd 20,000 refunded in 12. b: gourd 5,000 lost in 16; deer 7,000 refunded in 12.
        Assert.Equal(510_000, await locThu.BalanceAsync(a.Main, Ct));
        Assert.Equal(495_000, await locThu.BalanceAsync(b.Main, Ct));

        // Each game's history, results and winners are its own: the voided round of 12 shows nowhere.
        var history16 = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var history12 = new BauCuaHistoryStore(db.App, BauCuaWorld.ClassicGameId);
        Assert.Equal([1L], (await history16.ReadLastResultsAsync(10, Ct)).Select(result => result.Gn));
        Assert.Empty(await history12.ReadLastResultsAsync(10, Ct));
        Assert.Equal(1, (await history16.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Total);
        Assert.Equal(0, (await history12.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Total);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal([(a.Id, 10_000L)], (await history16.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct)).Select(w => (w.PlayerId, w.Net)));
        Assert.Empty(await history12.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct));

        // The books of both reconcile clean.
        var report = await new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // The next round of 16 is its number 2; Classic's latest is still its own first.
        await locThu.ShiftAsync(round16.Id, TimeSpan.FromSeconds(10), Ct);
        var next16 = await locThu.OpenAsync(lease16, OneEach, Ct);
        Assert.Equal(2, next16.Gn);
        Assert.Equal(round12.Id, (await classic.Store.ReadLatestRoundAsync(Ct))!.Id);
    }
}
