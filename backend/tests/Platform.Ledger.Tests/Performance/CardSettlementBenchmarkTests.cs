using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Performance;

/// <summary>
/// M1 (docs/THIET-KE-P6.md §5.18; method, thresholds and decision rule written BEFORE any number in
/// docs/soat/p6/m1-quyet-toan.md): what the row a settlement books its rake on costs the settlements of card rounds, and
/// what the tables cost a Tài Xỉu bet batch of players who are seated. It was run against the store that booked the rake
/// on the ONE <c>house_rake</c> row, and again once the rake went to the sixteen pending accounts (both sets of numbers
/// are in that document). NOT a CI check: it takes about a quarter of an hour and its absolute numbers mean something
/// only on the machine they were taken on.
/// </summary>
/// <remarks>
/// <para>The real <see cref="CardTableStore"/>: tables of two seats loop "hold, settlement"; the settlements are SCHEDULED
/// at the target rate (an open loop) and a settlement's latency runs from its scheduled instant to its "applied", so the
/// time it queued — for a table whose hold is done, for the door, for a lock — is never hidden. Every money call of the
/// tables goes through one door of <see cref="MainGate"/> permits, the number the design gives one host. The CONTROL is
/// the same load with a rake of 0: the store then locks no row that two settlements share — the best any way of booking
/// the rake could ever buy.</para>
/// <para>Knobs: <c>CARD_BENCH=1</c> enables it; <c>CARD_BENCH_SECONDS</c> (20) per measured point after a 3 s warm-up,
/// <c>CARD_BENCH_RUNS</c> (3) per point, <c>CARD_BENCH_TABLES</c> (400), <c>CARD_BENCH_RATES</c> (100,200,400: the
/// deciding rate is always measured), <c>CARD_BENCH_OUT</c> a file the tables of results are also written to.
/// <c>CARD_BENCH_LOOK=rate:door</c> measures that ONE point of the first pass and nothing else — a look, no decision.</para>
/// </remarks>
[Collection(typeof(LoadTestGroup))]
public sealed class CardSettlementBenchmarkTests(PostgresFixture fixture)
{
    private const short Game = 1;
    private const long Stake = 1_000;
    private const long Hold = 100 * Stake;
    private const int RakeBasisPoints = 200;

    /// <summary>What the winner collects for the cards left: seven cards at one stake. Its rake is 140.</summary>
    private const long Collected = 7 * Stake;

    private const int MainGate = 6;
    private const int SecondGate = 24;
    private const int DecidingRate = 200;
    private const int BetsABatch = 32;
    private const long Funds = 10_000_000_000;

