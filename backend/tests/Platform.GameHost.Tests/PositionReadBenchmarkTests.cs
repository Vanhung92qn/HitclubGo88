using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// A herd of snapshots' own reads on real PostgreSQL, as a colour switch sends one: every minigame client logs in again
/// and sends its 1005 within the same moment, and each snapshot reads its player's own position in the round (review
/// P-4, P-5). NOT a CI check: its numbers only mean something on a machine doing nothing else, and say so about the one
/// it ran on.
/// </summary>
/// <remarks>
/// Two paths, herd by herd in turn, so that both meet the same machine: "one read a snapshot" — each ask its own
/// statement through the database door, as <see cref="TaiXiuNarrator.SnapshotAsync"/> reads it
/// (<c>database.BoundedAsync(store.ReadPositionAsync)</c>, written out here) — and "read together", the
/// <see cref="TaiXiuPositionReader"/>: registered, started, and not asked by the narrator yet (its wiring is in the
/// backlog: docs/THIET-KE-P5.md §4.12) — this measures what the wiring buys. In the regime a host is in when a herd comes
/// (<see cref="BalanceReadBenchmarkTests"/>, its second): the thread pool's queue kept loaded with unrelated work, each
/// ask made from outside the pool, each asker doing a step of work with its answer — its snapshot encoded and queued —
/// before it counts as delivered. Twice: with the asks made on the pool, each by a worker when its turn comes — as a
/// socket's work loop makes a 1005's, and the measurement to read — and with all of them made by one thread outside
/// the pool, the balances' benchmark's way: there "one read a snapshot" is held back by that one thread, which sends
/// each statement itself ("asks made by" says how long it took), and the two paths do not meet the same herd.
/// The door is the host's own (24 permits) over a pool of the runtime role as large as a
/// game host's (40). The table holds 200,000 positions, 20,000 of them in the round asked for; every second asker has
/// one. Knobs: <c>POSITION_BENCH=1</c> enables it, <c>POSITION_BENCH_ASKS</c> (default 10,000),
/// <c>POSITION_BENCH_HERDS</c> (default 10, after one that warms the pool up), and the regime's own, shared with the
/// balances' benchmark: <c>BALANCE_BENCH_STEP_US</c> (50), <c>BALANCE_BENCH_BACKLOG</c> (2,000),
/// <c>BALANCE_BENCH_POOL_THREADS</c> (14). Run it with <c>DOTNET_PROCESSOR_COUNT</c> set to the CPUs a host has.
/// Reported for each herd: the statements sent and the pairs they carried, by when the last ask was made, when the last
/// answer was delivered, and how long each ask waited for its own.
/// </remarks>
public sealed class PositionReadBenchmarkTests(PostgresFixture fixture)
{
    /// <summary>A game host's pool (deploy/compose.yml: Maximum Pool Size=40).</summary>
    private const int HostPoolSize = 40;

    /// <summary>Players with a position in the round asked for: ids <see cref="FirstBettor"/> + 1 and up.</summary>
    private const int Bettors = 20_000;

    private const long FirstBettor = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_herd_of_own_positions_as_every_client_subscribes_again_statements_and_time_to_the_last_answer()
    {
        if (Environment.GetEnvironmentVariable("POSITION_BENCH") != "1")
        {
            Assert.Skip("A measurement, not a CI check: runs only with POSITION_BENCH=1, on a machine doing nothing else.");
        }

        var asks = BalanceReadBenchmarkTests.ReadInt("POSITION_BENCH_ASKS", 10_000);
        var herds = BalanceReadBenchmarkTests.ReadInt("POSITION_BENCH_HERDS", 10);
        var step = TimeSpan.FromMicroseconds(BalanceReadBenchmarkTests.ReadInt("BALANCE_BENCH_STEP_US", 50));
        var backlog = BalanceReadBenchmarkTests.ReadInt("BALANCE_BENCH_BACKLOG", 2_000);
        var poolThreads = BalanceReadBenchmarkTests.ReadInt("BALANCE_BENCH_POOL_THREADS", 14);
        var output = TestContext.Current.TestOutputHelper;

        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await FillAsync(db, round.Id);
        await using var pool = RuntimeLedger.CreateDataSource(db, builder => builder.MaxPoolSize = HostPoolSize);
        var store = new TaiXiuRoundStore(pool, TestDatabase.LedgerOver(pool), TimeProvider.System, TaiXiuClassicGame.GameId);

        using var realtime = new RealtimeMetrics(TestMeterFactory.Shared);
        using var gate = new DatabaseGate(realtime, TimeProvider.System);
        var database = new DatabaseWork(new NoLedger(), TimeProvider.System, gate);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        long statements = 0;
        long pairs = 0;
        // The host's reader, its statements counted as they go to the store.
        await using var reader = new TaiXiuPositionReader(
            (keys, token) =>
            {
                Interlocked.Increment(ref statements);
                Interlocked.Add(ref pairs, keys.Count);
                return store.ReadPositionsAsync(keys, token);
            },
            database,
            metrics,
            TimeProvider.System,
            NullLogger.Instance);
        await reader.StartAsync(Ct);

        // Every second asker bet in the round; the others — and whoever is past the round's bettors — did not.
        static long PlayerOf(long asker) => asker % 2 == 0 ? FirstBettor + asker : (2 * FirstBettor) + asker;
        static bool Right(long asker, PositionRecord? position) =>
            asker % 2 == 0 && asker <= Bettors
                ? position is { } own && own.PlayerId == PlayerOf(asker) && own.Stake == 1_000 + asker
                : position is null;

        // One read a snapshot, as it was: its own statement, its own permit of the door, its own budget.
        Task<PositionRecord?> AloneAsync(long asker, CancellationToken cancellationToken) =>
            database.BoundedAsync(
                token =>
                {
                    Interlocked.Increment(ref statements);
                    Interlocked.Increment(ref pairs);
                    return store.ReadPositionAsync(round.Id, PlayerOf(asker), token);
                },
                cancellationToken);
        Task<PositionRecord?> TogetherAsync(long asker, CancellationToken cancellationToken) => reader.AskAsync((round.Id, PlayerOf(asker)), cancellationToken);

        ThreadPool.GetMaxThreads(out var workersBefore, out var completionsBefore);
        ThreadPool.GetMinThreads(out var workersAtLeast, out _);
        ThreadPool.SetMaxThreads(Math.Max(poolThreads, workersAtLeast), completionsBefore);
        try
        {
            output?.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"own positions herd benchmark: {asks} asks at once, {herds} herds of each path after a warm-up; {Bettors} positions in the round among {10 * Bettors}; gate {DatabaseGate.Permits} permits, pool {HostPoolSize}; a step of {step.TotalMicroseconds:0} us; the pool's queue kept at {backlog} unrelated items or more; pool threads {workersAtLeast} to {Math.Max(poolThreads, workersAtLeast)}; {Environment.ProcessorCount} CPUs seen, {Environment.OSVersion}"));
            output?.WriteLine(Herd.Header);
            var results = new List<Herd>();
            for (var herd = 0; herd <= herds; herd++)
            {
                foreach (var onThePool in new[] { true, false })
                {
                    foreach (var (path, ask) in new (string, Func<long, CancellationToken, Task<PositionRecord?>>)[] { ("one read a snapshot", AloneAsync), ("read together", TogetherAsync) })
                    {
                        Interlocked.Exchange(ref statements, 0);
                        Interlocked.Exchange(ref pairs, 0);
                        var times = await BalanceReadBenchmarkTests.HostHerdAsync(asks, TimeSpan.Zero, step, backlog, ask, Right, onThePool);
                        var result = new Herd(
                            path + (onThePool ? ", asked on the pool" : ", asked by one thread"),
                            asks,
                            times.Right,
                            Interlocked.Read(ref statements),
                            Interlocked.Read(ref pairs),
                            times.AsksMadeByMs,
                            times.LastDeliveredMs,
                            times.AskToDeliveredMs);
                        if (herd > 0)
                        {
                            // The first opens the pool's connections: not a herd a running host meets.
                            output?.WriteLine(result.ToRow());
                            results.Add(result);
                        }
                    }
                }
            }

