using System.Globalization;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The live games' rounds in the ledger compaction and the statistics (V357, docs/THIET-KE-LIVE.md §5.10): over 30 days they go
/// whole — their bets, their positions, every ledger transaction that names them and their escrow — and each game's newest is kept;
/// the Dealer's rounds they were opened on stay. Not one balance moves and not one player's lifetime changes by a coin: what a settled
/// round staked, won and raked and what a refunded round gave back is in the statistics before the detail goes. A request of a
/// compacted round sent again after it — a bet batch, the settlement, the freeze, the refund, an operator's void — moves no money:
/// the round's absence refuses it.
/// </summary>
public sealed class LiveCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Live_rounds_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        // A 5 % rake on the win part: the statistics carry what the winners bore.
        var live = await LiveWorld.CreateAsync(db, Ct, rakeBp: 500);
        var lease = await live.LeaseAsync(cancellationToken: Ct);
        var a = await live.Players.PlayerAsync(1_000_000, Ct);
        var b = await live.Players.PlayerAsync(1_000_000, Ct);

        // Settled on A: a's 10,000 on A is paid 19,500, 475 of its win raked; b's 10,000 on B, in two requests, is lost. The bet
        // batches of the rounds compacted are kept as sent, to be sent again.
        var sent = new List<LiveBetBatch>();
        var settled = await live.OpenAsync(lease, 1, Ct);
        await BetAsync(live, sent, Batch(settled.Id, Request(a, (A, 10_000)), Request(b, (B, 6_000))));
        await BetAsync(live, sent, Batch(settled.Id, Request(b, (B, 4_000))));
        await live.CloseAndSettleOnAsync(lease, settled, "A", Ct);
        // Refunded, no Dealer result in time: a's 5,000 came back.
        var refunded = await live.OpenAsync(lease, 2, Ct);
        await BetAsync(live, sent, Batch(refunded.Id, Request(a, (A, 5_000))));
        await live.CloseAsync(lease, refunded.Id, Ct);
        await live.ShiftAsync(refunded.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await live.Store.FreezeAsync(lease, refunded.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await live.Store.RefundAsync(lease, refunded.Id, Ct));
        // Settled with nobody in it: no transaction, no escrow.
        var empty = await live.OpenAsync(lease, 3, Ct);
        await live.CloseAndSettleOnAsync(lease, empty, "B", Ct);
        // The newest, settled on B: kept. a's 2,000 on A is lost; b's 4,000 on B is paid 8,000, 200 raked.
        var newest = await live.OpenAsync(lease, 4, Ct);
        await live.BetAsync(newest.Id, Ct, Request(a, (A, 2_000)), Request(b, (B, 4_000)));
        await live.CloseAndSettleOnAsync(lease, newest, "B", Ct);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // Rounds, voided rounds, staked, voided, refunded, won, lost, rake, table stake — the live game's, rake included.
        Assert.Contains(Lifetime(a, "2 1 17000 5000 0 9025 2000 475 0"), lifetimes);
        Assert.Contains(Lifetime(b, "2 0 14000 0 0 3800 10000 200 0"), lifetimes);
        var gone = string.Create(CultureInfo.InvariantCulture, $"{settled.Id}, {refunded.Id}, {empty.Id}");
        var entries = await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.reference_kind = 32 AND t.reference_id IN ({gone})");
        // a's in-game history before (live-core-2): the settled, the refunded and the newest — the empty round was never hers.
        Assert.Equal(Invariant($"3: {newest.Id},{refunded.Id},{settled.Id}"), await HistoryOfAsync(live, a));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.LiveRound);
        Assert.Equal("live", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        // Three bet batches, a settlement and a refund; the empty round had none.
        Assert.Equal(5L, compacted.Transactions);
        Assert.Equal(entries, compacted.Entries);
        Assert.Equal(3L, compacted.RowsDeleted["game.live_bet_round"]);
        Assert.Equal(3L, compacted.RowsDeleted["game.live_bet_player"]);
        Assert.Equal(4L, compacted.RowsDeleted["game.live_bet"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the three compacted. Every Dealer round stays.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.live_bet_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.LiveRoundEscrow} AND owner_id IN ({gone})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.LiveRoundEscrow} AND owner_id = {newest.Id}
            """)));
        Assert.Equal(4L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM game.live_round WHERE game_id = {GameId}")));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
        // And after: the compacted rounds are gone from the history and from its count alike; the newest stays.
        Assert.Equal(Invariant($"1: {newest.Id}"), await HistoryOfAsync(live, a));

        // Every money request of the three sent again: its key went with its round, and the round's absence refuses it. The lease
        // is held as ever, so nothing else refuses the driver's steps; an operator's void, which needs no lease, finds no round either.
        var transactions = await world.TransactionsAsync();
        Assert.True(await live.Store.RenewLeaseAsync(lease, TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(3, sent.Count);
        foreach (var batch in sent)
        {
            await RefusedAsync(() => live.Store.PostBetBatchAsync(batch, Ct));
        }

        Assert.False(await live.Store.SettleAsync(lease, settled.Id, Ct));
        Assert.False(await live.Store.SettleAsync(lease, empty.Id, Ct));
        Assert.False(await live.Store.FreezeAsync(lease, refunded.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.False(await live.Store.RefundAsync(lease, refunded.Id, Ct));
        foreach (var round in new[] { settled.Id, refunded.Id, empty.Id })
        {
            Assert.False(await live.Store.VoidByOperatorAsync(round, "the tests", Ct));
        }

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Refused before any account is touched: not even an empty escrow comes back to be told.
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>A batch posted as the world posts its own, and kept in <paramref name="sent"/> as it was sent.</summary>
    private static async Task BetAsync(LiveWorld live, List<LiveBetBatch> sent, LiveBetBatch batch)
    {
        await live.Store.PostBetBatchAsync(batch, Ct);
        sent.Add(batch);
    }

    /// <summary>A request refused because its round is gone: the store throws before it touches an account.</summary>
    private static async Task RefusedAsync(Func<Task> resend) =>
        Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(resend)).Message, StringComparison.Ordinal);

    /// <summary>A player's in-game history as "count: round ids, newest first".</summary>
    private static async Task<string> HistoryOfAsync(LiveWorld live, TestPlayer player)
    {
        var history = await live.Store.ReadPlayerRoundsAsync(GameId, player.Id, 0, 20, inPlayToo: true, Ct);
        return Invariant($"{history.Count}: {string.Join(',', history.Rounds.Select(r => r.RoundId))}");
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>
    /// The roles that read a round for the statistics and the compaction read its money — not a bet's login, not the feed's
    /// conflicts —, and each of them reads every position the statistics read: the whole union runs as the role. The result is the
    /// admin board's alone, since its jackpot page lists the newest rounds with what they came to (V811, live_jackpot_admin_table).
    /// </summary>
    [Fact]
    public async Task The_roles_that_read_a_round_for_the_statistics_read_its_money_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var live = await LiveWorld.CreateAsync(db, Ct);
        var lease = await live.LeaseAsync(cancellationToken: Ct);
        var a = await live.Players.PlayerAsync(100_000, Ct);
        var round = await live.OpenAsync(lease, 1, Ct);
        await live.BetAsync(round.Id, Ct, Request(a, (A, 10_000)));
        await live.CloseAndSettleOnAsync(lease, round, "A", Ct);

        foreach (var role in new[] { "ledger_compactor", "admin_board_reader" })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.live_bet_player', 'returned', 'SELECT')"), role);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.live_bet', 'login_id', 'SELECT')"), role);
            Assert.Equal(role == "admin_board_reader", await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.live_bet_round', 'result_raw', 'SELECT')"));
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('{role}', 'game.live_round_conflict', 'SELECT')"), role);
            Assert.Equal(1L, await LivePositionsAsAsync(db, role));
        }
    }

    private static string Lifetime(TestPlayer player, string columns) =>
        string.Create(CultureInfo.InvariantCulture, $"{player.Id} {GameId} {columns}");

    /// <summary>The live positions report.round_positions gives <paramref name="role"/>, in a transaction of its own.</summary>
    private static async Task<long> LivePositionsAsAsync(TestDatabase db, string role)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var become = new NpgsqlCommand($"SET LOCAL ROLE {role}", connection, transaction))
        {
            await become.ExecuteNonQueryAsync(Ct);
        }

        await using var count = new NpgsqlCommand(
            string.Create(CultureInfo.InvariantCulture, $"""
                SELECT count(*) FROM report.round_positions('-infinity'::timestamptz, 'infinity'::timestamptz)
                 WHERE reference_kind = {LedgerReferenceKind.LiveRound}
                """),
            connection,
            transaction);
        var positions = (long)(await count.ExecuteScalarAsync(Ct))!;
        await transaction.RollbackAsync(Ct);
        return positions;
    }
}