    private static readonly int[] Rates = [100, 200, 400];
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(3);
    private static readonly byte[] Record = [.. Enumerable.Range(0, 200).Select(index => (byte)index)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settlements_of_card_rounds_against_the_house_rake_row_and_bet_batches_of_seated_players()
    {
        if (Environment.GetEnvironmentVariable("CARD_BENCH") != "1")
        {
            Assert.Skip("Measurement M1 of step P6.2a, not a CI check: runs only with CARD_BENCH=1 (docs/soat/p6/m1-quyet-toan.md).");
        }

        var duration = TimeSpan.FromSeconds(EnvironmentSetting.ReadInt("CARD_BENCH_SECONDS", 20, minimum: 1));
        var runs = EnvironmentSetting.ReadInt("CARD_BENCH_RUNS", 3, minimum: 1);
        var tables = EnvironmentSetting.ReadInt("CARD_BENCH_TABLES", 400, minimum: 16);
        var report = new StringBuilder();
        void Say(string line)
        {
            report.AppendLine(line);
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            if (Environment.GetEnvironmentVariable("CARD_BENCH_OUT") is { Length: > 0 } path)
            {
                File.WriteAllText(path, report.ToString());
            }
        }

        await using var db = await fixture.CreateDatabaseAsync();
        await using var bench = await Bench.CreateAsync(db, tables);
        Say(await bench.DescribeAsync(duration, runs));

        Say(string.Empty);
        Say(TableRun.Header);
        var settlements = new List<TableRun>();
        if (Environment.GetEnvironmentVariable("CARD_BENCH_LOOK") is { Length: > 0 } look)
        {
            // A look at one point: its pairs of runs, and no decision.
            var point = look.Split(':').Select(part => int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
            for (var run = 1; run <= runs; run++)
            {
                foreach (var rake in new[] { true, false })
                {
                    var result = await bench.RunTablesAsync(point[0], rake, point[1], duration, run, bets: false);
                    settlements.Add(result.Tables!);
                    Say(result.Tables!.ToRow());
                }
            }

            Assert.All(settlements, row => Assert.True(row.Invalid.Length == 0, row.Invalid + " " + row.ToRow()));
            return;
        }

        // Pass one: the settlements alone.
        foreach (var rate in RatesToRun())
        {
            for (var run = 1; run <= runs; run++)
            {
                foreach (var rake in new[] { true, false })
                {
                    var result = await bench.RunTablesAsync(rate, rake, MainGate, duration, run, bets: false);
                    settlements.Add(result.Tables!);
                    Say(result.Tables!.ToRow());
                }
            }
        }

        foreach (var rake in new[] { true, false })
        {
            var result = await bench.RunTablesAsync(DecidingRate, rake, SecondGate, duration, run: 1, bets: false);
            settlements.Add(result.Tables!);
            Say(result.Tables!.ToRow());
        }

        // Pass two: Tài Xỉu bet batches of the players seated at those tables.
        Say(string.Empty);
        Say(BetRun.Header);
        var bets = new List<BetRun>();
        for (var run = 1; run <= runs; run++)
        {
            var alone = await bench.RunBetsAloneAsync(duration, run);
            bets.Add(alone);
            Say(alone.ToRow());
            foreach (var rake in new[] { true, false })
            {
                var result = await bench.RunTablesAsync(DecidingRate, rake, MainGate, duration, run, bets: true);
                settlements.Add(result.Tables! with { Pass = "2" });
                bets.Add(result.Bets!);
                Say(result.Bets!.ToRow() + "  <!-- tables: " + result.Tables!.ToRow() + " -->");
            }
        }

        // The medians the decision reads, and the decision by the rule written before the numbers.
        Say(string.Empty);
        Say("| point | median of the runs' p50 ms | median of the runs' p99 ms | runs | valid | overloaded |");
        Say("|---|---:|---:|---:|---:|---:|");
        foreach (var point in settlements.Where(row => row.Pass == "1").GroupBy(row => (row.Rate, row.Gate, row.Rake)).OrderBy(point => point.Key.Gate).ThenBy(point => point.Key.Rate).ThenByDescending(point => point.Key.Rake))
        {
            Say(string.Create(CultureInfo.InvariantCulture, $"| settlements {point.Key.Rate}/s, door {point.Key.Gate}, {(point.Key.Rake ? "rake" : "control (rake 0)")} | {Median(point.Select(row => row.P50)):0.0} | {Median(point.Select(row => row.P99)):0.0} | {point.Count()} | {point.Count(row => row.Invalid.Length == 0)} | {point.Count(row => row.Overloaded)} |"));
        }

        foreach (var point in bets.GroupBy(row => row.Condition).OrderBy(point => point.Key, StringComparer.Ordinal))
        {
            Say(string.Create(CultureInfo.InvariantCulture, $"| bet batches, {point.Key} | {Median(point.Select(row => row.P50)):0.0} | {Median(point.Select(row => row.P99)):0.0} | {point.Count()} | {point.Count(row => row.Invalid.Length == 0)} | - |"));
        }

        double P99Of(bool rake) => Median(settlements.Where(row => row is { Pass: "1", Rate: DecidingRate, Gate: MainGate } && row.Rake == rake).Select(row => row.P99));
        double BetsOf(string condition, Func<BetRun, double> number) => Median(bets.Where(row => row.Condition == condition).Select(number));
        var (n1, n1Control) = (P99Of(rake: true), P99Of(rake: false));
        var (aloneP50, aloneP99) = (BetsOf(BetRun.Alone, row => row.P50), BetsOf(BetRun.Alone, row => row.P99));
        bool Within(string condition) => BetsOf(condition, row => row.P50) <= 1.2 * aloneP50 && BetsOf(condition, row => row.P99) <= 1.2 * aloneP99;
        var (n2, n2Control) = (Within(BetRun.WithRake), Within(BetRun.WithControl));
        Say(string.Empty);
        Say(string.Create(CultureInfo.InvariantCulture, $"N1 (settlement p99 <= 100 ms at {DecidingRate}/s, door {MainGate}): {n1:0.0} ms with the rake -> {(n1 <= 100 ? "MET" : "MISSED")}; control {n1Control:0.0} ms -> {(n1Control <= 100 ? "met" : "missed")}; ratio {n1 / n1Control:0.00}."));
        Say(string.Create(CultureInfo.InvariantCulture, $"N2 (bet batch p50 and p99 <= 1.2 x alone): alone {aloneP50:0.0} / {aloneP99:0.0} ms; with the tables {BetsOf(BetRun.WithRake, row => row.P50):0.0} / {BetsOf(BetRun.WithRake, row => row.P99):0.0} ms -> {(n2 ? "MET" : "MISSED")}; with the control tables {BetsOf(BetRun.WithControl, row => row.P50):0.0} / {BetsOf(BetRun.WithControl, row => row.P99):0.0} ms -> {(n2Control ? "met" : "missed")}."));
        var add = (n1 > 100 && (n1Control <= 100 || n1 > 1.5 * n1Control)) || (!n2 && n2Control);
        Say($"Decision by the rule: {(add ? "ADD the 'rake pending collection' account kind" : "do NOT add an account kind")}.");

        // A run that is not valid is not a measurement: the test says which, and fails.
        Assert.All(settlements, row => Assert.True(row.Invalid.Length == 0, row.Invalid + " " + row.ToRow()));
        Assert.All(bets, row => Assert.True(row.Invalid.Length == 0, row.Invalid + " " + row.ToRow()));
    }

    /// <summary><c>CARD_BENCH_RATES</c>: comma-separated settlements a second (default: 100, 200, 400); the deciding rate is always among them.</summary>
    private static int[] RatesToRun() =>
        Environment.GetEnvironmentVariable("CARD_BENCH_RATES") is { Length: > 0 } rates
            ? [.. rates.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(rate => int.Parse(rate, NumberStyles.None, CultureInfo.InvariantCulture))
                .Append(DecidingRate)
                .Distinct()
                .Order()]
            : Rates;

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? double.NaN : sorted[(sorted.Length - 1) / 2];
    }

    private static double Percentile(long[] sortedTicks, double fraction) =>
        sortedTicks.Length == 0 ? 0 : sortedTicks[Math.Max(0, (int)Math.Ceiling(fraction * sortedTicks.Length) - 1)] * 1000.0 / Stopwatch.Frequency;

    /// <summary>One measured window of the tables' load.</summary>
    /// <param name="Starved">Scheduled instants at which no table had its hold done yet.</param>
    /// <param name="Achieved">Settlements applied inside the window, a second.</param>
    /// <param name="InStoreP50">The call alone, from the door's permit to "applied".</param>
    /// <param name="Invalid">Why the run cannot be used; empty when it can.</param>
    private sealed record TableRun(
        string Pass, int Rate, bool Rake, int Gate, int Run, int Scheduled, int Starved, double Achieved,
        double P50, double P95, double P99, double Max, double InStoreP50, double InStoreP99, double HoldP50, double HoldP99, int Resent, string Waits, string Invalid)
    {
        public const string Header =
            "| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |\n"
            + "|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|";

        /// <summary>Below 95 % of the target: the latency is that of a queue that grows, not of a steady state.</summary>
        public bool Overloaded => Achieved < 0.95 * Rate;

        public string ToRow() => string.Create(
            CultureInfo.InvariantCulture,
            $"| {Pass} | {Rate} | {(Rake ? "rake" : "control")} | {Gate} | {Run} | {Scheduled} | {Starved} | {Achieved:0.0}{(Overloaded ? " OVERLOADED" : string.Empty)} | {P50:0.0} | {P95:0.0} | {P99:0.0} | {Max:0} | {InStoreP50:0.0} | {InStoreP99:0.0} | {HoldP50:0.0} | {HoldP99:0.0} | {Resent} | {Waits} | {(Invalid.Length == 0 ? "yes" : "NO: " + Invalid)} |");
    }

    /// <summary>One measured window of the bet batches.</summary>
    private sealed record BetRun(string Condition, int Run, int Batches, double P50, double P95, double P99, double Max, string Invalid)
    {
        public const string Alone = "(i) no table";
        public const string WithRake = "(ii) tables at 200/s, rake";
        public const string WithControl = "(iii) tables at 200/s, control";

        public const string Header =
            "| condition | run | batches | batches /s | p50 ms | p95 ms | p99 ms | max ms | valid |\n|---|---:|---:|---:|---:|---:|---:|---:|---|";

        public double Seconds { get; init; }

        public string ToRow() => string.Create(
            CultureInfo.InvariantCulture,
            $"| {Condition} | {Run} | {Batches} | {Batches / Seconds:0.0} | {P50:0.0} | {P95:0.0} | {P99:0.0} | {Max:0} | {(Invalid.Length == 0 ? "yes" : "NO: " + Invalid)} |");
    }

    private sealed record Measured(TableRun? Tables, BetRun? Bets);

    private sealed class BenchTable(long id, TestPlayer first, TestPlayer second)
    {
        public long Id { get; } = id;

        public TestPlayer First { get; } = first;

        public TestPlayer Second { get; } = second;

        /// <summary>The round whose hold is applied and whose settlement is not.</summary>
        public long RoundId { get; set; }

        public int Rounds { get; set; }
    }

    /// <summary>One database with the tables seated, their players funded and a Tài Xỉu round open for an hour.</summary>
    private sealed class Bench : IAsyncDisposable
    {
        private readonly TestDatabase _db;
        private readonly NpgsqlDataSource _pool;
        private readonly LoadTestLedger _host;
        private readonly CardTableStore _store;
        private readonly TaiXiuRoundStore _taiXiu;
        private readonly ConcurrentQueue<long> _roundIds = new();
        private SlotClaim _claim = null!;
        private BenchTable[] _tables = [];
        private TestPlayer[] _players = [];
        private long _taiXiuRound;
        private int _batches;

        private Bench(TestDatabase db, NpgsqlDataSource pool, LoadTestLedger host)
        {
            _db = db;
            _pool = pool;
            _host = host;
            _store = new CardTableStore(pool, host.Ledger, TimeProvider.System, new StoreLog());
            _taiXiu = new TaiXiuRoundStore(pool, host.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId);
        }

        public static async Task<Bench> CreateAsync(TestDatabase db, int tables)
        {
            var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(SecondGate + 8));
            var bench = new Bench(db, pool, await LoadTestLedger.StartAsync(pool, LogLevel.Warning, Ct));
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the benchmark", null, Ct));
            bench._claim = Assert.IsType<StoreAnswer<SlotClaimed>.Done>(await bench._store.ClaimAsync(1, Guid.NewGuid(), Ct)).Value.Claim;

            var world = new TaiXiuWorld(db);
            var players = new TestPlayer[tables * 2];
            await Parallel.ForEachAsync(
                Enumerable.Range(0, players.Length),
                new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
                async (index, token) => players[index] = await world.PlayerAsync(Funds, token));
            bench._players = players;

            var seated = new BenchTable[tables];
            await Parallel.ForEachAsync(
                Enumerable.Range(0, tables),
                new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
                async (index, token) =>
                {
                    var (first, second) = (players[2 * index], players[(2 * index) + 1]);
                    var table = Assert.IsType<TableOpening.Opened>(await bench._store.OpenTableAsync(bench._claim, Game, Stake, 2, token)).TableId;
                    Assert.IsType<Seating.Seated>(await bench._store.SeatAsync(bench._claim, new SeatKey(table, 0, first.Id), token));
                    Assert.IsType<Seating.Seated>(await bench._store.SeatAsync(bench._claim, new SeatKey(table, 1, second.Id), token));
                    seated[index] = new BenchTable(table, first, second);
                });
            bench._tables = seated;

            var lease = await bench._taiXiu.TryAcquireLeaseAsync("bench", Guid.NewGuid(), TimeSpan.FromHours(3), Ct) ?? throw new InvalidOperationException("The lease is held elsewhere.");
            var round = await bench._taiXiu.OpenAsync(lease, new RoundParameters(TimeSpan.FromHours(2), TimeSpan.FromSeconds(15), 200, 1_000), Ct)
                ?? throw new InvalidOperationException("The Tài Xỉu round did not open.");
            bench._taiXiuRound = round.Id;
            return bench;
        }

        public async Task<string> DescribeAsync(TimeSpan duration, int runs)
        {
            var settings = new List<string>();
            foreach (var setting in new[] { "server_version", "fsync", "synchronous_commit", "wal_sync_method", "shared_buffers", "max_wal_size", "commit_delay" })
            {
                settings.Add($"{setting} = {await _db.ScalarAsync<string>($"SELECT current_setting('{setting}')")}");
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"M1: {_tables.Length} tables of 2 seats (stake {Stake}, hold {Hold}, rake {RakeBasisPoints} bp, base {Collected}), {duration.TotalSeconds:0} s a point after {WarmUp.TotalSeconds:0} s, {runs} runs a point, {Environment.ProcessorCount} processors; PostgreSQL: {string.Join(", ", settings)}.");
        }

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await _pool.DisposeAsync();
        }

