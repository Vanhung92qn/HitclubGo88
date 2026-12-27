using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// V772 on a database with rows (CLAUDE.md §4: a CHECK tried over an empty template proves nothing): before it, Tài Xỉu 100's jackpot asks of
/// every state, played through the store — popped (with its shares), cancelled (nobody on the side), and one standing on the round taking
/// bets. After it every row is as it was, origin 1; the two CHECKs are there and validated, and the trigger: a row written popped is the
/// rule's alone, a rule's row is popped, origin is 1 or 2, and the runtime role may not change it. The ask left standing pops at its close
/// as ever (origin 1); a round of the rule's dice pops nothing any more (the owner 2026-12-26); the reconciliation is clean over all of it.
/// </summary>
public sealed class TaiXiuJackpotByRuleMigrationTests(PostgresFixture fixture)
{
    /// <summary>
    /// The migration right before V772 (V771, MD5's bot settings): the rows are seeded there, and V772 is the one migration run over them
    /// (with any a later merge puts after it).
    /// </summary>
    private const string JustBeforeV772 = "20261222210000_TaiXiuMd5BotSettings";

    private const short GameId = TaiXiuClassicGame.GameId;

    private static readonly IConfiguration On = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:RegistrationOpen"] = "false",
            [$"Jackpot:Games:{GameId}:Enabled"] = "true",
        })
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Asks_of_every_state_stay_as_they_were_and_only_the_rule_writes_a_row_born_popped()
    {
        string? rowsBefore = null;
        TaiXiuLease? lease = null;
        long standing = 0;
        TestPlayer? player = null;
        await fixture.MigrateThroughWithStoresAsync(
            JustBeforeV772,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'jackpot_pop' AND column_name = 'origin'"));
                await using (var pool = db.Admin.CreateCommand($"UPDATE game.jackpot_pool SET amount = 2000000, seed = 1000000, contribution_bps = 100, cap = NULL WHERE game_id = {GameId}"))
                {
                    Assert.Equal(1, await pool.ExecuteNonQueryAsync(Ct));
                }

                var world = new TaiXiuWorld(db);
                var store = Store(db);
                lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held.");
                player = await world.PlayerAsync(1_000_000, Ct);
                var other = await world.PlayerAsync(1_000_000, Ct);

                // Popped: an ask on Tài over a bet on each side.
                var popped = await OpenAsync(world, store, lease);
                Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", "before V772", Ct)).Stands);
                await BetAsync(store, popped.Id, player, Side.Tai, 10_000);
                await BetAsync(store, popped.Id, other, Side.Xiu, 10_000);
                await world.MakeDueAsync(popped.Id, Ct);
                Assert.True(await store.CloseAsync(lease, popped.Id, new Dice(1, 3, 5), Ct));
                Assert.True(await store.SettleAsync(lease, popped.Id, Ct));

                // Cancelled: an ask on Xỉu, nobody there.
                var cancelled = await OpenAsync(world, store, lease);
                Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
                await BetAsync(store, cancelled.Id, player, Side.Tai, 10_000);
                await world.MakeDueAsync(cancelled.Id, Ct);
                Assert.True(await store.CloseAsync(lease, cancelled.Id, new Dice(2, 5, 6), Ct));
                Assert.True(await store.SettleAsync(lease, cancelled.Id, Ct));

                // Standing: an ask on Tài of the round taking bets, a bet on each side.
                standing = (await OpenAsync(world, store, lease)).Id;
                Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
                await BetAsync(store, standing, player, Side.Tai, 10_000);
                await BetAsync(store, standing, other, Side.Xiu, 10_000);

                Assert.Equal("1:1|2:1|3:1", await db.ScalarAsync<string>(
                    "SELECT string_agg(status || ':' || n, '|' ORDER BY status) FROM (SELECT status, count(*) AS n FROM game.jackpot_pop GROUP BY status) AS s"));
                Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share") > 0);
                rowsBefore = await RowsAsync(db, origin: false);
            },
            async db =>
            {
                // Every row as it was, origin 1.
                Assert.NotNull(rowsBefore);
                Assert.Equal(rowsBefore, await RowsAsync(db, origin: false));
                Assert.Equal("1:3", await db.ScalarAsync<string>("SELECT string_agg(DISTINCT origin::text, ',') || ':' || count(*) FROM game.jackpot_pop"));

                // The two CHECKs, validated — the third origin is V813's, a live table's source —; the trigger.
                Assert.Equal(
                    "ck_jackpot_pop_origin:t:CHECK ((origin = ANY (ARRAY[1, 2, 3])))|ck_jackpot_pop_rule_popped:t:CHECK (((origin = 1) OR (status = 2)))",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(conname || ':' || CASE WHEN convalidated THEN 't' ELSE 'f' END || ':' || pg_get_constraintdef(oid), '|' ORDER BY conname)
                          FROM pg_constraint WHERE conrelid = 'game.jackpot_pop'::regclass AND conname IN ('ck_jackpot_pop_origin', 'ck_jackpot_pop_rule_popped')
                        """));
                Assert.Equal(1L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM pg_trigger WHERE tgrelid = 'game.jackpot_pop'::regclass AND tgname = 'trg_jackpot_pop_born_popped' AND tgenabled = 'O'"));

                // As the runtime role (platform_app), the one that writes pops: a row written popped as an operator's is refused (GAM02); a
                // rule's row asked, and a fourth origin, by the CHECKs; a source's pop on a game without one (V813); origin is nobody's to change.
                var round = await db.ScalarAsync<long>($"SELECT max(round_id) FROM game.jackpot_pop WHERE status = 2");
                await RefusedAsync(db, "GAM02", Insert(round, status: 2, origin: 1, amount: "1000", results: "'{6,6,6}'"));
                await RefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(round + 100_000, status: 1, origin: 2, amount: "NULL", results: "NULL"));
                await RefusedAsync(db, PostgresErrorCodes.CheckViolation, Insert(round + 100_000, status: 3, origin: 4, amount: "NULL", results: "NULL", reason: "'test'"));
                await RefusedAsync(db, "GAM02", Insert(round + 100_000, status: 2, origin: 3, amount: "1000", results: "'{6,6,6}'"));
                await RefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, "UPDATE game.jackpot_pop SET origin = 2");

                // The table's owner is let be (it may drop the trigger as well): a fixture writes a pop whole. Rolled back.
                await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
                await using (var transaction = await connection.BeginTransactionAsync(Ct))
                {
                    await using var owner = new NpgsqlCommand(Insert(round + 100_000, status: 2, origin: 1, amount: "1000", results: "'{6,6,6}'"), connection, transaction);
                    Assert.Equal(1, await owner.ExecuteNonQueryAsync(Ct));
                    await transaction.RollbackAsync(Ct);
                }

                // The admin board shows each with its origin.
                Assert.Equal("1,1,1", await db.ScalarAsync<string>(
                    $"SELECT string_agg(a ->> 'origin', ',') FROM jsonb_array_elements(game.taixiu_admin_jackpot({GameId}::smallint) -> 'asks') AS a"));

                // The ask left standing pops at its close as ever: an operator's (origin 1).
                var store = Store(db);
                var world = new TaiXiuWorld(db);
                await world.MakeDueAsync(standing, Ct);
                Assert.True(await store.CloseAsync(lease!, standing, new Dice(1, 3, 5), Ct));
                Assert.True(await store.SettleAsync(lease!, standing, Ct));
                Assert.Equal("2:1:6:6:6", await db.ScalarAsync<string>(
                    $"SELECT p.status || ':' || p.origin || ':' || r.die1 || ':' || r.die2 || ':' || r.die3 FROM game.jackpot_pop AS p JOIN game.round AS r ON r.id = p.round_id WHERE p.round_id = {standing}"));

                // A round whose own result was the rule's — 1-1-1, two bets on Xỉu — pops nothing any more.
                var other = await world.PlayerAsync(1_000_000, Ct);
                var ruled = await OpenAsync(world, store, lease!);
                await BetAsync(store, ruled.Id, other, Side.Xiu, 5_000);
                await BetAsync(store, ruled.Id, other, Side.Xiu, 5_000);
                await BetAsync(store, ruled.Id, player!, Side.Tai, 10_000);
                await world.MakeDueAsync(ruled.Id, Ct);
                Assert.True(await store.CloseAsync(lease!, ruled.Id, new Dice(1, 1, 1), Ct));
                Assert.True(await store.SettleAsync(lease!, ruled.Id, Ct));
                Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {ruled.Id}"));

                var report = await new LedgerReconciler(
                        db.App,
                        new OutboxMonitor(db.App),
                        Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                        new RecordingLogger<LedgerReconciler>())
                    .RunAsync(Ct);
                Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
            });
    }

    private static TaiXiuRoundStore Store(TestDatabase db) => new(db.App, db.Ledger, TimeProvider.System, GameId, On);

    private static async Task<RoundRecord> OpenAsync(TaiXiuWorld world, TaiXiuRoundStore store, TaiXiuLease lease)
    {
        await world.MakePaidAsync(Ct);
        return await store.OpenAsync(lease, TaiXiuWorld.Parameters, Ct) ?? throw new InvalidOperationException("The round did not open.");
    }

    private static async Task BetAsync(TaiXiuRoundStore store, long roundId, TestPlayer player, Side side, long amount) =>
        Assert.Empty((await store.PostBetBatchAsync(TaiXiuWorld.Batch(roundId, TaiXiuWorld.Bet(player, side, amount)), Ct)).Refused);

    // Every pop and share as JSON, in one order; origin left out when asked (it is not there before V772).
    private static Task<string> RowsAsync(TestDatabase db, bool origin) =>
        db.ScalarAsync<string>(
            $"""
            SELECT coalesce((SELECT string_agg((to_jsonb(p){(origin ? string.Empty : " - 'origin'")})::text, '|' ORDER BY p.id) FROM game.jackpot_pop AS p), '')
                   || '#' || coalesce((SELECT string_agg(to_jsonb(s)::text, '|' ORDER BY s.pop_id, s.player_id) FROM game.jackpot_share AS s), '')
            """);

    private static string Insert(long round, int status, int origin, string amount, string results, string reason = "NULL") =>
        $"""
        INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, reason, amount, results, origin)
        VALUES ({GameId}, {round}, 1, 1, clock_timestamp(), 'the tests', {status}, {(status == 1 ? "NULL" : "clock_timestamp()")}, {reason}, {amount}, {results}, {origin})
        """;

    private static async Task RefusedAsync(TestDatabase db, string state, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(state, refused.SqlState);
    }
}
