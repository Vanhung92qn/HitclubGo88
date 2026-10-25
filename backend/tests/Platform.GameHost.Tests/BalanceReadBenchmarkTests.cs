using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// A herd of balance reads on real PostgreSQL, as a round of Tài Xỉu sends one: every lobby asks for its balance at the
/// same instant (cmd 310 at each 1002, 1004 and reveal — V16 run 2, docs/NHAT-KY.md). NOT a CI check: its numbers only
/// mean something on a machine doing nothing else, and say so about the one it ran on.
/// </summary>
/// <remarks>
/// Two paths, herd by herd in turn, so that both meet the same machine: "one read an ask" — each ask its own statement
/// through the database door, as every ask was before the <see cref="BalanceReader"/> (DatabaseWork.BalancesAsync of
/// 340156d, written out here) — and "read together", the reader. Knobs: <c>BALANCE_BENCH=1</c> enables it,
/// <c>BALANCE_BENCH_ASKS</c> (default 10,000) is how many sessions ask at once, <c>BALANCE_BENCH_HERDS</c> (default 5)
/// how many herds of each path are measured after one that warms the pool up. The database's door is the host's own
/// (<see cref="DatabaseGate"/>, 24 permits) over a pool of the runtime role as large as a game host's (40,
/// deploy/compose.yml). Every answer is checked against the player it was asked for: a herd is timed only if all of it
/// was answered. Last, one statement alone for 1 to 10,000 players: what a read of the reader's costs by its size.
/// <para>Three clocks, because this process is part of what it measures — its thread pool starts the asks and runs
/// their continuations, and it does not start 10,000 of them in an instant: from the herd's start to each answer (what
/// the last socket of a herd waits), "asks made by" (when the last ask was made at all: the share of the first clock
/// that is this process starting its own asks), and from each ask to its own answer. For the reader, a fourth: the
/// wait the host itself measures inside it (realtime.balance.ask.duration, from the ask to its answer being set). And a
/// third path, "no read at all" — each ask yields once and answers itself: what this process needs for as many asks
/// with no database and no reader, on this machine as it is right now. A run whose floor is far from the others' was
/// taken on a busy machine.</para>
/// <para><b>The second regime</b> (<c>BALANCE_BENCH_HERD=1</c>,
/// <see cref="A_herd_as_a_host_meets_it_time_to_the_last_answer_delivered"/>) is the one a host is in when a herd comes,
/// and the first is not: there the askers do nothing with their answer and nothing else loads the thread pool, so an
/// idle pool takes every answer at once. Here the pool's queue is kept loaded with unrelated work all through the herd
/// — the narrator's frames, the other sockets' — each ask is made from outside the pool, as a frame comes from the
/// transport, and each asker does a step of work with its answer — shown, encoded, queued for sending — before it counts
/// as DELIVERED. It is this regime that decides how a read's asks are told their answers (docs/NHAT-KY.md, 2026-10-10:
/// told in parts that the lane waited for, the askers' own steps stood between a lane and its next statement).</para>
/// </remarks>
public sealed class BalanceReadBenchmarkTests(PostgresFixture fixture)
{
    /// <summary>A game host's pool (deploy/compose.yml: Maximum Pool Size=40).</summary>
    private const int HostPoolSize = 40;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_herd_of_balance_reads_time_to_the_last_answer_gate_wait_and_round_trips()
    {
        if (Environment.GetEnvironmentVariable("BALANCE_BENCH") != "1")
        {
            Assert.Skip("A measurement, not a CI check: runs only with BALANCE_BENCH=1, on a machine doing nothing else.");
        }

        var asks = ReadInt("BALANCE_BENCH_ASKS", 10_000);
        var herds = ReadInt("BALANCE_BENCH_HERDS", 5);
        var output = TestContext.Current.TestOutputHelper;

        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeLedger.CreateDataSource(db, builder => builder.MaxPoolSize = HostPoolSize);
        var ledger = new CountingLedger(RuntimeLedger.Create(pool));
        await OpenAccountsAsync(db.Ledger, asks);

        using var metrics = new RealtimeMetrics(TestMeterFactory.Shared);
        using var gate = new DatabaseGate(metrics, TimeProvider.System);
        var database = new DatabaseWork(ledger, TimeProvider.System, gate);
        await using var reader = new BalanceReader(ledger, database, metrics, TimeProvider.System, NullLogger<BalanceReader>.Instance);
        await reader.StartAsync(Ct);

        // One read an ask, as it was: its own statement, its own permit, its own budget.
        async Task<PlayerBalances> AloneAsync(long player, CancellationToken cancellationToken) =>
            (await database.BoundedAsync(token => ledger.ReadPlayerBalancesAsync([player], token), cancellationToken)).Single();

        // No read at all: the floor of this process under both paths.
        static async Task<PlayerBalances> NothingAsync(long player, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return new PlayerBalances(player, Gold: 0, GoldSeq: 0, Safe: 0, SafeSeq: 0);
        }

        output?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"balance read benchmark: {asks} asks at once, {herds} herds after a warm-up, gate {DatabaseGate.Permits} permits, pool {HostPoolSize}, client {Environment.ProcessorCount} CPUs, {Environment.OSVersion}"));
        output?.WriteLine(HerdResult.Header);

        var results = new List<HerdResult>();
        using var reads = new MeterRecorder(metrics.Meter);
        var warmUp = 0;
        for (var herd = 0; herd <= herds; herd++)
        {
            var alone = await HerdAsync("one read an ask", asks, ledger, metrics, AloneAsync);
            var together = await HerdAsync("read together", asks, ledger, metrics, reader.AskAsync);
            var nothing = await HerdAsync("no read at all", asks, ledger, metrics, NothingAsync);
            if (herd == 0)
            {
                warmUp = reads.Values(ReadDuration).Count;
            }

            if (herd > 0)
            {
                // The first opens the pool's connections: not a herd a running host meets.
                output?.WriteLine(alone.ToRow());
                output?.WriteLine(together.ToRow());
                output?.WriteLine(nothing.ToRow());
                results.Add(alone);
                results.Add(together);
                results.Add(nothing);
            }
        }

        output?.WriteLine(ReadsOfTheReader(reads, warmUp));
        // What a statement costs by its size, up to the whole herd in one: the price a larger read would pay (review, the
        // bound on cmd 310: "what does ONE statement of 2,500, 5,000, 10,000 keys cost").
        foreach (var players in new[] { 1, 100, 500, BalanceReader.PlayersPerRead, 2_500, 5_000, 10_000 }.Where(size => size <= asks))
        {
            var median = await StatementAsync(ledger, players);
            output?.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"one statement of {players} player(s), alone: {median:0.00} ms (median of {StatementRuns})"));
        }

        Assert.All(results, result => Assert.Equal(asks, result.Answered));
        Assert.All(results.Where(result => result.Mode == "one read an ask"), result => Assert.Equal(asks, result.Reads));
        // Every herd of the reader's is one the host's own numbers saw answered, ask by ask.
        Assert.All(results.Where(result => result.Mode == "read together"), result => Assert.NotNull(result.InReaderMs));
    }

    private const int StatementRuns = 50;

    /// <summary>The median time of one statement for the first <paramref name="players"/> players, nothing else running.</summary>
    private static async Task<double> StatementAsync(CountingLedger ledger, int players)
    {
        long[] ids = [.. Enumerable.Range(1, players).Select(player => (long)player)];
        var took = new double[StatementRuns];
        for (var run = 0; run < StatementRuns; run++)
        {
            var started = Stopwatch.GetTimestamp();
            Assert.Equal(players, (await ledger.ReadPlayerBalancesAsync(ids, Ct)).Count);
            took[run] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        return took.Order().ElementAt(StatementRuns / 2);
    }

    /// <summary>
    /// A herd as a host meets it (the class's remarks): <c>BALANCE_BENCH_ASKS</c> asks, all at once and then spread over
    /// <c>BALANCE_BENCH_OVER_MS</c> (500: what the narrator spreads a 1002 over), <c>BALANCE_BENCH_HERDS</c> (10) herds of
    /// each; a step of <c>BALANCE_BENCH_STEP_US</c> (50) microseconds of work by each asker with its answer, and by each
    /// unrelated item; the pool's queue kept at <c>BALANCE_BENCH_BACKLOG</c> (2,000) such items or more, on at most
    /// <c>BALANCE_BENCH_POOL_THREADS</c> (14) threads. Run it with <c>DOTNET_PROCESSOR_COUNT</c> set to the CPUs a host
    /// has (8 on staging): the pool's least threads follow it.
    /// </summary>
    [Fact]
    public async Task A_herd_as_a_host_meets_it_time_to_the_last_answer_delivered()
    {
        if (Environment.GetEnvironmentVariable("BALANCE_BENCH_HERD") != "1")
        {
            Assert.Skip("A measurement, not a CI check: runs only with BALANCE_BENCH_HERD=1, on a machine doing nothing else.");
        }

        var asks = ReadInt("BALANCE_BENCH_ASKS", 10_000);
        var herds = ReadInt("BALANCE_BENCH_HERDS", 10);
        var step = TimeSpan.FromMicroseconds(ReadInt("BALANCE_BENCH_STEP_US", 50));
        var over = TimeSpan.FromMilliseconds(ReadInt("BALANCE_BENCH_OVER_MS", 500));
        var backlog = ReadInt("BALANCE_BENCH_BACKLOG", 2_000);
        var poolThreads = ReadInt("BALANCE_BENCH_POOL_THREADS", 14);
        var output = TestContext.Current.TestOutputHelper;

        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeLedger.CreateDataSource(db, builder => builder.MaxPoolSize = HostPoolSize);
        var ledger = new CountingLedger(RuntimeLedger.Create(pool));
        await OpenAccountsAsync(db.Ledger, asks);

        using var metrics = new RealtimeMetrics(TestMeterFactory.Shared);
        using var gate = new DatabaseGate(metrics, TimeProvider.System);
        var database = new DatabaseWork(ledger, TimeProvider.System, gate);
        await using var reader = new BalanceReader(ledger, database, metrics, TimeProvider.System, NullLogger<BalanceReader>.Instance);
        await reader.StartAsync(Ct);

        ThreadPool.GetMaxThreads(out var workersBefore, out var completionsBefore);
        ThreadPool.GetMinThreads(out var workersAtLeast, out _);
        ThreadPool.SetMaxThreads(Math.Max(poolThreads, workersAtLeast), completionsBefore);
        try
        {
            output?.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"balance herd benchmark: {asks} asks, {herds} herds of each arrival after a warm-up; a step of {step.TotalMicroseconds:0} us; the pool's queue kept at {backlog} unrelated items or more; pool threads {workersAtLeast} to {Math.Max(poolThreads, workersAtLeast)}; {Environment.ProcessorCount} CPUs seen, {Environment.OSVersion}"));
            output?.WriteLine(HostHerd.Header);
            var results = new List<HostHerd>();
            using var reads = new MeterRecorder(metrics.Meter);
            var warmUp = 0;
            for (var herd = 0; herd <= herds; herd++)
            {
                foreach (var (arrival, spread) in new[] { ("all at once", TimeSpan.Zero), (string.Create(CultureInfo.InvariantCulture, $"over {over.TotalMilliseconds:0} ms"), over) })
                {
                    var result = await HostHerdAsync(arrival, asks, spread, step, backlog, ledger, metrics, reader.AskAsync);
                    if (herd > 0)
                    {
                        output?.WriteLine(result.ToRow());
                        results.Add(result);
                    }
                }

                if (herd == 0)
                {
                    warmUp = reads.Values(ReadDuration).Count;
                }
            }

            output?.WriteLine(ReadsOfTheReader(reads, warmUp));

            foreach (var arrival in results.GroupBy(result => result.Arrival))
            {
                output?.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{arrival.Key}, median of {arrival.Count()} herds (least to most): last delivered {Middle(arrival, r => r.LastDeliveredMs)}; ask to delivered p50 {Middle(arrival, r => r.AskToDeliveredMs.P50)}, p99 {Middle(arrival, r => r.AskToDeliveredMs.P99)}; in the reader p50 {Middle(arrival, r => r.InReaderMs.P50)}, p99 {Middle(arrival, r => r.InReaderMs.P99)} ms; reads {Middle(arrival, r => r.Reads)}"));
            }

            Assert.All(results, result => Assert.Equal(asks, result.Right));
        }
        finally
        {
            ThreadPool.SetMaxThreads(workersBefore, completionsBefore);
        }
    }

    private const string ReadDuration = "realtime.balance.read.duration";

    /// <summary>
    /// What a read of the reader's took, over every herd after the warm-up — its command from the read's start to the
    /// driver's return, the wait at the door included (the host's own realtime.balance.read.duration): the measurement a
    /// read's budget (<see cref="CoalescedRead.Budget"/>) is held against. And how many reads that budget left behind.
    /// </summary>
    private static string ReadsOfTheReader(MeterRecorder recorder, int warmUp)
    {
        var took = recorder.Values(ReadDuration).Skip(warmUp).Order().ToArray();
        if (took.Length == 0)
        {
            return "a read of the reader's: none";
        }

        double At(double fraction) => took[Math.Max(0, (int)Math.Ceiling(fraction * took.Length) - 1)];
        return string.Create(
            CultureInfo.InvariantCulture,
            $"a read of the reader's, {took.Length} of them: p50 {At(0.50):0.00} ms, p99 {At(0.99):0.00}, p99.9 {At(0.999):0.00}, the longest {took[^1]:0.00}; over 100 ms {took.Count(ms => ms > 100)}, over 250 ms {took.Count(ms => ms > 250)}; the budget of a read is {CoalescedRead.Budget.TotalMilliseconds:0} ms, left behind at it (warm-up included): {recorder.Sum("realtime.balance.reads.left"):0}");
    }

    private static string Middle(IEnumerable<HostHerd> herds, Func<HostHerd, double> of)
    {
        var sorted = herds.Select(of).Order().ToArray();
        return string.Create(CultureInfo.InvariantCulture, $"{sorted[sorted.Length / 2]:0.0} ({sorted[0]:0.0} to {sorted[^1]:0.0})");
    }

    /// <summary>One herd of the second regime, of balances: its times, the statements it took and the reader's own number.</summary>
    private static async Task<HostHerd> HostHerdAsync(
        string arrival,
        int asks,
        TimeSpan over,
        TimeSpan step,
        int backlog,
        CountingLedger ledger,
        RealtimeMetrics metrics,
        Func<long, CancellationToken, Task<PlayerBalances>> ask)
    {
        ledger.Reset();
        using var recorder = new MeterRecorder(metrics.Meter);
        var times = await HostHerdAsync(asks, over, step, backlog, ask, (player, balances) => balances.PlayerId == player);
        return new HostHerd(
            arrival,
            asks,
            times.Right,
            times.LastDeliveredMs,
            times.AskToDeliveredMs,
            Spread.Of(recorder.Values("realtime.balance.ask.duration")) ?? new Spread(0, 0, 0, 0),
            ledger.Reads,
            ledger.Players);
    }

    /// <summary>
    /// One herd of the second regime, of any ask (the positions' benchmark runs its own through it). The asks are made
    /// by a thread of their own — a frame comes from the transport, not from a worker of the pool — at once or spread
    /// over <paramref name="over"/>; another keeps the pool's queue at <paramref name="backlog"/> unrelated items or more
    /// until the last answer is delivered; an ask is delivered when its asker has done its step of work with the answer.
    /// </summary>
    /// <param name="right">Whether an asker (1 to <paramref name="asks"/>) was given the answer that is its own.</param>
    /// <param name="onThePool">
    /// True: each ask is handed to the pool by that thread, and made by a worker when its turn comes — behind the pool's
    /// queue, as a socket's work loop makes a request's. False: made on the arrivals' own thread, which then also does
    /// whatever an ask does before its first wait (for one read an ask, sending a statement).
    /// </param>
    internal static async Task<HostHerdTimes> HostHerdAsync<T>(
        int asks,
        TimeSpan over,
        TimeSpan step,
        int backlog,
        Func<long, CancellationToken, Task<T>> ask,
        Func<long, T, bool> right,
        bool onThePool = false)
    {
        var askedAfter = new long[asks];
        var deliveredAfter = new long[asks];
        var left = asks;
        var answeredRight = 0;
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = Ct;
        var started = Stopwatch.GetTimestamp();

        async Task SocketAsync(int player)
        {
            askedAfter[player - 1] = Stopwatch.GetTimestamp() - started;
            var answer = await ask(player, token);
            // The answer shown, encoded and queued for sending: a step of the socket's work loop.
            Spin(step);
            deliveredAfter[player - 1] = Stopwatch.GetTimestamp() - started;
            if (right(player, answer))
            {
                Interlocked.Increment(ref answeredRight);
            }

            if (Interlocked.Decrement(ref left) == 0)
            {
                delivered.TrySetResult();
            }
        }

        var loading = new Thread(() =>
        {
            while (!delivered.Task.IsCompleted)
            {
                if (ThreadPool.PendingWorkItemCount < backlog)
                {
                    for (var item = 0; item < 200; item++)
                    {
                        ThreadPool.UnsafeQueueUserWorkItem<object?>(_ => Spin(step), null, preferLocal: false);
                    }
                }
                else
                {
                    Thread.SpinWait(50);
                }
            }
        });
        var arrivals = new Thread(() =>
        {
            for (var index = 0; index < asks; index++)
            {
                var due = started + (long)(over.TotalSeconds * Stopwatch.Frequency * index / asks);
                while (Stopwatch.GetTimestamp() < due)
                {
                    Thread.SpinWait(20);
                }

                if (onThePool)
                {
                    ThreadPool.UnsafeQueueUserWorkItem(static socket => _ = socket.Make(socket.Player), (Make: (Func<int, Task>)SocketAsync, Player: index + 1), preferLocal: false);
                }
                else
                {
                    _ = SocketAsync(index + 1);
                }
            }
        });
        loading.Start();
        arrivals.Start();
        await delivered.Task.WaitAsync(TimeSpan.FromMinutes(2), token);
        arrivals.Join();
        loading.Join();
        // What the loading thread queued last is let through before the next herd begins.
        while (ThreadPool.PendingWorkItemCount > 0)
        {
            await Task.Delay(10, token);
        }

        double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        return new HostHerdTimes(
            answeredRight,
            Milliseconds(askedAfter.Max()),
            Milliseconds(deliveredAfter.Max()),
            Spread.Of(deliveredAfter.Zip(askedAfter, (answer, asked) => Milliseconds(answer - asked)))!);
    }

    /// <summary>Work of <paramref name="step"/> on the thread that runs it: a frame handled, an answer encoded.</summary>
    private static void Spin(TimeSpan step)
    {
        var until = Stopwatch.GetTimestamp() + (long)(step.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < until)
        {
        }
    }

    /// <summary>
    /// One herd: every ask started on the thread pool at once, as the work loops of as many sockets start theirs, and timed
    /// from the herd's start to its own answer.
    /// </summary>
    private static async Task<HerdResult> HerdAsync(
        string mode,
        int asks,
        CountingLedger ledger,
        RealtimeMetrics metrics,
        Func<long, CancellationToken, Task<PlayerBalances>> ask)
    {
        ledger.Reset();
        using var recorder = new MeterRecorder(metrics.Meter);
        var askedAfter = new long[asks];
        var answeredAfter = new long[asks];
        var started = Stopwatch.GetTimestamp();
        var herd = Enumerable.Range(1, asks)
            .Select(player => Task.Run(
                async () =>
                {
                    askedAfter[player - 1] = Stopwatch.GetTimestamp() - started;
                    var balances = await ask(player, Ct);
                    answeredAfter[player - 1] = Stopwatch.GetTimestamp() - started;
                    return balances.PlayerId == player;
                },
                Ct))
            .ToArray();
        var right = await Task.WhenAll(herd);

        return HerdResult.From(
            mode,
            right.Count(answer => answer),
            askedAfter,
            answeredAfter,
            ledger.Reads,
            ledger.Players,
            recorder.Values("realtime.db.gate.wait"),
            recorder.Values("realtime.balance.ask.duration"));
    }

    /// <summary>Both accounts of players 1 to <paramref name="players"/>, opened as sign-up opens them: through the ledger.</summary>
    private static async Task OpenAccountsAsync(PostgresLedger ledger, int players) =>
        await Parallel.ForEachAsync(
            Enumerable.Range(1, players),
            new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
            async (player, token) =>
            {
                await ledger.EnsureAccountAsync(AccountKind.PlayerMain, player, token);
                await ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player, token);
            });

    internal static int ReadInt(string name, int fallback) =>
        Environment.GetEnvironmentVariable(name) is not { Length: > 0 } text
            ? fallback
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
                ? value
                : throw new InvalidOperationException($"{name}='{text}' is not a positive integer.");

    /// <summary>
    /// One herd as measured: when its answers came, counted from the herd's start; when its asks were made; how long each
    /// ask waited for its own answer; what it cost the database's door; and, of the reader, what the host measures inside it.
    /// </summary>
    private sealed record HerdResult(
        string Mode,
        int Asks,
        int Answered,
        Spread AnsweredAfterMs,
        double AsksMadeByMs,
        Spread AskToAnswerMs,
        long Reads,
        long PlayersRead,
        int GateWaits,
        Spread GateWaitMs,
        Spread? InReaderMs)
    {
        public const string Header =
            "| mode | asks | answered | first answer ms | p50 | p99 | last | asks made by ms | ask to answer p50 ms | p99 | max | reads | players a read "
            + "| gate waits | gate wait p50 ms | p99 | max | in the reader p50 ms | p99 | max |\n"
            + "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|";

        public static HerdResult From(
            string mode,
            int answered,
            long[] askedAfter,
            long[] answeredAfter,
            long reads,
            long playersRead,
            IReadOnlyList<double> gateWaits,
            IReadOnlyList<double> inReader) =>
            new(
                mode,
                askedAfter.Length,
                answered,
                Spread.Of(answeredAfter.Select(Milliseconds))!,
                Milliseconds(askedAfter.Max()),
                Spread.Of(answeredAfter.Zip(askedAfter, (answer, ask) => Milliseconds(answer - ask)))!,
                reads,
                playersRead,
                gateWaits.Count,
                Spread.Of(gateWaits) ?? new Spread(0, 0, 0, 0),
                Spread.Of(inReader));

        public string ToRow() => string.Create(
            CultureInfo.InvariantCulture,
            $"| {Mode} | {Asks} | {Answered} | {AnsweredAfterMs.First:0.0} | {AnsweredAfterMs.P50:0.0} | {AnsweredAfterMs.P99:0.0} | {AnsweredAfterMs.Last:0.0} | {AsksMadeByMs:0.0} | {AskToAnswerMs.P50:0.0} | {AskToAnswerMs.P99:0.0} | {AskToAnswerMs.Last:0.0} | {Reads} | {(Reads == 0 ? 0 : (double)PlayersRead / Reads):0.0} | {GateWaits} | {GateWaitMs.P50:0.0} | {GateWaitMs.P99:0.0} | {GateWaitMs.Last:0.0} | {InReader(s => s.P50)} | {InReader(s => s.P99)} | {InReader(s => s.Last)} |");

        private string InReader(Func<Spread, double> of) => InReaderMs is null ? "-" : of(InReaderMs).ToString("0.0", CultureInfo.InvariantCulture);

        private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }

    /// <summary>
    /// One herd of the second regime: when its last answer was delivered, how long each ask waited for its answer to be
    /// delivered, how long inside the reader (to its answer being set), and the statements it took.
    /// </summary>
    private sealed record HostHerd(
        string Arrival, int Asks, int Right, double LastDeliveredMs, Spread AskToDeliveredMs, Spread InReaderMs, long Reads, long PlayersRead)
    {
        public const string Header =
            "| arrival | asks | right | last delivered ms | ask to delivered p50 ms | p99 | max | in the reader p50 ms | p99 | max | reads | players a read |\n"
            + "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|";

        public string ToRow() => string.Create(
            CultureInfo.InvariantCulture,
            $"| {Arrival} | {Asks} | {Right} | {LastDeliveredMs:0.0} | {AskToDeliveredMs.P50:0.0} | {AskToDeliveredMs.P99:0.0} | {AskToDeliveredMs.Last:0.0} | {InReaderMs.P50:0.0} | {InReaderMs.P99:0.0} | {InReaderMs.Last:0.0} | {Reads} | {(Reads == 0 ? 0 : (double)PlayersRead / Reads):0.0} |");
    }

    /// <summary>
    /// What one herd of the second regime took, whatever was asked: how many askers were given their own answer, by when
    /// the last ask was made at all, when the last answer was delivered, and how long each ask waited for its answer to
    /// be delivered.
    /// </summary>
    internal sealed record HostHerdTimes(int Right, double AsksMadeByMs, double LastDeliveredMs, Spread AskToDeliveredMs);

    /// <summary>The least, the median, the 99th percentile (nearest rank) and the most of some measurements.</summary>
    internal sealed record Spread(double First, double P50, double P99, double Last)
    {
        /// <summary>Null of no measurement at all.</summary>
        public static Spread? Of(IEnumerable<double> values)
        {
            var sorted = values.Order().ToArray();
            return sorted.Length == 0 ? null : new Spread(sorted[0], Percentile(sorted, 0.50), Percentile(sorted, 0.99), sorted[^1]);
        }

        private static double Percentile(double[] sorted, double fraction) => sorted[Math.Max(0, (int)Math.Ceiling(fraction * sorted.Length) - 1)];
    }

    /// <summary>The ledger's balance reads counted as they go to the database: statements, and the players they name.</summary>
    private sealed class CountingLedger(ILedgerAccounts inner) : ILedgerAccounts
    {
        private long _reads;
        private long _players;

        public long Reads => Interlocked.Read(ref _reads);

        public long Players => Interlocked.Read(ref _players);

        public void Reset()
        {
            Interlocked.Exchange(ref _reads, 0);
            Interlocked.Exchange(ref _players, 0);
        }

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            Interlocked.Add(ref _players, playerIds.Count);
            return inner.ReadPlayerBalancesAsync(playerIds, cancellationToken);
        }

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) =>
            inner.EnsureAccountAsync(kind, ownerId, cancellationToken);

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => inner.GetBalanceAsync(account, cancellationToken);

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) =>
            inner.FindBalanceAsync(kind, ownerId, cancellationToken);

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            inner.ReadPlayerBalancesTouchedByAsync(transactionId, cancellationToken);
    }
}
