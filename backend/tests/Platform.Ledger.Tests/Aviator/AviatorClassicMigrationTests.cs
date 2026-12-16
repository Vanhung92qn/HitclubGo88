using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Games.Aviator.SunPhung;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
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
/// are the wider ones, validated; the versions and Classic's pool are in; the reconciliation is clean over all of it; and the round that
/// was taking bets flies to its waiting order and settles under the new guards.
/// </summary>
public sealed class AviatorClassicMigrationTests(PostgresFixture fixture)
{
    private const string BeforeV670 = "20261215111000_XocDiaSevenGatesValidate";

    private const short SunPhung = SunPhungRules.GameId;
    private const short Classic = ClassicRules.GameId;

    /// <summary>
    /// Every table whose rows V670 must leave, each row as JSON, in a fixed order; the rows it adds aside. A table keyed by game is read
    /// for the games it held before V670 alone: V670 adds Classic's pool, and the migrations of other games after it add their own rows
    /// (V710's switch of 3012) — the stream runs to its end.
    /// </summary>
    private static readonly (string Table, string Order, bool ByGame)[] Tables =
    [
        ("aviator_round", "t.id", false),
        ("aviator_bet", "t.id", false),
        ("aviator_crash_order", "t.id", false),
        ("jackpot_pop", "t.id", false),
        ("jackpot_share", "t.pop_id, t.player_id", false),
        ("jackpot_pool", "t.game_id", true),
        ("game_switch", "t.game_id", true),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_of_every_state_stay_the_checks_are_wider_and_validated_and_sun_phung_plays_on()
    {
        var rows = new Dictionary<string, string>();
        var where = new Dictionary<string, string>();
        AviatorLease? sunPhungLease = null;
        TestPlayer? first = null;
        TestPlayer? second = null;
        long live = 0;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV670,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'game' AND table_name = 'aviator_version'"));
                (sunPhungLease, first, second, live) = await SeedAsync(db);
                foreach (var (table, order, byGame) in Tables)
                {
                    where[table] = byGame
                        ? $"t.game_id IN ({await db.ScalarAsync<string>($"SELECT string_agg(game_id::text, ',') FROM game.{table}")})"
                        : "true";
                    rows[table] = await RowsAsync(db, table, order, where[table]);
                }

                // Classic's pool is not there yet: V670 brings it.
                Assert.DoesNotContain("2506", where["jackpot_pool"], StringComparison.Ordinal);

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
                foreach (var (table, order, _) in Tables)
                {
                    Assert.True(rows[table].Length > 2, $"{table}: no rows seeded before V670");
                    Assert.Equal(rows[table], await RowsAsync(db, table, order, where[table]));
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
                await AssertReconcilesCleanAsync(db);

                // Sun Phung plays on: the round that was taking bets flies to the order waiting for it and settles under the new guards.
                var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
                await world.LiftAsync(sunPhungLease!, live, 900, cancellationToken: Ct);
                Assert.Equal(250, (await world.Store.ReadRoundAsync(live, Ct))!.CrashRate);
                await world.CrashAsync(sunPhungLease!, live, Ct);
                Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(live, first!.Id, 1, Ct)).Status);
                Assert.Equal((AviatorBetStatus.CashedOut, (int?)200), Fate(await world.BetRowAsync(live, second!.Id, 1, Ct)));
                await world.AssertBooksBalanceAsync();
                await AssertReconcilesCleanAsync(db);
            });
    }

    // Sun Phung's rounds of every state, then Classic's one: the lease Sun Phung's last round is held by, the two players, and that round.
    private static async Task<(AviatorLease Lease, TestPlayer First, TestPlayer Second, long Live)> SeedAsync(TestDatabase db)
    {
        var world = await WorldBeforeV670Async(db, AviatorWorld.GameId, AviatorWorld.SignUpClosed);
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
        Assert.True((await new AviatorJackpotAsker(db.App, SunPhung).AskAsync(SunPhung, 0, "admin:owner", null, Ct)).Stands);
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
        var live = await world.OpenAsync(lease, Ct);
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
        return (lease, first, second, live.Id);
    }

    // Past the round's crash, settled, and past its rest: the next round may open.
    private static async Task EndAsync(AviatorWorld world, AviatorLease lease, long roundId)
    {
        await world.CrashAsync(lease, roundId, Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(60), Ct);
    }

    private static (AviatorBetStatus Status, int? Rate) Fate(AviatorBetRow row) => (row.Status, row.CashRate);

    private static Task<string> RowsAsync(TestDatabase db, string table, string order, string where) =>
        db.ScalarAsync<string>($"SELECT coalesce(json_agg(t ORDER BY {order})::text, '[]') FROM game.{table} AS t WHERE {where}");

    // A game's world on the schema before V670, its switch opened through the store's toggle alone: SetAsync reads the game's status
    // beside the toggle, and that read names round tables of migrations after V670 (Keno 2415's, V690).
    private static async Task<AviatorWorld> WorldBeforeV670Async(TestDatabase db, short game, IConfiguration? configuration = null)
    {
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            Assert.NotNull(await GameSwitchStore.ToggleAsync(connection, transaction, game, open: true, "the tests", "open for the tests", Ct));
            await transaction.CommitAsync(Ct);
        }

        return await AviatorWorld.CreateAsync(db, Ct, configuration, game, open: false);
    }

    private static async Task<JsonNode> SetAsync(TestDatabase db, int crashRate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash(506::smallint, $1, $2, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)Games.Aviator.SunPhung.SunPhungRules.Curve.MsOf(crashRate) });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task AutoLoseAsync(TestDatabase db, int percent)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (506, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:owner')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }
}
