using Games.RussianRoulette;
using Npgsql;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// Russian Roulette's REST reads (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10) on real PostgreSQL through the runtime role: a player's history holds its
/// settled and refunded rounds, 🔴 never one in play — open or closed, its outcome drawn at its open and, closed, the outcome shown written —, a
/// refunded round shows no outcome, and the read fails when a written return is not what the rules give under the round's outcome, or a
/// refunded position holds a return (CLAUDE.md rule 20); the day's winners are the real players' net winnings of the settled rounds of the
/// window, none of a round in play. Every amount worked out by hand: the gunman left standing pays twice its stake and the live chamber six
/// times, the stake included.
/// </summary>
public sealed class RussianRouletteHistoryStoreTests(PostgresFixture fixture)
{
    private const long Funds = 200_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_history_holds_settled_and_refunded_rounds_never_one_in_play_and_fails_on_a_return_the_rules_do_not_give()
    {
        var world = await RussianRouletteWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new RussianRouletteHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // Settled with green left standing and chamber 4 live: green 10,000 in two bets (20,000 back) and chamber 3 3,000 (lost).
        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, player, Ct, (Entries.Green, 8_000), (3, 3_000));
        await world.TakeAsync(settled.Id, player, Ct, (Entries.Green, 2_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, Entries.Green, 4, Ct);
        // 🔴 Its draw at the open red firing first and chamber 1 live — under the admin's outcome shown, as a set result over another draw
        // leaves it; fixed here, the draw being random: the history shows what the round showed, never its draw (§7). The hash V930's CHECK
        // ties to the draw is written again with it.
        await TamperAsync(
            world.Db,
            $"""
            UPDATE game.russianroulette_round
               SET drawn_starter = 11, drawn_chamber = 1,
                   md5 = encode(sha256(convert_to(game.russianroulette_result_text(counter, 11::smallint, 1::smallint, result_key), 'UTF8')), 'hex')
             WHERE id = {settled.Id}
            """);
        await world.PastEndAsync(settled.Id, Ct);
        // Refunded whole: chamber 1 4,000.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(refunded.Id, player, Ct, (1, 4_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        // Closed, the outcome shown written, not yet settled: in no history.
        var closed = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(closed.Id, player, Ct, (3, 1_000));
        await world.CloseAsync(lease, closed.Id, Ct);
        Assert.Equal((short)2, await world.Db.ScalarAsync<short>($"SELECT status FROM game.russianroulette_round WHERE id = {closed.Id}"));

        var page = await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal(new[] { refunded.Counter, settled.Counter }, page.Rounds.Select(round => round.Counter));
        var back = page.Rounds[0];
        Assert.Equal((true, (Outcome?)null, 4_000L, 4_000L, 0L), (back.Refunded, back.Outcome, back.Stake, back.Returned, back.Net));
        Assert.Null(back.ResultText);
        Assert.Equal(new[] { new RussianRouletteHistoryGate(1, 4_000) }, back.Gates);
        var paid = page.Rounds[1];
        Assert.Equal((false, Outcome.Of(Entries.Green, 4), 13_000L, 20_000L, 7_000L), (paid.Refunded, paid.Outcome, paid.Stake, paid.Returned, paid.Net));
        Assert.Equal(new[] { new RussianRouletteHistoryGate(Entries.Green, 10_000), new RussianRouletteHistoryGate(3, 3_000) }, paid.Gates);
        // The string it told is the outcome SHOWN with the round's key — the draw's hash, now another outcome's, no longer matches it.
        Assert.Equal(Commitment.ResultText(settled.Counter, Outcome.Of(Entries.Green, 4), paid.ResultKey!), paid.ResultText);
        Assert.NotEqual(paid.Md5, Commitment.HashOf(paid.ResultText!));
        Assert.Equal(
            await world.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.russianroulette_round_player WHERE round_id = {settled.Id} AND player_id = {player.Id}"),
            paid.FirstBetAt.UtcDateTime);

        // A page of one past the newest: the oldest, the same total. Past the end: no row, the same total.
        var last = await store.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);
        Assert.Equal((2, settled.Counter), (last.Total, Assert.Single(last.Rounds).Counter));
        var past = await store.ReadPlayerHistoryAsync(player.Id, 2, 10, Ct);
        Assert.Equal((2, 0), (past.Total, past.Rounds.Count));

