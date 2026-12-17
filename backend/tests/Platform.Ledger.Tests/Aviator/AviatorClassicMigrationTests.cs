using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// V670 and V671 on a database with rows (CLAUDE.md §4: a CHECK or a guard tried over an empty template proves nothing; the lead, 2026-12-16:
/// "V670 widens CHECKs on tables shared with 506"): at the migration before them, Sun Phung (506) rounds of every state — settled with a
/// hand's, an automatic and a lost bet; popped, its open bet paid at the crash by the jackpot; its crash moved in flight; laid by auto-lose;
/// refunded; taking bets with an order waiting — and a Classic (2506) round settled. After them every row is as it was; the three CHECKs
/// are the wider ones, validated; the versions and Classic's pool are in. The round taking bets is drained then, as an operator drains
/// 506 before V735, which stops on a live round of the games it takes: voided through the store, its escrow empty, its bettors paid back
/// their stakes. And the reconciliation is clean over all of it at the end of the stream.
/// </summary>
public sealed class AviatorClassicMigrationTests(PostgresFixture fixture)
{
    private const string BeforeV670 = "20261215111000_XocDiaSevenGatesValidate";

    /// <summary>
    /// V733, the newest migration before V735, where the test compares the rows and drains the round of 506 still taking bets: V735 takes
    /// Sun Phung's switch and stops on a live round of it.
    /// </summary>
    private const string BeforeV735 = "20261221040000_RemoveGames426And415And422";

    // Sun Phung's gid: its game left the line in cleanup 2F, its rows before V670 are this test's.
    private const short SunPhung = 506;
    private const short Classic = ClassicRules.GameId;

