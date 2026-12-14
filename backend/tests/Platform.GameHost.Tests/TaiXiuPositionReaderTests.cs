using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The positions' reader (review P-4, P-5): the zones that ask for their own bet together are read in one statement, each
/// answered with its own position — or with none, which is an answer. What every coalescing reader does (never an answer
/// older than its ask, a read's budget, a broken key read again by halves) is BalanceReaderTests'; here are the pairs,
/// the "none", the two numbers of its share of the database door, and the store's side of it.
/// </summary>
public sealed class TaiXiuPositionReaderTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly PositionRecord Seven = new(7, Side.Tai, 5_000, null, null, null);
    private static readonly PositionRecord Eight = new(8, Side.Xiu, 3_000, null, null, null);
    private static readonly PositionRecord SevenAgain = new(7, Side.Xiu, 1_000, 0, 1_980, 20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Zones_that_ask_together_share_one_statement_and_each_is_answered_with_its_own_position_or_with_none()
    {
        await using var h = new Harness { Releases = true };
        h.Held[(1, 7)] = Seven;
        h.Held[(1, 8)] = Eight;
        h.Held[(2, 7)] = SevenAgain;
        // Queued before the reader starts: its first lane takes what waits as it starts, with nothing left to chance. Player
        // 7 in two rounds, player 9 without a bet, player 8 from two of its zones.
        (long RoundId, long PlayerId)[] pairs = [(1, 7), (1, 8), (2, 7), (1, 9), (1, 8)];
        var asks = pairs.Select(pair => h.Reader.AskAsync(pair, Ct)).ToList();

        await h.Reader.StartAsync(Ct);
        var answers = await Task.WhenAll(asks).WaitAsync(Patience, Ct);

        Assert.Equal([Seven, Eight, SevenAgain, null, Eight], answers);
        // One statement, each pair once.
        Assert.Equal([(1, 7), (1, 8), (2, 7), (1, 9)], Assert.Single(h.Reads).Pairs);
        Assert.Equal(5, h.Numbers.Sum("taixiu.position.asks", AskOutcome.Answered));
        Assert.Equal(5, h.Numbers.Sum("taixiu.position.asks"));
        Assert.Equal([4.0], h.Numbers.Values("taixiu.position.read.pairs"));
        // Each ask timed from the moment it was made, on the clock the test holds still.
        Assert.Equal(Enumerable.Repeat(0.0, 5), h.Numbers.Values("taixiu.position.ask.duration"));
    }

    [Fact]
    public async Task Two_reads_are_in_flight_at_most_each_of_a_thousand_pairs_at_most_on_one_permit_each()
    {
        // Pinned by hand: the two numbers the positions' share of the door is reasoned from (TaiXiuPositionReader's remarks).
        Assert.Equal((2, 1_000), (TaiXiuPositionReader.ReadsInFlight, TaiXiuPositionReader.PositionsPerRead));
        await using var h = new Harness();
        var asks = Enumerable.Range(1, 2_500).Select(player => h.Reader.AskAsync((1, player), Ct)).ToList();

        await h.Reader.StartAsync(Ct);

        // 2 reads of 1,000 pairs, 2 of the door's 24 permits for 2,000 asks, 500 left waiting.
        Assert.Equal([1_000, 1_000], h.Reads.Select(read => read.Pairs.Count));
        Assert.Equal(2, h.Gate.InUse);
        Assert.Equal(Enumerable.Range(1, 1_000).Select(player => (1L, (long)player)), h.Reads[0].Pairs);
        Assert.Equal(Enumerable.Range(1_001, 1_000).Select(player => (1L, (long)player)), h.Reads[1].Pairs);

        h.Reads[0].Release();
        var third = await h.ReadAsync(2);
        Assert.Equal(Enumerable.Range(2_001, 500).Select(player => (1L, (long)player)), third.Pairs);
        Assert.Equal(2, h.MostInFlight);
        h.ReleaseAll();

        Assert.All(await Task.WhenAll(asks).WaitAsync(Patience, Ct), Assert.Null);
        Assert.Equal(0, h.Gate.InUse);
    }

    /// <summary>
    /// The positions' reader is held to the same rule as the balances' — the same mechanism (review B2-1, iv): a statement
    /// that does not come back within a read's budget is left behind with its permit, and the pairs it carried are read
    /// again by its lane's next statement. A zone's snapshot waits a read's budget for a dead connection, not its own.
    /// Its numbers: two lanes, two commands left behind a lane, six permits of the door at the very worst.
    /// </summary>
    [Fact]
    public async Task A_statement_that_does_not_come_back_is_left_behind_at_a_reads_budget_and_its_pairs_are_read_again()
    {
        Assert.Equal(
            (2, 4, 6),
            (TaiXiuPositionReader.ReadsInFlight, CoalescedRead.LeftBehindALane * TaiXiuPositionReader.ReadsInFlight,
                CoalescedRead.PermitsAtWorst(TaiXiuPositionReader.ReadsInFlight)));
        await using var h = new Harness();
        h.Held[(1, 7)] = Seven;
        await h.Reader.StartAsync(Ct);
        // A pair a lane, each alone, each on a statement that hangs.
        var bet = h.Reader.AskAsync((1, 7), Ct);
        var none = h.Reader.AskAsync((1, 9), Ct);
        await h.ReadAsync(1);

        h.Clock.Advance(CoalescedRead.Budget);

        // Each lane leaves its statement — the command keeps its permit — and reads its pair again.
        var again = new[] { await h.ReadAsync(2), await h.ReadAsync(3) };
        Assert.Equal([(1L, 7L), (1L, 9L)], again.SelectMany(read => read.Pairs).Order());
        Assert.Equal((2, 4), (h.Reader.LeftBehind, h.Gate.InUse));
        foreach (var read in again)
        {
            read.Release();
        }

        Assert.Equal(Seven, await bet.WaitAsync(Patience, Ct));
        Assert.Null(await none.WaitAsync(Patience, Ct));
        await EventuallyAsync(() => h.Numbers.Values("taixiu.position.ask.duration").Count == 2);
        Assert.Equal(Enumerable.Repeat(CoalescedRead.Budget.TotalMilliseconds, 2), h.Numbers.Values("taixiu.position.ask.duration"));
        Assert.Equal((2.0, 2.0), (h.Numbers.Sum("taixiu.position.asks"), h.Numbers.Sum("taixiu.position.asks", AskOutcome.Answered)));
        Assert.Equal(2, h.Numbers.Sum("taixiu.position.reads.left"));

        // The commands left behind come back at last: their permits with them, and nobody is told twice.
        h.ReleaseAll();
        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
        Assert.Equal(2, h.Numbers.Sum("taixiu.position.asks"));
        // Every statement timed as it came back, those left behind too.
        Assert.Equal(4, h.Numbers.Values("taixiu.position.read.duration").Count);
    }

    /// <summary>
    /// The host's reader over the scripted rounds of the narrator's tests, which have no statement to send: an ask gets what
    /// a test scripts for the read of one position — the position, none, or the fault. (What the narrator's tests stand
    /// on once its snapshots ask the reader.)
    /// </summary>
    [Fact]
    public async Task Over_the_scripted_rounds_of_the_narrators_tests_an_ask_gets_what_is_scripted_for_the_read_of_one_position()
    {
        var rounds = new ScriptedRounds();
        rounds.Positions(1, Seven, Eight);
        rounds.Positions(2, SevenAgain);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var database = new DatabaseWork(new NoLedger(), clock, new DatabaseGate(new RealtimeMetrics(TestMeterFactory.Shared), clock));
        await using var reader = new TaiXiuPositionReader(rounds, database, metrics, clock, NullLogger<TaiXiuPositionReader>.Instance);
        await reader.StartAsync(Ct);

        Assert.Equal(Seven, await reader.AskAsync((1, 7), Ct).WaitAsync(Patience, Ct));
        Assert.Equal(SevenAgain, await reader.AskAsync((2, 7), Ct).WaitAsync(Patience, Ct));
        Assert.Null(await reader.AskAsync((2, 8), Ct).WaitAsync(Patience, Ct));
        Assert.Equal(3, rounds.PositionReads);

        var fault = new InvalidOperationException("The scripted database is away.");
        rounds.PositionFault = fault;
        Assert.Same(fault, await Assert.ThrowsAsync<InvalidOperationException>(() => reader.AskAsync((1, 8), Ct).WaitAsync(Patience, Ct)));
    }

    /// <summary>
    /// The review's B2-3. The store's ONE statement for many pairs was reached through the interface only while two
    /// signatures stayed identical, and every test of it called the concrete class: a drift fell back, green, to a
    /// statement a pair. Here the host's reader is built as the host builds it — over the store as the INTERFACE — on
    /// real PostgreSQL, fifty pairs asked together: the database is sent one statement that names game.round_player.
    /// </summary>
    /// <remarks>
    /// The database is real and answers when it answers; the reader's budgets are on a clock that stands still. On the
    /// real clock this test stood on a machine's speed: on a loaded one (CI on the production box, CPU stolen) the first
    /// statement of the new pool took more than a read's budget (<see cref="CoalescedRead.Budget"/>, 1 s), was left
    /// behind exactly as the rule says, and its fifty asks rode a second statement — "[50, 50]", where what is asserted
    /// here is the STORE's one statement for many pairs, not how often the reader sends it (T-16). On a clock nothing
    /// moves, no read is left behind and no ask ends late, however slow the machine: what bounds the test in real time
    /// is its own patience, and the store's own command timeout.
    /// </remarks>
    [Fact]
    public async Task Through_the_interface_the_real_store_reads_fifty_pairs_in_one_statement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var bettor = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 6_000)), Ct);
        // A pool of its own, whose every command is told as the driver sends it.
        var sent = new SentCommands();
        var counted = new NpgsqlDataSourceBuilder(db.AppConnectionString);
        counted.UseLoggerFactory(sent);
        await using var source = counted.Build();
        ITaiXiuRoundStore store = new TaiXiuRoundStore(source, TestDatabase.LedgerOver(source), TimeProvider.System, TaiXiuClassicGame.GameId);
        // The pool's first connection is opened here, not by the statement the test counts: what the patience below
        // bounds is the statement alone.
        await using (await source.OpenConnectionAsync(Ct))
        {
        }

        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var numbers = new MeterRecorder(metrics.Meter);
        // The reader's clock, the database work's and the door's: one that stands still (the remarks).
        var budgets = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var gate = new DatabaseGate(new RealtimeMetrics(TestMeterFactory.Shared), budgets);
        await using var reader = new TaiXiuPositionReader(
            store, new DatabaseWork(new NoLedger(), budgets, gate), metrics, budgets, NullLogger<TaiXiuPositionReader>.Instance);
        // Asked before the reader starts: its first lane takes what waits as it starts — the bettor and 49 who did not bet.
        var asks = Enumerable.Range(0, 50).Select(other => reader.AskAsync((round.Id, bettor.Id + other), Ct)).ToList();

        await reader.StartAsync(Ct);
        var answers = await Task.WhenAll(asks).WaitAsync(Patience, Ct);

        Assert.Equal(new PositionRecord(bettor.Id, Side.Tai, 6_000, null, null, null), answers[0]);
        Assert.All(answers.Skip(1), Assert.Null);
        Assert.Equal([50.0], numbers.Values("taixiu.position.read.pairs"));
        Assert.Equal((0, 0.0), (reader.LeftBehind, numbers.Sum("taixiu.position.reads.left")));
        var positions = sent.Texts.Where(text => text.Contains("game.round_player", StringComparison.Ordinal)).ToList();
        Assert.True(positions.Count == 1, $"the database was sent {positions.Count} statements for 50 pairs: {string.Join(" | ", positions.Take(3))}");
        // The statement of many pairs: the keys as two arrays, the table joined by them.
        Assert.Contains("unnest($1::bigint[], $2::bigint[])", positions[0], StringComparison.Ordinal);
    }


    /// <summary>
    /// A logger factory for a pool: keeps the text of every command the driver says it executed (its "Npgsql.Command"
    /// lines carry the statement as their CommandText).
    /// </summary>
    private sealed class SentCommands : ILoggerFactory, ILogger
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _texts = new();

        public IReadOnlyList<string> Texts => [.. _texts];

        public ILogger CreateLogger(string categoryName) => categoryName == "Npgsql.Command" ? this : NullLogger.Instance;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // A command is told twice — as it starts (Debug) and once it is over (Information): counted when it is over.
            if (logLevel == LogLevel.Information
                && state is IReadOnlyList<KeyValuePair<string, object?>> values
                && values.FirstOrDefault(value => value.Key == "CommandText").Value is string text)
            {
                _texts.Enqueue(text);
            }
        }
    }

    /// <summary>Waits until <paramref name="reached"/> — past its patience it returns: the assertions tell.</summary>
    private static async Task EventuallyAsync(Func<bool> reached)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!reached() && System.Diagnostics.Stopwatch.GetElapsedTime(started) < Patience)
        {
            await Task.Delay(5, Ct);
        }
    }

    /// <summary>
    /// The reader over a store the test holds: each read is recorded as it STARTS, with the pairs it asks for, and answers —
    /// with what <see cref="Held"/> holds of them — when the test lets it (or at once: <see cref="Releases"/>).
    /// </summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly Lock _lock = new();
        private readonly List<Read> _reads = [];
        private readonly TaiXiuMetrics _metrics = new(TestMeterFactory.Shared);
        private TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inFlight;

        public Harness()
        {
            Numbers = new MeterRecorder(_metrics.Meter);
            Gate = new DatabaseGate(new RealtimeMetrics(TestMeterFactory.Shared), Clock);
            Reader = new TaiXiuPositionReader(ReadAsync, new DatabaseWork(new NoLedger(), Clock, Gate), _metrics, Clock, NullLogger.Instance);
        }

        public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

        /// <summary>What the database holds.</summary>
        public Dictionary<(long RoundId, long PlayerId), PositionRecord> Held { get; } = [];

        /// <summary>True: a read answers at once.</summary>
        public bool Releases { get; init; }

        public MeterRecorder Numbers { get; }

        public DatabaseGate Gate { get; }

        public TaiXiuPositionReader Reader { get; }

        public int MostInFlight { get; private set; }

        public IReadOnlyList<Read> Reads
        {
            get
            {
                lock (_lock)
                {
                    return [.. _reads];
                }
            }
        }

        /// <summary>The read of that place, once it has started.</summary>
        public async Task<Read> ReadAsync(int index)
        {
            while (true)
            {
                Task started;
                lock (_lock)
                {
                    if (_reads.Count > index)
                    {
                        return _reads[index];
                    }

                    started = _started.Task;
                }

                await started.WaitAsync(Patience, Ct);
            }
        }

        public void ReleaseAll()
        {
            foreach (var read in Reads)
            {
                read.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            // Whatever a test left in flight is let go: a held read would hold the disposal.
            ReleaseAll();
            await Reader.DisposeAsync();
            Numbers.Dispose();
            _metrics.Dispose();
        }

        private async Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadAsync(
            IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken)
        {
            var read = new Read([.. pairs]);
            Dictionary<(long RoundId, long PlayerId), PositionRecord> held;
            lock (_lock)
            {
                // A statement's snapshot: what the database holds as the read starts.
                held = pairs.Where(Held.ContainsKey).ToDictionary(pair => pair, pair => Held[pair]);
                _reads.Add(read);
                MostInFlight = Math.Max(MostInFlight, ++_inFlight);
                var started = _started;
                _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                started.TrySetResult();
            }

            try
            {
                if (!Releases)
                {
                    await read.Released.WaitAsync(cancellationToken);
                }

                return held;
            }
            finally
            {
                lock (_lock)
                {
                    _inFlight--;
                }
            }
        }
    }

    private sealed class Read(IReadOnlyList<(long RoundId, long PlayerId)> pairs)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<(long RoundId, long PlayerId)> Pairs { get; } = pairs;

        public Task Released => _released.Task;

        public void Release() => _released.TrySetResult();
    }
}
