using Npgsql;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TamHoa;

/// <summary>
/// Tam Hoa's REST reads (docs/cong/go88/HOP-DONG-TAM-HOA.md §10) on real PostgreSQL through the runtime role: a player's history holds its
/// settled and refunded rounds, 🔴 never one in play — open or closed, its result drawn at its open and, closed, its result shown written —, a
/// refunded round shows no result, and the read fails when a written return is not what the rules give under the round's result, or a
/// refunded position holds a return (CLAUDE.md rule 20); the day's winners are the real players' net winnings of the settled rounds of the
/// window, none of a round in play. Every amount worked out by hand: the gate shown pays 2.94 times its stake, stake included.
/// </summary>
public sealed class TamHoaHistoryStoreTests(PostgresFixture fixture)
{
    private const long Funds = 200_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_history_holds_settled_and_refunded_rounds_never_one_in_play_and_fails_on_a_return_the_rules_do_not_give()
    {
        var world = await TamHoaWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new TamHoaHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // Settled on gate 2: gate 2 10,000 in two bets (29,400 back) and gate 3 3,000 (lost).
        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, player, Ct, (2, 8_000), (3, 3_000));
        await world.TakeAsync(settled.Id, player, Ct, (2, 2_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, 2, Ct);
        // 🔴 Its draw at the open gate 1 — under the admin's gate 2 shown, as a set result over another draw leaves it; fixed here, the draw
        // being random: the history shows what the round showed, never its draw (§7).
        await TamperAsync(
            world.Db,
            $"UPDATE game.tamhoa_round SET drawn = 1, md5 = encode(sha256(convert_to('#' || counter::text || '{{1}}' || result_key, 'UTF8')), 'hex') WHERE id = {settled.Id}");
        await world.PastEndAsync(settled.Id, Ct);
        // Refunded whole: gate 1 4,000.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(refunded.Id, player, Ct, (1, 4_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(43), Ct);
        // Closed, its result shown written, not yet settled: in no history.
        var closed = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(closed.Id, player, Ct, (3, 1_000));
        await world.CloseAsync(lease, closed.Id, Ct);
        Assert.Equal((short)2, await world.Db.ScalarAsync<short>($"SELECT status FROM game.tamhoa_round WHERE id = {closed.Id}"));

        var page = await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal(new[] { refunded.Counter, settled.Counter }, page.Rounds.Select(round => round.Counter));
        var back = page.Rounds[0];
        Assert.Equal((true, (int?)null, 4_000L, 4_000L, 0L), (back.Refunded, back.Result, back.Stake, back.Returned, back.Net));
        Assert.Equal(new[] { new TamHoaGateStake(1, 4_000) }, back.Gates);
        var paid = page.Rounds[1];
        Assert.Equal((false, (int?)2, 13_000L, 29_400L, 16_400L), (paid.Refunded, paid.Result, paid.Stake, paid.Returned, paid.Net));
        Assert.Equal(new[] { new TamHoaGateStake(2, 10_000), new TamHoaGateStake(3, 3_000) }, paid.Gates);
        Assert.Equal(
            await world.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.tamhoa_round_player WHERE round_id = {settled.Id} AND player_id = {player.Id}"),
            paid.FirstBetAt.UtcDateTime);

        // A page of one past the newest: the oldest, the same total. Past the end: no row, the same total.
        var last = await store.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);
        Assert.Equal((2, settled.Counter), (last.Total, Assert.Single(last.Rounds).Counter));
        var past = await store.ReadPlayerHistoryAsync(player.Id, 2, 10, Ct);
        Assert.Equal((2, 0), (past.Total, past.Rounds.Count));