        /// <summary>Condition (i): the bet batches with no table running.</summary>
        public async Task<BetRun> RunBetsAloneAsync(TimeSpan duration, int run)
        {
            await CheckpointAsync();
            var start = Stopwatch.GetTimestamp();
            var end = start + Ticks(WarmUp + duration);
            return await BetsAsync(BetRun.Alone, run, start + Ticks(WarmUp), end, duration);
        }

        /// <summary>The tables' load at <paramref name="rate"/> settlements a second — and, with <paramref name="bets"/>, the bet batches beside it.</summary>
        public async Task<Measured> RunTablesAsync(int rate, bool rake, int permits, TimeSpan duration, int run, bool bets)
        {
            var total = (int)(rate * (WarmUp + duration).TotalSeconds);
            var warm = (int)(rate * WarmUp.TotalSeconds);
            await DrawRoundIdsAsync(total + (2 * _tables.Length));
            var (settledBefore, coinsBefore, rakeBefore) = (await SettledAsync(), await CoinsAsync(), await HouseRakeAsync());

            using var gate = new SemaphoreSlim(permits);
            var ready = Channel.CreateUnbounded<BenchTable>();
            var settleTimes = new ConcurrentQueue<(long Total, long Call)>();
            var holdTimes = new ConcurrentQueue<long>();
            var faults = new ConcurrentQueue<string>();
            var (applied, resent, inWindow) = (0, 0, 0);

            async Task HoldAsync(BenchTable table, bool measured)
            {
                if (!_roundIds.TryDequeue(out var roundId))
                {
                    faults.Enqueue("no round id left");
                    return;
                }

                table.RoundId = roundId;
                var request = new HoldRequest(
                    _claim, roundId, table.Id, Game, Stake, Hold, RakeBasisPoints, RulesVersion: 1, """{"opening":false}""",
                    [new HeldSeat(0, table.First.Id, table.First.LoginId), new HeldSeat(1, table.Second.Id, table.Second.LoginId)],
                    CardMoneyModel.HoldPerRound);
                await gate.WaitAsync(Ct);
                try
                {
                    var began = Stopwatch.GetTimestamp();
                    while (true)
                    {
                        var outcome = await _store.HoldAsync(request, Ct);
                        if (outcome is MoneyOutcome<HeldRound, HoldRefusal>.Applied)
                        {
                            break;
                        }

                        if (outcome is not (MoneyOutcome<HeldRound, HoldRefusal>.Unknown or MoneyOutcome<HeldRound, HoldRefusal>.Unavailable))
                        {
                            faults.Enqueue($"a hold answered {outcome}");
                            return;
                        }

                        Interlocked.Increment(ref resent);
                    }

                    if (measured)
                    {
                        holdTimes.Enqueue(Stopwatch.GetTimestamp() - began);
                    }
                }
                finally
                {
                    gate.Release();
                }

                ready.Writer.TryWrite(table);
            }

            async Task<bool> SettleAsync(BenchTable table, long due, long windowFrom, long windowTo)
            {
                // The seats take turns at winning: nobody's balance drifts.
                var winner = table.Rounds++ % 2;
                var paid = rake ? Collected * RakeBasisPoints / 10_000 : 0;
                var request = new SettleRequest(
                    _claim,
                    table.RoundId,
                    [
                        new SeatSettlement(0, winner == 0 ? Collected - paid : -Collected, winner == 0 ? paid : 0, Turns: 9, MachineTurns: 0),
                        new SeatSettlement(1, winner == 1 ? Collected - paid : -Collected, winner == 1 ? paid : 0, Turns: 9, MachineTurns: 0),
                    ],
                    Collected,
                    paid,
                    RecordFormat: 1,
                    Record);
                await gate.WaitAsync(Ct);
                long began;
                try
                {
                    began = Stopwatch.GetTimestamp();
                    while (true)
                    {
                        var outcome = await _store.SettleAsync(request, Ct);
                        if (outcome is MoneyOutcome<SettledRound, SettleRefusal>.Applied)
                        {
                            break;
                        }

                        if (outcome is not (MoneyOutcome<SettledRound, SettleRefusal>.Unknown or MoneyOutcome<SettledRound, SettleRefusal>.Unavailable))
                        {
                            faults.Enqueue($"a settlement answered {outcome}");
                            return false;
                        }

                        Interlocked.Increment(ref resent);
                    }
                }
                finally
                {
                    gate.Release();
                }

                var done = Stopwatch.GetTimestamp();
                Interlocked.Increment(ref applied);
                if (due >= windowFrom && due < windowTo)
                {
                    settleTimes.Enqueue((done - due, done - began));
                }

                if (done >= windowFrom && done < windowTo)
                {
                    Interlocked.Increment(ref inWindow);
                }

                return true;
            }

            // Every table holds its first round before the clock starts.
            await Task.WhenAll(_tables.Select(table => HoldAsync(table, measured: false)));
            await CheckpointAsync();

            var start = Stopwatch.GetTimestamp();
            var (windowFrom, windowTo) = (start + Ticks(WarmUp), start + Ticks(WarmUp + duration));
            var inFlight = new List<Task>(total);
            var starved = 0;

            // The schedule is kept by a thread of its own that spins to each instant: a timer of the machine is 15 ms coarse.
            var schedule = new Thread(() =>
            {
                for (var index = 0; index < total; index++)
                {
                    var due = start + (long)((double)index * Stopwatch.Frequency / rate);
                    while (Stopwatch.GetTimestamp() < due)
                    {
                        Thread.SpinWait(50);
                    }

                    if (!ready.Reader.TryRead(out var table))
                    {
                        if (index >= warm)
                        {
                            starved++;
                        }

                        while (!ready.Reader.TryRead(out table))
                        {
                            Thread.SpinWait(50);
                            if (!faults.IsEmpty || Ct.IsCancellationRequested)
                            {
                                return;
                            }
                        }
                    }

                    var next = table;
                    inFlight.Add(Task.Run(async () =>
                    {
                        if (await SettleAsync(next, due, windowFrom, windowTo))
                        {
                            await HoldAsync(next, measured: due >= windowFrom && due < windowTo);
                        }
                    }));
                }
            })
            { IsBackground = true, Name = "m1 schedule" };

            using var stopSampling = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                await Task.Delay(WarmUp, Ct);
                return await WaitEventSampler.SampleUntilAsync(_db, stopSampling.Token);
            });
            var betting = bets ? BetsAsync(rake ? BetRun.WithRake : BetRun.WithControl, run, windowFrom, windowTo, duration) : null;
            schedule.Start();
            await Task.Run(schedule.Join, Ct);
            var betRun = betting is null ? null : await betting;
            await stopSampling.CancelAsync();
            var waits = await sampler;
            await Task.WhenAll(inFlight);

            // The rounds still held are settled: every table stack is back at 0.
            ready.Writer.Complete();
            var left = new List<Task<bool>>();
            await foreach (var table in ready.Reader.ReadAllAsync(Ct))
            {
                left.Add(SettleAsync(table, due: 0, windowFrom, windowTo));
            }

            await Task.WhenAll(left);

            var why = new List<string>(faults.Distinct().Take(3));
            var (settledAfter, coinsAfter, rakeAfter) = (await SettledAsync(), await CoinsAsync(), await HouseRakeAsync());
            if (settledAfter - settledBefore != applied)
            {
                why.Add($"{settledAfter - settledBefore} rounds settled in the database, {applied} applied here");
            }

            if (coinsAfter != coinsBefore)
            {
                why.Add($"the coins moved from {coinsBefore} to {coinsAfter}");
            }

            if (rakeAfter - rakeBefore != (rake ? applied * (Collected * RakeBasisPoints / 10_000) : 0))
            {
                why.Add($"the house's rake grew by {rakeAfter - rakeBefore}");
            }

            if (await _db.ScalarAsync<long>("SELECT (SELECT count(*) FROM game.card_round WHERE status = 1) + (SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = 3)") != 0)
            {
                why.Add("a round is left playing, or a table stack is not 0");
            }

            // A point that is OVERLOADED starves by itself — every table stands in the queue of the settlements — and is
            // recorded as overloaded; a point that kept its rate and starved measured its holds, and cannot be used.
            var measuredCount = total - warm;
            var achieved = inWindow / duration.TotalSeconds;
            if (starved > measuredCount / 100 && achieved >= 0.95 * rate)
            {
                why.Add($"the schedule starved {starved} times of {measuredCount}: what was measured is the holds");
            }

            if (settleTimes.Count != measuredCount && faults.IsEmpty)
            {
                why.Add($"{settleTimes.Count} settlements measured of {measuredCount} scheduled");
            }

            var totals = settleTimes.Select(time => time.Total).Order().ToArray();
            var calls = settleTimes.Select(time => time.Call).Order().ToArray();
            var holds = holdTimes.Order().ToArray();
            var tables = new TableRun(
                "1", rate, rake, permits, run, measuredCount, starved, achieved,
                Percentile(totals, 0.50), Percentile(totals, 0.95), Percentile(totals, 0.99), Percentile(totals, 1), Percentile(calls, 0.50), Percentile(calls, 0.99),
                Percentile(holds, 0.50), Percentile(holds, 0.99), resent, WaitEventSampler.Top(waits, 6), string.Join("; ", why));
            return new Measured(tables, betRun);
        }

        /// <summary>
        /// The bet batches as a bet writer sends them: one at a time, the next as soon as the last is done; each
        /// <see cref="BetsABatch"/> bets of players seated at the tables, into the one open Tài Xỉu round. Batches that
        /// START inside the window are measured.
        /// </summary>
        private async Task<BetRun> BetsAsync(string condition, int run, long windowFrom, long windowTo, TimeSpan duration)
        {
            var times = new List<long>();
            var why = new List<string>();
            var escrowBefore = await _host.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, _taiXiuRound, Ct) ?? 0;
            var taken = 0L;
            await Task.Run(
                async () =>
                {
                    while (Stopwatch.GetTimestamp() < windowTo && why.Count == 0)
                    {
                        var batch = Interlocked.Increment(ref _batches);
                        var bets = new BetRequest[BetsABatch];
                        for (var index = 0; index < bets.Length; index++)
                        {
                            // A player keeps to one side of the round (a bet on the other is refused).
                            var player = _players[(int)((((long)batch * BetsABatch) + index) % _players.Length)];
                            bets[index] = new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, player.Id % 2 == 0 ? Side.Tai : Side.Xiu, 1_000);
                        }

                        var began = Stopwatch.GetTimestamp();
                        var outcome = await _taiXiu.PostBetBatchAsync(new BetBatch(_taiXiuRound, $"m1-{batch}", bets), Ct);
                        var done = Stopwatch.GetTimestamp();
                        taken += outcome.Taken.Count;
                        if (outcome.Taken.Count != bets.Length)
                        {
                            why.Add($"a batch took {outcome.Taken.Count} of {bets.Length} bets ({string.Join(", ", outcome.Refused.Values.Distinct())})");
                        }

                        if (began >= windowFrom)
                        {
                            times.Add(done - began);
                        }
                    }
                },
                Ct);

            var escrowAfter = await _host.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, _taiXiuRound, Ct) ?? 0;
            if (escrowAfter - escrowBefore != taken * 1_000)
            {
                why.Add($"the round's escrow grew by {escrowAfter - escrowBefore} for {taken} bets");
            }

            var sorted = times.Order().ToArray();
            return new BetRun(condition, run, sorted.Length, Percentile(sorted, 0.50), Percentile(sorted, 0.95), Percentile(sorted, 0.99), Percentile(sorted, 1), string.Join("; ", why))
            {
                Seconds = duration.TotalSeconds,
            };
        }

        private static long Ticks(TimeSpan time) => (long)(time.TotalSeconds * Stopwatch.Frequency);

        /// <summary>Round ids for a run, drawn before it as the host's pool draws them: a block at a time, never at a deal.</summary>
        private async Task DrawRoundIdsAsync(int atLeast)
        {
            while (_roundIds.Count < atLeast)
            {
                var block = Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await _store.DrawRoundIdsAsync(CardTableStore.MostRoundIdsAtOnce, Ct)).Value;
                for (var index = 0; index < block.Count; index++)
                {
                    _roundIds.Enqueue(block.First + index);
                }
            }
        }

        /// <summary>A checkpoint now, so that none of the last run's falls into this one's window.</summary>
        private async Task CheckpointAsync()
        {
            await using var checkpoint = _db.Admin.CreateCommand("CHECKPOINT");
            await checkpoint.ExecuteNonQueryAsync(Ct);
        }

        private Task<long> SettledAsync() => _db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2");

        /// <summary>Every coin a round or a bet may move, wherever it is: the players', the tables', the rounds' escrows, the house's rake.</summary>
        private Task<long> CoinsAsync() => _db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind IN (1, 2, 3, 20, 30, 32)");

        private Task<long> HouseRakeAsync() => _db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind IN (30, 32)");
    }
}
