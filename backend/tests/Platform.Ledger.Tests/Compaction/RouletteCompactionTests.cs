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
/// back and what a voided round gave back is in the statistics before the detail goes. A request of a compacted round sent again
/// after it — a bet batch, a cancel, the settlement, the freeze, the void — moves no money: the round's absence refuses it.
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
        // the newest, settled: kept. The bet batches and cancels of the three compacted are kept as sent, to be sent again.
        var sent = new Sent(roulette);
        var settled = await PlayAsync(roulette, sent, lease, a, b, number: 17);
        var cancelledOnly = await roulette.BettingAsync(lease, Ct);
        await sent.BetAsync(RouletteWorld.Batch(cancelledOnly.Id, RouletteWorld.Request(a, 1, (RouletteWorld.Red, 7_000))));
        await sent.CancelAsync(RouletteWorld.Cancel(cancelledOnly.Id, a));
        await roulette.CloseAndSettleOnAsync(lease, cancelledOnly.Id, 1, Ct);
        await roulette.ShiftAsync(cancelledOnly.Id, TimeSpan.FromSeconds(10), Ct);
        var voided = await roulette.BettingAsync(lease, Ct);
        await sent.BetAsync(RouletteWorld.Batch(voided.Id, RouletteWorld.Request(a, 1, (1, 4_000)), RouletteWorld.Request(b, 1, (2, 2_000))));
        await sent.CancelAsync(RouletteWorld.Cancel(voided.Id, b));
        Assert.True(await roulette.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await roulette.Store.VoidAsync(lease, voided.Id, Ct));
        await roulette.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlayAsync(roulette, new Sent(roulette), lease, a, b, number: 2);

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

        // Every money request of the three sent again: its key went with its round, and the round's absence refuses it. The lease
        // is held as ever, so nothing else refuses the driver's steps.
        var transactions = await world.TransactionsAsync();
        Assert.True(await roulette.Store.RenewLeaseAsync(lease, TimeSpan.FromMinutes(5), Ct));
        Assert.Equal((4, 3), (sent.Batches.Count, sent.Cancels.Count));
        foreach (var batch in sent.Batches)
        {
            await RefusedAsync(() => roulette.Store.PostBetBatchAsync(batch, global::Games.Roulette.GateLimits.Approved, Ct));
        }

        foreach (var cancel in sent.Cancels)
        {
            await RefusedAsync(() => roulette.Store.CancelBetsAsync(cancel, Ct));
        }

        Assert.False(await roulette.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await roulette.Store.SettleAsync(lease, cancelledOnly.Id, Ct));
        Assert.False(await roulette.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.False(await roulette.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Refused before any account is touched: not even an empty escrow comes back to be told.
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>
    /// 🔴 A player whose ONLY Roulette of the day was bets it cancelled played no round, and its row of the day says 0 + 0: the roll-up takes it, or the day never rolls up and
    /// the compaction of every game stops there (found by the adversarial review of 2026-11-01). Its money is still counted: staked what it put in, refunded all of it.
    /// </summary>
    [Fact]
    public async Task A_day_where_a_player_only_cancelled_rolls_up_and_every_game_goes_on_compacting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var roulette = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await roulette.LeaseAsync(cancellationToken: Ct);
        var cancelling = await roulette.Players.PlayerAsync(100_000, Ct);
        var playing = await roulette.Players.PlayerAsync(100_000, Ct);

        var cancelled = await roulette.BettingAsync(lease, Ct);
        await roulette.BetAsync(cancelled.Id, Ct, RouletteWorld.Request(cancelling, 1, (RouletteWorld.Red, 7_000)), RouletteWorld.Request(playing, 1, (RouletteWorld.Black, 1_000)));
        await roulette.Store.CancelBetsAsync(RouletteWorld.Cancel(cancelled.Id, cancelling), Ct);
        await roulette.CloseAndSettleOnAsync(lease, cancelled.Id, 1, Ct);
        await roulette.ShiftAsync(cancelled.Id, TimeSpan.FromSeconds(10), Ct);
        var newest = await roulette.BettingAsync(lease, Ct);
        await roulette.BetAsync(newest.Id, Ct, RouletteWorld.Request(playing, 2, (RouletteWorld.Red, 1_000)));
        await roulette.CloseAndSettleOnAsync(lease, newest.Id, 1, Ct);

        var balances = await world.BalancesAsync();
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(
            "0 0 7000 7000 0 0",
            await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
                SELECT rounds || ' ' || voided_rounds || ' ' || staked || ' ' || refunded || ' ' || won || ' ' || lost
                  FROM report.player_day WHERE player_id = {cancelling.Id} AND game_id = 427
                """)));
        // Not only Roulette's: the other games' rounds went too, which a stuck roll-up would have held back.
        Assert.Contains(summary.Compacted, kind => kind.ReferenceKind == LedgerReferenceKind.GameRound && kind.Rounds > 0);
        Assert.Contains(summary.Compacted, kind => kind.ReferenceKind == LedgerReferenceKind.RouletteRound && kind.Rounds == 1);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>One round played to its settlement: a cancels a first bet then bets again, b stays. Its requests go through <paramref name="sent"/>.</summary>
    private static async Task<RouletteRoundRecord> PlayAsync(RouletteWorld world, Sent sent, RouletteLease lease, TestPlayer a, TestPlayer b, int number)
    {
        var round = await world.BettingAsync(lease, Ct);
        await sent.BetAsync(RouletteWorld.Batch(round.Id, RouletteWorld.Request(a, 1, (RouletteWorld.Red, 3_000))));
        await sent.CancelAsync(RouletteWorld.Cancel(round.Id, a));
        await sent.BetAsync(RouletteWorld.Batch(round.Id, RouletteWorld.Request(a, 2, (Gates(number), 1_000)), RouletteWorld.Request(b, 1, (RouletteWorld.Black, 5_000))));
        await world.CloseAndSettleOnAsync(lease, round.Id, number, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }

    private static int Gates(int number) => global::Games.Roulette.Gates.StraightOf(number);

    /// <summary>A request refused because its round is gone: the store throws before it touches an account.</summary>
    private static async Task RefusedAsync(Func<Task> resend) =>
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(resend)).Message, StringComparison.Ordinal);

    /// <summary>The bet batches and cancels sent to the store, each kept as it was sent: what is sent again once its round is gone.</summary>
    private sealed class Sent(RouletteWorld world)
    {
        public List<RouletteBetBatch> Batches { get; } = [];

        public List<RouletteCancelRequest> Cancels { get; } = [];

        public async Task BetAsync(RouletteBetBatch batch)
        {
            await world.Store.PostBetBatchAsync(batch, global::Games.Roulette.GateLimits.Approved, Ct);
            Batches.Add(batch);
        }

        public async Task CancelAsync(RouletteCancelRequest cancel)
        {
            await world.Store.CancelBetsAsync(cancel, Ct);
            Cancels.Add(cancel);
        }
    }
}
