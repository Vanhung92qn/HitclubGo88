using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's jackpot as it is shown away from its round (Pha 3, C4b; docs/THIET-KE-HU.md §13.8): what a close leaves for its 1003, the
/// history of the pops (1013) and the lobby's pool — never a pop before its round is settled. And a close cancelled in its jackpot step.
/// </summary>
public sealed partial class TaiXiuJackpotTests
{
    /// <summary>
    /// The main test's round (a crowd chunk refunded in part on the popped side). Closed: the 1003's read says the seed and what popped; no
    /// history lists the pop, and the lobby shows what popped, not the seed. Settled: the history lists it, each name with what it matched
    /// as the session detail (1007) shows it; the lobby shows the pool.
    /// </summary>
    [Fact]
    public async Task A_pop_is_in_no_history_and_the_lobby_shows_what_it_popped_until_its_round_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var history = new TaiXiuClassicJackpotHistoryStore(db.App);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var b = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 30_000);
        await table.BetAsync(round.Id, bot, Side.Tai, 10_000);
        await table.CrowdAsync(round.Id, Side.Tai, (801, 40_000), (802, 20_000));
        await table.BetAsync(round.Id, b, Side.Tai, 20_000);
        await table.BetAsync(round.Id, r, Side.Xiu, 70_000);
        Assert.Equal(Pool, await history.ReadShownPoolAsync(Ct));

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));

        // The pool row is back at its seed; the 1003 tells it with what popped. Neither the history nor the lobby says so yet.
        Assert.Equal(new TaiXiuJackpotAtClose(Seed, 2_001_400), await table.Store.ReadJackpotAtCloseAsync(round.Id, Ct));
        Assert.Equal(new TaiXiuJackpotPage([], 0, 0), await table.Store.ReadJackpotPopsAsync(0, 100, Ct));
        Assert.Equal(2_001_400, await history.ReadShownPoolAsync(Ct));

        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        var page = await table.Store.ReadJackpotPopsAsync(0, 100, Ct);
        Assert.Equal((1L, 0L), (page.TaiPops, page.XiuPops));
        var pop = Assert.Single(page.Pops);
        var decidedAt = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT decided_at FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal((round.Sid, (short)Side.Tai, 2_001_400L, decidedAt, 70_000L), (pop.Sid, pop.Gate, pop.Amount, pop.At, pop.Matched));
        // The largest share first; the shares add up to what popped.
        Assert.Equal(
            [("crowdname801", 30_000L, 857_743L), ($"name{a.Id}", 30_000L, 857_743L), ($"name{bot.Id}", 10_000L, 285_914L)],
            pop.Winners.Select(w => (w.DisplayName, w.Stake, w.Won)).OrderByDescending(w => w.Won).ThenBy(w => w.DisplayName, StringComparer.Ordinal));
        Assert.Equal(pop.Winners.Select(w => w.Won).OrderDescending(), pop.Winners.Select(w => w.Won));
        Assert.Equal(pop.Amount, pop.Winners.Sum(w => w.Won));
        // Each name with what the session detail shows it matched on the popped side (the lead's condition 1 of C4: the 1013 a client
        // reads is the 1007 of the same session).
        var detail = await table.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct);
        Assert.Equal(
            detail!.Bets
                .Where(bet => bet.Side == Side.Tai && bet.Amount > bet.Refund)
                .GroupBy(bet => bet.DisplayName)
                .Select(name => $"{name.Key}:{name.Sum(bet => bet.Amount - bet.Refund)}")
                .Order(StringComparer.Ordinal),
            pop.Winners.Select(w => $"{w.DisplayName}:{w.Stake}").Order(StringComparer.Ordinal));
        Assert.Equal(Seed, await history.ReadShownPoolAsync(Ct));

        // A round that pops nothing: the 1003's read says the pool and no pop.
        var next = await table.OpenAsync();
        await table.BetAsync(next.Id, a, Side.Tai, 10_000);
        await table.BetAsync(next.Id, r, Side.Xiu, 10_000);
        await table.World.MakeDueAsync(next.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, next.Id, Nine, Ct));
        Assert.Equal(new TaiXiuJackpotAtClose(Seed + 200, null), await table.Store.ReadJackpotAtCloseAsync(next.Id, Ct));
        Assert.Equal(Seed + 200, await history.ReadShownPoolAsync(Ct));
    }

    /// <summary>
    /// Two pops, Tài then Xỉu, and an ask cancelled: pages of one, newest first; past the last, none — the counts of each side as ever. A
    /// cancelled ask is no pop.
    /// </summary>
    [Fact]
    public async Task The_history_pages_the_pops_newest_first_and_counts_each_side()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (first, _, _, _) = await table.PopAsync();
        Assert.True(await table.Store.SettleAsync(table.Lease, first.Id, Ct));

        // Xỉu pops: a real player 10,000 there against a bot's 10,000 on Tài — 200 in, seed + 200 to the player.
        var second = await table.OpenAsync();
        var player = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(second.Id, player, Side.Xiu, 10_000);
        await table.BetAsync(second.Id, bot, Side.Tai, 10_000);
        await table.World.MakeDueAsync(second.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, second.Id, Thirteen, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, second.Id, Ct));

        // An ask on Tài where nobody bet: cancelled at the close.
        var third = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(third.Id, player, Side.Xiu, 10_000);
        await table.World.MakeDueAsync(third.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, third.Id, Thirteen, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, third.Id, Ct));
        Assert.Equal(3, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {third.Id}"));

        var newest = await table.Store.ReadJackpotPopsAsync(0, 1, Ct);
        Assert.Equal((1L, 1L), (newest.TaiPops, newest.XiuPops));
        var shown = Assert.Single(newest.Pops);
        Assert.Equal((second.Sid, (short)Side.Xiu, Seed + 200, 10_000L), (shown.Sid, shown.Gate, shown.Amount, shown.Matched));
        Assert.Equal([($"name{player.Id}", 10_000L, Seed + 200)], shown.Winners.Select(w => (w.DisplayName, w.Stake, w.Won)));
        var older = await table.Store.ReadJackpotPopsAsync(1, 1, Ct);
        Assert.Equal((first.Sid, (short)Side.Tai, 2_000_200L), (Assert.Single(older.Pops).Sid, older.Pops[0].Gate, older.Pops[0].Amount));
        Assert.Equal(new TaiXiuJackpotPage([], 1, 1), await table.Store.ReadJackpotPopsAsync(2, 1, Ct));
        Assert.Equal([second.Sid, first.Sid], (await table.Store.ReadJackpotPopsAsync(0, 100, Ct)).Pops.Select(p => p.Sid));
    }

    /// <summary>
    /// A close cancelled while its jackpot step waits for the pool's row (another session holds it): the cancellation is no jackpot fault
    /// — the narrow catch lets it through, and the close ends there (the lead's optional test, after its M1). The round still takes no
    /// more bets but stays open in the database, the pool row and the ask as they were; the next close pops once.
    /// </summary>
    [Fact]
    public async Task A_close_cancelled_while_its_jackpot_step_waits_for_the_pool_keeps_nothing_and_the_next_close_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var player = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, player, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        var poolBefore = await PoolRowAsync(db);

        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new Npgsql.NpgsqlCommand($"SELECT 1 FROM game.jackpot_pool WHERE game_id = {GameId} FOR UPDATE", holder, holding))
        {
            await hold.ExecuteScalarAsync(Ct);
        }

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var closing = table.Store.CloseAsync(table.Lease, round.Id, Nine, cancel.Token);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, holder.ProcessID, 1, Ct));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closing);
        await holding.RollbackAsync(Ct);

        Assert.Equal("1:-", await db.ScalarAsync<string>($"SELECT status || ':' || coalesce(die1::text, '-') FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(poolBefore, await PoolRowAsync(db));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));

        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.Equal("2:6:6:6:2000200", await db.ScalarAsync<string>(
            $"SELECT r.status || ':' || r.die1 || ':' || r.die2 || ':' || r.die3 || ':' || p.amount FROM game.round AS r JOIN game.jackpot_pop AS p ON p.round_id = r.id WHERE r.id = {round.Id}"));
        Assert.Equal(Seed, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }
}
