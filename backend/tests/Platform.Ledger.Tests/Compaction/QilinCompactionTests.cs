using System.Globalization;
using Games.Qilin;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Qilin;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Kỳ Lân's rounds in the ledger compaction and the statistics (V291): over 30 days they go as Sun Rồng's do — whole, with their
/// bets, gate totals, positions, every ledger transaction that names them and their escrow — and the game's newest is kept. Not one
/// balance moves and not one player's lifetime changes by a coin. 🔴 The newest kept round carries where the qilin stands, even a
/// refunded one: the next round still starts where the last round that threw left it. A request of a compacted round sent again
/// after it — a bet under its own request id, the close, the settlement — moves no money (THIET-KE-P7B §3).
/// </summary>
public sealed class QilinCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Qilin_rounds_over_thirty_days_go_whole_the_newest_stays_and_the_qilin_does_not_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var qilin = await QilinWorld.CreateAsync(db, Ct);
        var lease = await qilin.LeaseAsync(cancellationToken: Ct);
        var a = await qilin.Players.PlayerAsync(100_000, Ct);
        var b = await qilin.Players.PlayerAsync(100_000, Ct);

        // Two settled rounds (to tile 10, then to tile 20), and the newest refunded on tile 20: kept, with where the qilin stands.
        var firstDice = new Dice(2, 3, 4);
        var secondDice = QilinWorld.DiceTo(10, 20);
        var (first, firstBets) = await PlaySettledAsync(qilin, lease, firstDice, a, b);
        var (second, secondBets) = await PlaySettledAsync(qilin, lease, secondDice, a, b);
        var voided = await qilin.OpenAsync(lease, Ct);
        await qilin.Store.PlaceBetAsync(QilinWorld.Bet(a, voided, (Gate.Odd, 4_000)), Ct);
        Assert.True(await qilin.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await qilin.Store.VoidAsync(lease, voided.Id, Ct));
        Assert.Equal(20, voided.StartPosition);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Kỳ Lân: game 508's rounds of a.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 508 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.QilinRound);
        Assert.Equal("qilin", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.qilin_round"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.qilin_bet"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(voided.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.qilin_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QilinRound} AND reference_id <> {voided.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.QilinRoundEscrow} AND owner_id IN ({first.Id}, {second.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request the store took for the two compacted rounds, sent again as it was — each bet under its own request id, whose
        // key went with its round: still no coin moves. A bet reads its round before anything (EnsureOwnRoundAsync), so not even an
        // escrow is opened again; the settlement pays the round's jackpot shares first, and these rounds never popped. Here, under
        // the lease that played them: the next round below takes it over (same host, a new holder).
        var transactions = await world.TransactionsAsync();
        var escrowsSql = string.Create(CultureInfo.InvariantCulture, $"""
            SELECT coalesce(string_agg(owner_id || ' ' || balance, ',' ORDER BY owner_id), '') FROM ledger.account WHERE kind = {(short)AccountKind.QilinRoundEscrow}
            """);
        var escrows = await db.ScalarAsync<string>(escrowsSql);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{voided.Id} 0"), escrows);
        foreach (var bet in firstBets.Concat(secondBets))
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => qilin.Store.PlaceBetAsync(bet, Ct));
            Assert.Contains("does not exist", refused.Message, StringComparison.Ordinal);
        }

        foreach (var (round, dice) in new[] { (first, firstDice), (second, secondDice) })
        {
            Assert.Equal(new QilinClose(false, null), await qilin.Store.CloseAsync(lease, round.Id, dice, QilinWorld.Gems, QilinWorld.Schedule, Ct));
            Assert.False(await qilin.Store.SettleAsync(lease, round.Id, Ct));
        }

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(escrows, await db.ScalarAsync<string>(escrowsSql));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // The board's chain held through the compaction: the next round starts on tile 20.
        var next = await qilin.OpenAsync(await qilin.LeaseAsync(cancellationToken: Ct), Ct);
        Assert.Equal((voided.Gn + 1, 20), (next.Gn, next.StartPosition));
    }

    /// <summary>
    /// One round played to its settlement and its rest: a on Lam and Chẵn, b on Vàng; with the requests its bets came in, the very
    /// ones to send again.
    /// </summary>
    private static async Task<(QilinRoundRecord Round, QilinBetRequest[] Bets)> PlaySettledAsync(QilinWorld world, QilinLease lease, Dice dice, TestPlayer a, TestPlayer b)
    {
        var round = await world.OpenAsync(lease, Ct);
        QilinBetRequest[] bets = [QilinWorld.Bet(a, round, (Gate.Blue, 5_000), (Gate.Even, 1_000)), QilinWorld.Bet(b, round, (Gate.Yellow, 3_000))];
        foreach (var bet in bets)
        {
            await world.Store.PlaceBetAsync(bet, Ct);
        }

        await world.CloseAndSettleAsync(lease, round.Id, dice, Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Rest, Ct);
        return (round, bets);
    }
}
