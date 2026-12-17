using Npgsql;
using Platform.Infrastructure.Games.BatMon;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// Bát Môn's REST reads (docs/cong/go88/HOP-DONG-BAT-MON.md §10) on real PostgreSQL through the runtime role: a player's history holds its
/// settled and refunded rounds, never one in play, and 🔴 fails when a written return is not what the rules give under the round's cells, or
/// a refunded position holds a return (CLAUDE.md rule 20); the day's winners are the real players' net winnings of the settled rounds of
/// the window. Every amount worked out by hand from the paytable: a bet gets back 1 + what its wheels count, 1 a wheel on its gate, 2 on
/// that wheel's X2 cell.
/// </summary>
public sealed class BatMonHistoryStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>A gate per wheel: wheels 0 and 1 on gate 2, wheel 2 on 5, wheel 3 on 7.</summary>
    private static readonly int[] Gates = [2, 2, 5, 7];

    /// <summary>The X2 cells, a gate per wheel: wheel 0's on 2 and wheel 2's on 5 are hit. Gate 2 counts 2 + 1 (x4), 5 counts 2 (x3), 7 counts 1 (x2).</summary>
    private static readonly int[] Bonus = [2, 0, 5, 1];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_history_row_whose_written_return_is_not_what_its_cells_give_fails_the_read_and_so_does_a_refund_holding_a_return()
    {
        var world = await BatMonWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new BatMonHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // Settled: gate 2 10,000 in two bets (x4: 40,000) and gate 4 3,000 (lost).
        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, player, Ct, (2, 8_000), (4, 3_000));
        await world.TakeAsync(settled.Id, player, Ct, (2, 2_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, Gates, Bonus, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(18), Ct);
        // Refunded whole: gate 6 4,000.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(refunded.Id, player, Ct, (6, 4_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(43), Ct);
        // In play: in no history.
        var playing = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(playing.Id, player, Ct, (3, 1_000));

        var page = await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal(new[] { refunded.Counter, settled.Counter }, page.Rounds.Select(round => round.Counter));
        var back = page.Rounds[0];
        Assert.Equal((true, 4_000L, 4_000L, 0L), (back.Refunded, back.Stake, back.Returned, back.Net));
        Assert.Equal(new[] { new BatMonGateStake(6, 4_000) }, back.Gates);
        var paid = page.Rounds[1];
        Assert.Equal((false, 13_000L, 40_000L, 27_000L), (paid.Refunded, paid.Stake, paid.Returned, paid.Net));
        Assert.Equal(new[] { new BatMonGateStake(2, 10_000), new BatMonGateStake(4, 3_000) }, paid.Gates);
        Assert.Equal(Gates, paid.Outcome!.Gates);
        Assert.Equal(Bonus, paid.Bonus!.Gates);
        Assert.Equal(
            await world.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.batmon_round_player WHERE round_id = {settled.Id} AND player_id = {player.Id}"),
            paid.FirstBetAt.UtcDateTime);

        // A page of one past the newest: the oldest, the same total.
        var last = await store.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);
        Assert.Equal((2, settled.Counter), (last.Total, Assert.Single(last.Rounds).Counter));
        // Past the end: no row, the same total.
        var past = await store.ReadPlayerHistoryAsync(player.Id, 2, 10, Ct);
        Assert.Equal((2, 0), (past.Total, past.Rounds.Count));

        // 🔴 The settlement wrote a coin more than gate 2's 4 x 10,000: the read fails rather than show a return the rules do not give.
        await TamperAsync(world.Db, $"UPDATE game.batmon_round_player SET returned = returned + 1 WHERE round_id = {settled.Id}");
        var wrong = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("40001", wrong.Message, StringComparison.Ordinal);
        await TamperAsync(world.Db, $"UPDATE game.batmon_round_player SET returned = returned - 1 WHERE round_id = {settled.Id}");
        Assert.Equal(2, (await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct)).Rounds.Count);

        // 🔴 A refunded position holding a return — no settlement ever wrote one: the read fails too.
        await TamperAsync(world.Db, $"UPDATE game.batmon_round_player SET returned = stake WHERE round_id = {refunded.Id}");
        var refund = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("a return of 4000", refund.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_days_winners_are_the_real_players_net_winnings_of_the_rounds_settled_in_the_window_the_most_first()
    {
        var world = await BatMonWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new BatMonHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var tester = await world.Players.PlayerAsync(Funds, Ct);
        var crowd = await world.Players.PlayerAsync(Funds, Ct);
        var closed = await world.Players.PlayerAsync(Funds, Ct);

        // Round A, settled: first +30,000 (gate 2 x4), second +10,000 (gate 7 x2), loser -5,000; the test account +150,000, the crowd name
        // +20,000 and the closed account +60,000 count for no board.
        var a = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(a.Id, first, Ct, (2, 10_000));
        await world.TakeAsync(a.Id, second, Ct, (7, 10_000));
        await world.TakeAsync(a.Id, loser, Ct, (0, 5_000));
        await world.TakeAsync(a.Id, tester, Ct, (2, 50_000));
        await world.TakeAsync(a.Id, crowd, Ct, (5, 10_000));
        await world.TakeAsync(a.Id, closed, Ct, (2, 20_000));
        await world.CloseAndSettleOnAsync(lease, a.Id, Gates, Bonus, Ct);
        await world.ShiftAsync(a.Id, TimeSpan.FromSeconds(18), Ct);
        // Round B, refunded: first's 2,000 back, no net.
        var b = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(b.Id, first, Ct, (1, 2_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, b.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, b.Id, Ct));
        await world.ShiftAsync(b.Id, TimeSpan.FromSeconds(43), Ct);
        // Round C, settled: second +10,000 more (gate 5 x3) — 20,000 in all, as much as the crowd name, which still is not on the board.
        var c = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(c.Id, second, Ct, (5, 5_000));
        await world.CloseAndSettleOnAsync(lease, c.Id, Gates, Bonus, Ct);
        await world.ShiftAsync(c.Id, TimeSpan.FromSeconds(18), Ct);
        // Round D, in play: second's 50,000 on gate 2 counts for nothing yet.
        var d = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(d.Id, second, Ct, (2, 50_000));

        await TamperAsync(
            world.Db,
            $"UPDATE identity.player SET is_test_account = true, username = 'e2e' || lpad(id::text, 9, '0') WHERE id = {tester.Id}; "
            + $"UPDATE identity.player SET kind = 3 WHERE id = {crowd.Id}; "
            + $"UPDATE identity.player SET status = 3 WHERE id = {closed.Id}");

        var now = await world.Db.ScalarAsync<DateTime>("SELECT now()");
        var day = await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 20, Ct);
        Assert.Equal(new[] { new BatMonWinner(first.Id, $"name{first.Id}", 30_000), new BatMonWinner(second.Id, $"name{second.Id}", 20_000) }, day);
        Assert.Equal(new[] { first.Id }, (await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 1, Ct)).Select(winner => winner.PlayerId));

        // The window starts at C's settlement (included) and ends before A's would be counted: C's net alone.
        var settledC = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.batmon_round WHERE id = {c.Id}"));
        Assert.Equal(new[] { new BatMonWinner(second.Id, $"name{second.Id}", 10_000) }, await store.ReadTopWinnersAsync(settledC, settledC.AddHours(1), 20, Ct));
        // Ending at A's settlement (excluded): nothing.
        var settledA = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.batmon_round WHERE id = {a.Id}"));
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
