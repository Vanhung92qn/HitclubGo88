using System.Text.Json.Nodes;
using Games.Slots;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// What V571 brings (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4, step 1), on real PostgreSQL: Kim Cương AnyTwo under its canonical id
/// 2202, closed, with Sunwin's jackpot mould and no ledger account until its first spin. A database that never opens it — Sunwin's —
/// holds nothing of it, reconciles clean, and tells the deploy's probe a closed slot. Opened, it spins on its own pools.
/// </summary>
public sealed class KimCuongAnyTwoSchemaTests(PostgresFixture fixture)
{
    private const short Game = SlotMachines.KimCuongAnyTwoGid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_comes_in_closed_with_three_jackpots_and_no_account_no_bots_no_virtual_board_and_the_books_reconcile()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(2202, Game);
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Game}"));
        Assert.Equal("migration V571", await db.ScalarAsync<string>($"SELECT changed_by FROM game.game_switch WHERE game_id = {Game}"));
        Assert.Equal(
            "100:500000:100,1000:5000000:100,10000:50000000:100",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = {Game}"));
        // A pool for every stake its machine takes, and no other: each spin of it finds its pool.
        Assert.Equal(
            string.Join(',', SlotMachines.Of(Game)!.Stakes),
            await db.ScalarAsync<string>($"SELECT string_agg(stake::text, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = {Game}"));

        // Money never moved: no account of its jackpots (the spin below shows this count seeing one). Its bots have no
        // row, which is off: a portal turns them on when it opens the game. Its virtual board is on from V996 (the owner, 2026-12-26).
        Assert.Equal(0L, await JackpotAccountsAsync(db));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_bots WHERE game_id = {Game}"));
        Assert.Equal("V996", await db.ScalarAsync<string>($"SELECT changed_by FROM game.slot_virtual_board WHERE game_id = {Game} AND enabled"));

        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// The worker's <c>game-status 2202</c> on a database that has not opened it: closed by its migration, no lease, no round. The
    /// deploy's probe judges it as a game no lease drives, by its pools (deploy/scripts/game-probe.sh, the query of its list), and a
    /// closed one of those passes (game-probe.py, classify).
    /// </summary>
    [Fact]
    public async Task Game_status_tells_it_closed_with_no_lease_and_no_round_and_the_probe_counts_it_a_game_no_lease_drives()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var output = new StringWriter();
        var errors = new StringWriter();

        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(new GameSwitchStore(db.App), ["2202"], output, errors, Ct));

        Assert.Equal("", errors.ToString());
        var line = JsonNode.Parse(output.ToString())!.AsObject();
        Assert.Equal(2202, line["game"]!.GetValue<int>());
        Assert.False(line["switch"]!["open"]!.GetValue<bool>());
        Assert.Equal("migration V571", line["switch"]!["changed_by"]!.GetValue<string>());
        Assert.Null(line["lease"]);
        Assert.Null(line["round"]);
        Assert.Null(line["cadence"]);

        // game-probe.sh's list of the games no lease drives, as it asks it.
        var hosted = await db.ScalarAsync<string>(
            """
            SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM (
                SELECT game_id FROM game.card_game UNION SELECT game_id FROM game.poker_level UNION SELECT DISTINCT 408::smallint FROM game.chan_group
                UNION SELECT game_id FROM game.coup_bot_settings UNION SELECT game_id FROM game.slot_pool) AS g
            """);
        Assert.Contains("2202", hosted.Split(','));
        Assert.Contains("202", hosted.Split(','));
    }

    [Fact]
    public async Task Opened_it_spins_on_its_own_pools_its_first_spin_opens_their_account_and_the_books_reconcile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(Game, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var books = await world.BooksAsync();

        var spin = await world.SpinAsync(player, Game, 100, SlotWorld.TwentyLines, Ct);

        Assert.NotNull(spin.Taken);
        Assert.Equal(Game, await db.ScalarAsync<short>($"SELECT game_id FROM game.slot_spin WHERE id = {spin.Taken.SpinId}"));
        Assert.Equal(
            await world.PoolIdAsync(Game, 100),
            await db.ScalarAsync<long>($"SELECT pool_id FROM game.slot_spin WHERE id = {spin.Taken.SpinId}"));
        Assert.Equal(1L, await JackpotAccountsAsync(db));
        Assert.True(await world.PoolAsync(Game, 100, Ct) >= 500_000, "the house brings a pool to its seed in its first spin's transaction");
        Assert.Equal(books, await world.BooksAsync());

        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static Task<long> JackpotAccountsAsync(TestDatabase db) => db.ScalarAsync<long>(
        $"""
        SELECT count(*)
          FROM ledger.account AS a
          JOIN game.slot_pool AS p ON a.kind = {(short)AccountKind.SlotJackpot} AND a.owner_id = p.id
         WHERE p.game_id = {Game}
        """);

    private static LedgerReconciler ReconcilerOf(TestDatabase db) =>
        // A threshold no test reaches: no relay runs here, and the outbox fills with the spins' balance changes.
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());
}
