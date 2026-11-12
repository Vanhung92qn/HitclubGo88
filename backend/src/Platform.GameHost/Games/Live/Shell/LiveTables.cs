using System.Collections.Concurrent;
using Platform.Infrastructure.Games.Live.Money;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.Shell;

/// <summary>
/// A live table as this host last read it (docs/THIET-KE-LIVE.md §6.1): the table read, its last Dealer results (newest first), and a
/// version that grows with every change — what a game lane's commands answer from and its narrator tells.
/// </summary>
internal sealed record LiveTableView(long Version, LiveTableRead Table, IReadOnlyList<LiveResult> Results);

/// <summary>
/// What this host reads of each live table whose game has rules, for the game lanes (docs/THIET-KE-LIVE.md §6.1): every
/// <see cref="Sweep"/>, one statement a game (<see cref="LiveBetStore.ReadTableAsync"/>), and its last results again only when a new one is
/// in. A narrator waits for the next change (<see cref="WaitForChangeAsync"/>); a command reads the last view (<see cref="TableOf"/>).
/// Nothing here writes; a read that fails leaves the last view as it was, and is tried again at the next sweep.
/// </summary>
internal sealed partial class LiveTables : BackgroundService
{
    /// <summary>How often each table is read: until the feed wakes the hosts (bus live.round), the path that is always right.</summary>
    public static readonly TimeSpan Sweep = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The Dealer results kept of a table: what the upstream sends in 1950's history (200, the 305 lane's capture of the real socket).
    /// Never exactly <see cref="FatalResults"/> — see it.
    /// </summary>
    public const int ResultsKept = 200;

    /// <summary>
    /// The one length a table's results must never have: Tài Xỉu Live reads its history from <c>d.length &lt; 100 ? 0 : d.length - 101</c>
    /// (TaiXiuLiveStreamController.ts:1199) — at exactly 100 rows that is <c>d[-1]</c>, undefined, and 1950 dies on it. Fewer are read whole,
    /// 101 or more from the 101st newest. A mirror that holds exactly this many results (a table just begun) is shown one less.
    /// </summary>
    public const int FatalResults = 100;

    private readonly LiveBetStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<LiveTables> _logger;
    private readonly LogThrottle _failures;
    private readonly ConcurrentDictionary<short, Table> _tables = new();

    public LiveTables(LiveBetStore store, ILiveRulesCatalog catalog, TimeProvider time, ILogger<LiveTables> logger)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _store = store;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        foreach (var gameId in LiveBettingOptions.LiveGames.Where(game => catalog.RulesOf(game) is not null))
        {
            _tables[gameId] = new Table();
        }
    }

    /// <summary>The games read here: those whose rules a lane has given.</summary>
    public IReadOnlyCollection<short> Games => [.. _tables.Keys.Order()];

    /// <summary>The game's table as last read; null before its first read, or for a game not read here.</summary>
    public LiveTableView? TableOf(short gameId) => _tables.TryGetValue(gameId, out var table) ? table.View : null;

    /// <summary>The game's table once its version is past <paramref name="sinceVersion"/> (at once when it already is).</summary>
    public async Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken)
    {
        if (!_tables.TryGetValue(gameId, out var table))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a live game read here.");
        }

        while (true)
        {
            var changed = table.Changed;
            if (table.View is { } view && view.Version > sinceVersion)
            {
                return view;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads every table once now (the tests, and a wake-up).</summary>
    public async Task ReadAllAsync(CancellationToken cancellationToken)
    {
        foreach (var (gameId, table) in _tables)
        {
            try
            {
                await ReadAsync(gameId, table, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    ReadFailed(_logger, ex, gameId, heldBack);
                }
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await ReadAllAsync(stoppingToken).ConfigureAwait(false);
            try
            {
                await Task.Delay(Sweep, _time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task ReadAsync(short gameId, Table table, CancellationToken cancellationToken)
    {
        var read = await _store.ReadTableAsync(gameId, cancellationToken).ConfigureAwait(false);
        var last = table.View;
        // The results again only when a new one is in: the newest Dealer round has its result and the last results do not start with it.
        var results = last?.Results ?? [];
        // Read again when the newest result is not the first of them — whatever phase the newest round is in: one that opened at once after
        // the result must not hide it until its own (a fake round right after a result, the 323 lane).
        if (last is null || (read.NewestResult is { } newest && (results.Count == 0 || results[0].SessionId != newest)))
        {
            results = Shown(await _store.ReadResultsAsync(gameId, ResultsKept, cancellationToken).ConfigureAwait(false));
        }

        if (last is not null && last.Table.SameAs(read) && ReferenceEquals(results, last.Results))
        {
            return;
        }

        table.Publish(new LiveTableView((last?.Version ?? 0) + 1, read, results));
    }

    /// <summary>The results as a table shows them: never <see cref="FatalResults"/> long — then the oldest is left out (newest first).</summary>
    internal static IReadOnlyList<LiveResult> Shown(IReadOnlyList<LiveResult> results) =>
        results.Count == FatalResults ? [.. results.Take(FatalResults - 1)] : results;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: its table could not be read; the last view stands ({HeldBack} more held back)")]
    private static partial void ReadFailed(ILogger logger, Exception exception, short gameId, long heldBack);

    /// <summary>One table's last view, and the signal its next change sets.</summary>
    private sealed class Table
    {
        private readonly Lock _lock = new();
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private LiveTableView? _view;

        public LiveTableView? View
        {
            get
            {
                lock (_lock)
                {
                    return _view;
                }
            }
        }

        public Task Changed
        {
            get
            {
                lock (_lock)
                {
                    return _changed.Task;
                }
            }
        }

        public void Publish(LiveTableView view)
        {
            TaskCompletionSource changed;
            lock (_lock)
            {
                _view = view;
                changed = _changed;
                _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.TrySetResult();
        }
    }
}