        // 🔴 The settlement wrote a stake's win more than gate 2's 2.94 x 10,000 — still a whole 2,940 under V790's ceiling: the read fails
        // rather than show a return the rules do not give.
        await TamperAsync(world.Db, $"UPDATE game.tamhoa_round_player SET returned = returned + 2940 WHERE round_id = {settled.Id}");
        var wrong = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("32340", wrong.Message, StringComparison.Ordinal);
        await TamperAsync(world.Db, $"UPDATE game.tamhoa_round_player SET returned = returned - 2940 WHERE round_id = {settled.Id}");
        Assert.Equal(2, (await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct)).Rounds.Count);

        // 🔴 A refunded position holding a return — no settlement ever wrote one: the read fails too.
        await TamperAsync(world.Db, $"UPDATE game.tamhoa_round_player SET returned = 2940 WHERE round_id = {refunded.Id}");
        var refund = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("a return of 2940", refund.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_days_winners_are_the_real_players_net_winnings_of_the_rounds_settled_in_the_window_the_most_first()
    {
        var world = await TamHoaWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new TamHoaHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var tester = await world.Players.PlayerAsync(Funds, Ct);
        var crowd = await world.Players.PlayerAsync(Funds, Ct);
        var closedAccount = await world.Players.PlayerAsync(Funds, Ct);

        // Round A, settled on gate 1: first +19,400 (10,000 x 2.94), second +9,700 (5,000), loser -5,000 (gate 3); the test account, the crowd
        // name and the closed account win too and count for no board.
        var a = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(a.Id, first, Ct, (1, 10_000));
        await world.TakeAsync(a.Id, second, Ct, (1, 5_000));
        await world.TakeAsync(a.Id, loser, Ct, (3, 5_000));
        await world.TakeAsync(a.Id, tester, Ct, (1, 50_000));
        await world.TakeAsync(a.Id, crowd, Ct, (1, 20_000));
        await world.TakeAsync(a.Id, closedAccount, Ct, (1, 30_000));
        await world.CloseAndSettleOnAsync(lease, a.Id, 1, Ct);
        await world.PastEndAsync(a.Id, Ct);
        // Round B, refunded: first's 2,000 back, no net.
        var b = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(b.Id, first, Ct, (2, 2_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, b.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, b.Id, Ct));
        await world.ShiftAsync(b.Id, TimeSpan.FromSeconds(43), Ct);
        // Round C, settled on gate 3: second +9,700 more (5,000 x 2.94) — 19,400 in all, as much as first: the older id first.
        var c = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(c.Id, second, Ct, (3, 5_000));
        await world.CloseAndSettleOnAsync(lease, c.Id, 3, Ct);
        await world.PastEndAsync(c.Id, Ct);
        // Round D, closed and not settled: second's 50,000 on each gate counts for nothing yet, whatever the gate it shows.
        var d = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(d.Id, second, Ct, (1, 50_000), (2, 50_000), (3, 50_000));
        await world.CloseAsync(lease, d.Id, Ct);

        await TamperAsync(
            world.Db,
            $"UPDATE identity.player SET is_test_account = true, username = 'e2e' || lpad(id::text, 9, '0') WHERE id = {tester.Id}; "
            + $"UPDATE identity.player SET kind = 3 WHERE id = {crowd.Id}; "
            + $"UPDATE identity.player SET status = 3 WHERE id = {closedAccount.Id}");

        var now = await world.Db.ScalarAsync<DateTime>("SELECT now()");
        var day = await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 20, Ct);
        Assert.Equal(new[] { new TamHoaWinner(first.Id, $"name{first.Id}", 19_400), new TamHoaWinner(second.Id, $"name{second.Id}", 19_400) }, day);
        Assert.Equal(new[] { first.Id }, (await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 1, Ct)).Select(winner => winner.PlayerId));

        // The window starts at C's settlement (included): C's net alone.
        var settledC = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.tamhoa_round WHERE id = {c.Id}"));
        Assert.Equal(new[] { new TamHoaWinner(second.Id, $"name{second.Id}", 9_700) }, await store.ReadTopWinnersAsync(settledC, settledC.AddHours(1), 20, Ct));
        // Ending at A's settlement (excluded): nothing.
        var settledA = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.tamhoa_round WHERE id = {a.Id}"));
        Assert.Empty(await store.ReadTopWinnersAsync(settledA.AddHours(-1), settledA, 20, Ct));
    }

    private static DateTimeOffset Utc(DateTime instant) => new(DateTime.SpecifyKind(instant, DateTimeKind.Utc));

    /// <summary>Writes what no runtime path writes, as the OWNER with the triggers off.</summary>
    private static async Task TamperAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var statement in sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await using var command = new NpgsqlCommand(statement, connection, transaction);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