            foreach (var mode in results.GroupBy(result => result.Mode))
            {
                output?.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{mode.Key}, median of {mode.Count()} herds (least to most): statements {Middle(mode, r => r.Statements)}; asks made by {Middle(mode, r => r.AsksMadeByMs)} ms; last delivered {Middle(mode, r => r.LastDeliveredMs)} ms; ask to delivered p50 {Middle(mode, r => r.AskToDeliveredMs.P50)}, p99 {Middle(mode, r => r.AskToDeliveredMs.P99)} ms"));
            }

            Assert.All(results, result => Assert.Equal(asks, result.Right));
            Assert.All(results.Where(result => result.Mode.StartsWith("one read a snapshot", StringComparison.Ordinal)), result => Assert.Equal(asks, result.Statements));
        }
        finally
        {
            ThreadPool.SetMaxThreads(workersBefore, completionsBefore);
        }
    }

    private static string Middle(IEnumerable<Herd> herds, Func<Herd, double> of)
    {
        var sorted = herds.Select(of).Order().ToArray();
        return string.Create(CultureInfo.InvariantCulture, $"{sorted[sorted.Length / 2]:0.0} ({sorted[0]:0.0} to {sorted[^1]:0.0})");
    }

    /// <summary>
    /// 200,000 positions — <see cref="Bettors"/> players in the round and in nine round ids after it — written as the
    /// OWNER with the triggers and the foreign keys off (as TaiXiuPositionsReadTests): no bet, no player and no round is
    /// behind them, and the read does not look.
    /// </summary>
    private static async Task FillAsync(TestDatabase db, long roundId)
    {
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var fill = new NpgsqlCommand(
                """
                INSERT INTO game.round_player (round_id, player_id, side, stake, bets)
                SELECT $1 + r, $2 + p, 1 + (p % 2), 1000 + p, 1
                FROM generate_series(0, 9) AS r, generate_series(1, $3) AS p
                """,
                connection,
                transaction))
            {
                fill.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
                fill.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = FirstBettor });
                fill.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Bettors });
                Assert.Equal(10 * Bettors, await fill.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await using var analyze = db.Admin.CreateCommand("ANALYZE game.round_player");
        await analyze.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>
    /// One herd as measured: the statements it took, by when its last ask was made, when its last answer was delivered,
    /// how long each ask waited.
    /// </summary>
    private sealed record Herd(
        string Mode,
        int Asks,
        int Right,
        long Statements,
        long Pairs,
        double AsksMadeByMs,
        double LastDeliveredMs,
        BalanceReadBenchmarkTests.Spread AskToDeliveredMs)
    {
        public const string Header =
            "| path | asks | right | statements | pairs a statement | asks made by ms | last delivered ms | ask to delivered p50 ms | p99 | max |\n"
            + "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|";

        public string ToRow() => string.Create(
            CultureInfo.InvariantCulture,
            $"| {Mode} | {Asks} | {Right} | {Statements} | {(Statements == 0 ? 0 : (double)Pairs / Statements):0.0} | {AsksMadeByMs:0.0} | {LastDeliveredMs:0.0} | {AskToDeliveredMs.P50:0.0} | {AskToDeliveredMs.P99:0.0} | {AskToDeliveredMs.Last:0.0} |");
    }
}