    /// <summary>
    /// Sun Phung as it played before V670, in numbers: its damped curve to ×100, its schedule (8 s, 3 s, 1 s, 3 s), an ordinary round
    /// flying to the cap, and a pop crashing at ×5.00 at least, resting 7 s longer, its open bets won at the crash.
    /// </summary>
    private static readonly AviatorVersion SunPhungBeforeV670 = new(
        new RateCurve(speedPerSecond: 0.058, dampingPerSecond: 0.0001, cap: 10_000),
        new RoundSchedule(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)),
        10_000,
        new AviatorJackpotRule((crashRate, _) => Math.Max(crashRate, 500), TimeSpan.FromSeconds(7), openBetsWinAtCrash: true));

    /// <summary>
    /// Every table whose rows V670 must leave, each row as JSON, in a fixed order; the rows it adds aside. A table keyed by game is read
    /// for the Aviator games it held before V670 — the migrations after V670 up to the end add their games' rows (V710's switch of 3012)
    /// and take away others' (V730 to V733's switches): the pools, Sun Phung's, the one before Classic's, which V670 adds; the switches,
    /// Classic's.
    /// </summary>
    private static readonly (string Table, string Order, string? Games)[] Tables =
    [
        ("aviator_round", "t.id", null),
        ("aviator_bet", "t.id", null),
        ("aviator_crash_order", "t.id", null),
        ("jackpot_pop", "t.id", null),
        ("jackpot_share", "t.pop_id, t.player_id", null),
        ("jackpot_pool", "t.game_id", "506"),
        ("game_switch", "t.game_id", "2506"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_of_every_state_stay_and_the_checks_are_wider_and_validated()
    {
        var rows = new Dictionary<string, string>();
        AviatorLease? lease = null;
        long taking = 0;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV670,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'game' AND table_name = 'aviator_version'"));
                (lease, taking) = await SeedAsync(db);
                foreach (var (table, order, games) in Tables)
                {
                    rows[table] = await RowsAsync(db, table, order, games);
                }

                // Classic's pool is not there yet: V670 brings it.
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pool WHERE game_id = 2506"));

                // The rows of every state are there: rounds settled (2506's too), refunded and taking bets; bets of the four fates, one paid
                // by the jackpot; orders of the three kinds, applied, cancelled and waiting; a pop with its shares.
                Assert.Equal("506:1:1|506:3:4|506:4:1|2506:3:1", await db.ScalarAsync<string>(
                    "SELECT string_agg(game_id || ':' || status || ':' || n, '|' ORDER BY game_id, status) FROM (SELECT game_id, status, count(*) AS n FROM game.aviator_round GROUP BY 1, 2) AS s"));
                Assert.Equal("1:f|2:f|2:t|3:f|4:f", await db.ScalarAsync<string>(
                    "SELECT string_agg(DISTINCT status || ':' || CASE WHEN jackpot THEN 't' ELSE 'f' END, '|' ORDER BY status || ':' || CASE WHEN jackpot THEN 't' ELSE 'f' END) FROM game.aviator_bet"));
                Assert.Equal("1:1|1:2|1:3|2:2|3:2", await db.ScalarAsync<string>(
                    "SELECT string_agg(DISTINCT kind || ':' || status, '|' ORDER BY kind || ':' || status) FROM game.aviator_crash_order"));
                Assert.Equal("506:2", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || status, '|') FROM game.jackpot_pop"));
            },
            async db =>
            {
                foreach (var (table, order, games) in Tables)
                {
                    Assert.True(rows[table].Length > 2, $"{table}: no rows seeded before V670");
                    Assert.Equal(rows[table], await RowsAsync(db, table, order, games));
                }

                // The three CHECKs: the wider ones, validated (V671).
                Assert.Equal(
                    "ck_aviator_bet_won:t:t,ck_aviator_crash_order_rate:t:t,ck_aviator_round_crash:t:t",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(conname || ':' || CASE WHEN convalidated THEN 't' ELSE 'f' END || ':'
                                          || CASE WHEN pg_get_constraintdef(oid) LIKE '%200000%' AND pg_get_constraintdef(oid) NOT LIKE '%10000)%' THEN 't' ELSE 'f' END,
                                          ',' ORDER BY conname)
                          FROM pg_constraint
                         WHERE connamespace = 'game'::regnamespace AND conname IN ('ck_aviator_round_crash', 'ck_aviator_bet_won', 'ck_aviator_crash_order_rate')
                        """));
                Assert.Equal("506:10000:10000:t,2506:200000:90000:f", await db.ScalarAsync<string>(
                    "SELECT string_agg(game_id || ':' || curve_cap || ':' || ordinary_ceiling || ':' || CASE WHEN open_bets_win_on_pop THEN 't' ELSE 'f' END, ',' ORDER BY game_id) FROM game.aviator_version"));
                Assert.Equal("50000000|50000000|650|", await db.ScalarAsync<string>(
                    "SELECT amount || '|' || seed || '|' || contribution_bps || '|' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = 2506"));

                // The round of 506 taking bets, drained through the store as a host that stops drains it: frozen, then voided. Read back
                // from the database: the round voided, its escrow empty, each bettor's main up by exactly what they staked on it.
                var escrow = $"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.AviatorRoundEscrow} AND owner_id = {taking}";
                Assert.Equal(20_000L, await db.ScalarAsync<long>(escrow));
                var refunded = await db.ScalarAsync<string>(BettorsOf(taking, "a.balance + b.staked"));
                var sunPhung = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, SunPhung, open: false, SunPhungBeforeV670);
                Assert.True(await sunPhung.Store.FreezeForDrainAsync(lease!, taking, Ct));
                Assert.True(await sunPhung.Store.VoidAsync(lease!, taking, Ct));
                Assert.Equal((short)AviatorRoundStatus.Voided, await db.ScalarAsync<short>($"SELECT status FROM game.aviator_round WHERE id = {taking}"));
                Assert.Equal(0L, await db.ScalarAsync<long>(escrow));
                Assert.Equal(refunded, await db.ScalarAsync<string>(BettorsOf(taking, "a.balance")));
                Assert.Equal(
                    $"{(short)AviatorBetStatus.Refunded}:2",
                    await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || n, '|') FROM (SELECT status, count(*) AS n FROM game.aviator_bet WHERE round_id = {taking} GROUP BY 1) AS s"));
            },
            BeforeV735,
            atLatest: async db => report = await ReconcileAsync(db));

        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// Each bettor of <paramref name="round"/> with <paramref name="balance"/> read from their main account, "player:balance" in the players'
    /// order; <c>b.staked</c> is what they staked on the round in all.
    /// </summary>
    private static string BettorsOf(long round, string balance) =>
        $"""
        SELECT string_agg(b.player_id || ':' || ({balance}), ',' ORDER BY b.player_id)
          FROM (SELECT player_id, sum(stake) AS staked FROM game.aviator_bet WHERE round_id = {round} GROUP BY player_id) AS b
          JOIN ledger.account AS a ON a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = b.player_id
        """;

    // Sun Phung's rounds of every state, then Classic's one; Sun Phung's lease and its round taking bets.
    private static async Task<(AviatorLease Lease, long Taking)> SeedAsync(TestDatabase db)
    {
        var world = await WorldBeforeV670Async(db, SunPhung, AviatorWorld.SignUpClosed, SunPhungBeforeV670);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.Players.PlayerAsync(1_000_000, Ct);
        var second = await world.Players.PlayerAsync(1_000_000, Ct);

        // Settled: an order set twice before the flight (the first cancelled, the second applied), a hand cashed out, an automatic rate
        // paid, a bet lost.
        var settled = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 2, 10_000, 150), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 10_000), Ct)).Refusal);
        Assert.Equal("ground", (string?)(await SetAsync(db, 400))["phase"]);
        Assert.Equal("ground", (string?)(await SetAsync(db, 500))["phase"]);
        await world.LiftAsync(lease, settled.Id, 900, flownMs: 3_000, cancellationToken: Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await world.Store.CashOutAsync(first.Id, 1, Ct)).Fate);
        await EndAsync(world, lease, settled.Id);

        // Popped: the open hand paid at the crash by the jackpot, the automatic rate as ever.
        var popped = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 10_000, 150), Ct)).Refusal);
        Assert.NotNull((await AskAsync(db))["id"]);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, popped.Id, Ct));
        Assert.True(await world.Store.FlyAsync(lease, popped.Id, new AviatorFlightDraw(120, 0), JackpotClose.Nothing, Ct));
        Assert.True((await world.Store.ReadRoundAsync(popped.Id, Ct))!.Jackpot);
        await EndAsync(world, lease, popped.Id);

        // Moved in flight, then settled.
        var moved = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000, 200), Ct)).Refusal);
        await world.LiftAsync(lease, moved.Id, 500, cancellationToken: Ct);
        Assert.Equal("flight", (string?)(await SetAsync(db, 300))["phase"]);
        await EndAsync(world, lease, moved.Id);

        // Laid by auto-lose, then settled; auto-lose off again.
        await AutoLoseAsync(db, 100);
        var autoLost = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 10_000, 300), Ct)).Refusal);
        await world.LiftAsync(lease, autoLost.Id, 800, cancellationToken: Ct);
        Assert.Equal(299, (await world.Store.ReadRoundAsync(autoLost.Id, Ct))!.CrashRate);
        await EndAsync(world, lease, autoLost.Id);
        await AutoLoseAsync(db, 0);

        // Refunded.
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.True(await world.Store.FreezeForDrainAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(60), Ct);

        // Taking bets, an order waiting for its take-off.
        var taking = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 10_000, 200), Ct)).Refusal);
        Assert.Equal("ground", (string?)(await SetAsync(db, 250))["phase"]);

        // Classic, settled: a hand lost, an automatic rate paid.
        var classic = await WorldBeforeV670Async(db, Classic);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var round = await classic.OpenAsync(classicLease, Ct);
        Assert.Null((await classic.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.Null((await classic.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 10_000, 150), Ct)).Refusal);
        await classic.LiftAsync(classicLease, round.Id, 700, cancellationToken: Ct);
        await classic.CrashAsync(classicLease, round.Id, Ct);

        await world.AssertBooksBalanceAsync();
        return (lease, taking.Id);
    }

    // Past the round's crash, settled, and past its rest: the next round may open.
    private static async Task EndAsync(AviatorWorld world, AviatorLease lease, long roundId)
    {
        await world.CrashAsync(lease, roundId, Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(60), Ct);
    }

    private static Task<string> RowsAsync(TestDatabase db, string table, string order, string? games) =>
        db.ScalarAsync<string>($"SELECT coalesce(json_agg(t ORDER BY {order})::text, '[]') FROM game.{table} AS t WHERE {(games is null ? "true" : $"t.game_id IN ({games})")}");

    // A game's world on the schema before V670, its switch opened through the store's toggle alone: SetAsync reads the game's status
    // beside the toggle, and that read names round tables of migrations after V670 (Keno 2415's, V690).
    private static async Task<AviatorWorld> WorldBeforeV670Async(TestDatabase db, short game, IConfiguration? configuration = null, AviatorVersion? version = null)
    {
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            Assert.NotNull(await GameSwitchStore.ToggleAsync(connection, transaction, game, open: true, "the tests", "open for the tests", Ct));
            await transaction.CommitAsync(Ct);
        }

        return await AviatorWorld.CreateAsync(db, Ct, configuration, game, open: false, version);
    }

    // Game 506's ask, as the panel asked it before V670: its ask function (V203) as backoffice_app. JackpotPopAdmin pops no 506 now.
    private static async Task<JsonNode> AskAsync(TestDatabase db)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_ask_aviator_jackpot(506::smallint, 0::smallint, 'admin:owner', NULL)::text");
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task<JsonNode> SetAsync(TestDatabase db, int crashRate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash(506::smallint, $1, $2, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)SunPhungBeforeV670.Curve.MsOf(crashRate) });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task AutoLoseAsync(TestDatabase db, int percent)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES ({SunPhung}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:owner')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A reconciliation of the whole database, as the worker runs it. Run at the end of the stream (the fixture's atLatest).</summary>
    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);
}