        // 🔴 The settlement wrote more than green's 2 x 10,000 — still under V930's ceiling of six stakes and a whole 1,000: the read fails
        // rather than show a return the rules do not give.
        await TamperAsync(world.Db, $"UPDATE game.russianroulette_round_player SET returned = returned + 2000 WHERE round_id = {settled.Id}");
        var wrong = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("22000", wrong.Message, StringComparison.Ordinal);
        await TamperAsync(world.Db, $"UPDATE game.russianroulette_round_player SET returned = returned - 2000 WHERE round_id = {settled.Id}");
        Assert.Equal(2, (await store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct)).Rounds.Count);

        // 🔴 A refunded position holding a return — no settlement ever wrote one: the read fails too.
        await TamperAsync(world.Db, $"UPDATE game.russianroulette_round_player SET returned = 2000 WHERE round_id = {refunded.Id}");
        var refund = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));
        Assert.Contains("a return of 2000", refund.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_days_winners_are_the_real_players_net_winnings_of_the_rounds_settled_in_the_window_the_most_first()
    {
        var world = await RussianRouletteWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var store = new RussianRouletteHistoryStore(world.Db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var tester = await world.Players.PlayerAsync(Funds, Ct);
        var crowd = await world.Players.PlayerAsync(Funds, Ct);
        var closedAccount = await world.Players.PlayerAsync(Funds, Ct);

        // Round A, settled with green left standing and chamber 2 live: first +10,000 (10,000 x 2), second +5,000 (5,000), loser -5,000
        // (chamber 3); the test account, the crowd name and the closed account win too and count for no board.
        var a = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(a.Id, first, Ct, (Entries.Green, 10_000));
        await world.TakeAsync(a.Id, second, Ct, (Entries.Green, 5_000));
        await world.TakeAsync(a.Id, loser, Ct, (3, 5_000));
        await world.TakeAsync(a.Id, tester, Ct, (Entries.Green, 50_000));
        await world.TakeAsync(a.Id, crowd, Ct, (Entries.Green, 20_000));
        await world.TakeAsync(a.Id, closedAccount, Ct, (Entries.Green, 30_000));
        await world.CloseAndSettleOnAsync(lease, a.Id, Entries.Green, 2, Ct);
        await world.PastEndAsync(a.Id, Ct);
        // Round B, refunded: first's 2,000 back, no net.
        var b = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(b.Id, first, Ct, (Entries.Red, 2_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, b.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, b.Id, Ct));
        // Round C, settled with red firing first and chamber 3 live, so green stands: second +5,000 more — 10,000 in all, as much as
        // first: the older id first.
        var c = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(c.Id, second, Ct, (Entries.Green, 5_000));
        await world.CloseAndSettleOnAsync(lease, c.Id, Entries.Red, 3, Ct);
        await world.PastEndAsync(c.Id, Ct);
        // Round D, closed and not settled: second's 50,000 on each of three gates counts for nothing yet, whatever the outcome it shows.
        var d = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(d.Id, second, Ct, (Entries.Green, 50_000), (Entries.Red, 50_000), (1, 50_000));
        await world.CloseAsync(lease, d.Id, Ct);

        await TamperAsync(
            world.Db,
            $"UPDATE identity.player SET is_test_account = true, username = 'e2e' || lpad(id::text, 9, '0') WHERE id = {tester.Id}; "
            + $"UPDATE identity.player SET kind = 3 WHERE id = {crowd.Id}; "
            + $"UPDATE identity.player SET status = 3 WHERE id = {closedAccount.Id}");

        var now = await world.Db.ScalarAsync<DateTime>("SELECT now()");
        var day = await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 20, Ct);
        Assert.Equal(new[] { new RussianRouletteWinner(first.Id, $"name{first.Id}", 10_000), new RussianRouletteWinner(second.Id, $"name{second.Id}", 10_000) }, day);
        Assert.Equal(new[] { first.Id }, (await store.ReadTopWinnersAsync(Utc(now).AddHours(-1), Utc(now).AddHours(1), 1, Ct)).Select(winner => winner.PlayerId));

        // The window starts at C's settlement (included): C's net alone.
        var settledC = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.russianroulette_round WHERE id = {c.Id}"));
        Assert.Equal(new[] { new RussianRouletteWinner(second.Id, $"name{second.Id}", 5_000) }, await store.ReadTopWinnersAsync(settledC, settledC.AddHours(1), 20, Ct));
        // Ending at A's settlement (excluded): nothing.
        var settledA = Utc(await world.Db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.russianroulette_round WHERE id = {a.Id}"));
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
