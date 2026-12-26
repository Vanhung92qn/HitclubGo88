using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// Classic's jackpot in the host (docs/cong/go88/HOP-DONG-AVIATOR.md §8; docs/THIET-KE-HU.md model A, version 2 — LAB ONLY):
/// whether it runs (<see cref="JackpotSwitch"/>: its switch on and public sign-up explicitly closed; off, the game sends no <c>eI</c> and
/// its take-off decides no ask), what the virtual table adds to a take-off, and what the narrator and the history read. It pops nothing
/// itself: an operator asks, the take-off decides, in the database. A read of the narrator's is a display beside the round and never holds it up: within <see cref="ReadBudget"/>, or told without.
/// </summary>
internal sealed partial class AviatorClassicJackpot : IAviatorJackpotClose
{
    /// <summary>The longest the narrator waits for the pool, or for a round's pop: past it the round is told without them.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly short _gameId;
    private readonly AviatorClassicVirtualTable _table;
    private readonly JackpotStore _store;
    private readonly AviatorHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public AviatorClassicJackpot(
        short gameId,
        bool asked,
        (bool On, string? Off) state,
        AviatorClassicVirtualTable table,
        JackpotStore store,
        AviatorHistoryStore history,
        DatabaseWork database,
        TimeProvider time,
        ILogger<AviatorClassicJackpot> logger)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _gameId = gameId;
        _table = table;
        _store = store;
        _history = history;
        _database = database;
        _time = time;
        _logger = logger;
        _unread = new LogThrottle(time, LogWindow);
        On = state.On;
        if (state.On)
        {
            Log.On(logger, gameId);
        }
        else if (asked)
        {
            // Asked for, refused: its switch is on, and sign-up is not explicitly closed.
            Log.Refused(logger, gameId, state.Off ?? "it may not run");
        }
    }

    /// <summary>The game's jackpot runs: its meter told, its rounds' take-offs deciding asks.</summary>
    public bool On { get; }

    /// <summary>What the virtual table showed staked in the round by its take-off (<see cref="AviatorClassicVirtualTable.ShownToTheClose"/>).</summary>
    public JackpotClose? ShownToTheClose(long roundId) => _table.ShownToTheClose(roundId);

    /// <summary>
    /// The pool as the game has told it (<see cref="AviatorHistoryStore.ReadShownPoolAsync"/>): 🔴 a round in the air that pops shows the
    /// pool its take-off made, never the seed its pop left — what 100006 tells, and what may be read in the air. Null when the jackpot is
    /// off, the game has no pool, or it could not be read within <see cref="ReadBudget"/>.
    /// </summary>
    public async Task<long?> PotAsync(CancellationToken cancellationToken)
    {
        if (!On)
        {
            return null;
        }

        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            return await _database.BackgroundAsync(_history.ReadShownPoolAsync, bounded.Token);
        }
        catch (Exception ex) when (Unread(ex, "pool", cancellationToken))
        {
            return null;
        }
    }

    /// <summary>
    /// Round <paramref name="roundId"/>'s shares, if it popped and the jackpot runs: every one, the largest first — what the narrator tells
    /// at the round's end (100016). Not read within <see cref="ReadBudget"/>: none; the round is told without it, its money paid.
    /// </summary>
    public async Task<IReadOnlyList<JackpotShare>?> PoppedAsync(long roundId, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return null;
        }

        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            var popped = await _database.BackgroundAsync(token => _store.ReadPoppedAsync(_gameId, roundId, token), bounded.Token);
            return popped is null ? null : await _database.BackgroundAsync(token => _store.ReadSharesAsync(popped.Id, int.MaxValue, token), bounded.Token);
        }
        catch (Exception ex) when (Unread(ex, "pop", cancellationToken))
        {
            return null;
        }
    }

    /// <summary>A page of the game's pops of rounds that ended, newest first, each with its largest shares: none while the jackpot is off.</summary>
    public async Task<(IReadOnlyList<AviatorJackpotPopLine> Pops, long Count)> HistoryAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return ([], 0);
        }

        return await _database.BoundedAsync(token => _history.ReadJackpotPopsAsync(skip, limit, token), cancellationToken);
    }

    // A narrator's read that failed or took past ReadBudget: logged at most once a window, and the round goes on without it. The host
    // stopping is no such failure: it ends the narration as before.
    private bool Unread(Exception exception, string what, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (_unread.TryWrite(out var heldBack))
        {
            if (exception is OperationCanceledException || DatabaseWork.IsTransient(exception))
            {
                Log.Unread(_logger, _gameId, what, exception is OperationCanceledException ? $"no answer within {ReadBudget.TotalSeconds:0.#} s" : DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.UnreadFailed(_logger, exception, _gameId, what, heldBack);
            }
        }

        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator {GameId}'s jackpot is ON — LAB ONLY: a number beside the game, popped only by an operator's ask in a round whose crash was not set, shared to the players who bet in it, paid by the house (docs/THIET-KE-HU.md model A, version 2); public sign-up is closed")]
        public static partial void On(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator {GameId}'s jackpot is OFF although its switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator {GameId}'s jackpot {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
        public static partial void Unread(ILogger logger, short gameId, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator {GameId}'s jackpot {What} could not be read, the round told without it ({HeldBack} more held back)")]
        public static partial void UnreadFailed(ILogger logger, Exception exception, short gameId, string what, long heldBack);
    }
}
