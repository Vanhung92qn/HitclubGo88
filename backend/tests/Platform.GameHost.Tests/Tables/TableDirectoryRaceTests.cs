using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A table that is opened while the host tells its tables something (docs/THIET-KE-P6.md §5.8; review FC-7): the
/// opening passed the directory's check BEFORE the telling and registers its table AFTER it. Each test puts the host's
/// call exactly there — inside the opening, after its check and before its table is registered — by a game that calls
/// back while its table is being built.
/// </summary>
public sealed class TableDirectoryRaceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_table_opened_across_the_hosts_retirement_hears_of_it_and_closes()
    {
        using var host = new Host();
        host.Trap.WhileATableIsBuilt = host.Directory.Retire;

        var table = host.Open();

        // The retirement went round the directory before this table was in it. Unheard, it would wait for players on a
        // host that takes none, until the retirement's limit.
        Assert.NotNull(table);
        await StagedClock.InRealTimeAsync(() => table.Glance.Closed && host.Directory.Count == 0, () => "The table opened across the retirement never heard of it.");
        Assert.Empty(host.Log.Errors);
    }

    [Fact]
    public async Task A_stop_waits_for_the_loop_of_a_table_that_was_being_opened_when_it_was_called()
    {
        using var host = new Host();
        Task? stopping = null;
        host.Trap.WhileATableIsBuilt = () => stopping = host.Directory.StopAsync();

        var table = host.Open();
        Assert.NotNull(table);
        await stopping!.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        // "Returns once every table's loop has ended": the one that was registered after the stop went round, too.
        Assert.True(table.Glance.Closed);
        Assert.Equal(0, host.Directory.Count);
        Assert.Empty(host.Log.Errors);
    }

    [Fact]
    public async Task A_table_opened_while_the_host_ends_is_not_left_in_the_directory_with_a_dead_loop()
    {
        var host = new Host();
        host.Trap.WhileATableIsBuilt = host.Dispose;

        var table = host.Open();

        // Its loop ends at once — the host has ended — and takes the table out of the directory with it: no join is ever
        // matched to a table that will never answer. And an end of the host is not a fault of the table.
        Assert.NotNull(table);
        await StagedClock.InRealTimeAsync(() => host.Directory.Count == 0, () => "A table whose loop is dead stayed in the directory.");
        Assert.Null(host.Directory.Find(table.TableId));
        Assert.Empty(host.Log.Errors);
    }

    /// <summary>A game that calls back, once, while a table of it is being built.</summary>
    private sealed class TrapGame : ITableGame
    {
        private readonly LowCardPays _game = new();

        public Action? WhileATableIsBuilt { get; set; }

        public int GameId => 96;

        public TableRules Rules
        {
            get
            {
                var call = WhileATableIsBuilt;
                WhileATableIsBuilt = null;
                call?.Invoke();
                return _game.Rules;
            }
        }

        public IReadOnlySet<long> RoomCommands => _game.RoomCommands;

        public long HoldFor(long stake, int dealt) => _game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => _game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) => _game.Deal(request, random);

        public JsonArray Snapshot(TableSnapshot table) => _game.Snapshot(table);
    }

    private sealed class Host : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Parts _parts = new();

        public Host()
        {
            var store = new FakeTableStore(Time);
            Store = store;
            var services = new TableServices(
                store, new RoundIdPool(store, RetryJitter.None, Time, Log), new TableClock(Time), new ScriptedRandom(1), new RecordingWrites(store), RetryJitter.None, Time,
                TablePolicy.Default, new TableMetrics(_parts), Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = static line => line,
            };
            Directory = new TableDirectory(TableWorld.Host, [Trap], services);
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public RecordingLogger Log { get; } = new();

        public TrapGame Trap { get; } = new();

        public TableDirectory Directory { get; }

        /// <summary>A table's row is opened and the table registered: the game's callback runs in between.</summary>
        public TableActor? Open() => Directory.Open(Store.OpenTable(TableWorld.Host, Trap.GameId, stake: 100, seats: 2), new PoolKey(Trap.GameId, 100, 2));

        public void Dispose()
        {
            Directory.Dispose();
            _stop.Cancel();
            _stop.Dispose();
            _parts.Dispose();
        }

        private sealed class Parts : System.Diagnostics.Metrics.IMeterFactory
        {
            private readonly List<System.Diagnostics.Metrics.Meter> _meters = [];

            public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options)
            {
                var meter = new System.Diagnostics.Metrics.Meter(options);
                _meters.Add(meter);
                return meter;
            }

            public void Dispose()
            {
                foreach (var meter in _meters)
                {
                    meter.Dispose();
                }
            }
        }
    }
}
