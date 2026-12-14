using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// Aviator's jackpot in the host (docs/THIET-KE-HU.md model A, version 2; docs/THIET-KE-AVIATOR.md §17 — LAB ONLY), as Rồng Hổ's: whether
/// it runs (<see cref="JackpotSwitch"/>: its switch on and public sign-up explicitly closed; off, the game shows no meter and its take-off
/// decides no ask), what the virtual table showed staked by a round's take-off (<see cref="ShownToTheClose"/>, the driver's), and what the
/// narrator and the history read. It pops nothing itself: an operator asks (the admin page, the worker's jackpot-pop), the take-off
/// decides, in the database. What the narrator reads is a display beside the round and never holds it up: each read within
/// <see cref="ReadBudget"/>, and past it, or failed, the round is told without it, the failure logged at most once a window.
/// </summary>
internal sealed partial class AviatorSunPhungJackpot : IAviatorJackpotClose
{
    /// <summary>The longest the narrator waits for the pool, or for a round's pop: past it the round is told without them.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly short _gameId;
    private readonly JackpotStore _store;
    private readonly AviatorHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly AviatorSunPhungVirtualTable _table;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public AviatorSunPhungJackpot(
        short gameId,
        bool asked,
        (bool On, string? Off) state,
        JackpotStore store,
        AviatorHistoryStore history,
        DatabaseWork database,
        AviatorSunPhungVirtualTable table,
        TimeProvider time,
        ILogger<AviatorSunPhungJackpot> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _gameId = gameId;
        _store = store;
        _history = history;
        _database = database;
        _table = table;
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

    /// <summary>The game's jackpot runs: a meter shown, its rounds' take-offs deciding asks.</summary>
    public bool On { get; }

    /// <summary>
    /// What the virtual table showed staked in round <paramref name="roundId"/> by its take-off — nothing when the table is off: then only
    /// the wallets that bet share a pop, and with none the ask is cancelled. 🔴 Null when the table is on and cannot say (it fell behind):
    /// the take-off then decides no ask — it waits, and the next take-off cancels it — rather than give the wallets the guests' part.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        if (!_table.Enabled)
        {
            return JackpotClose.Nothing;
        }

        var shown = _table.ShownToTheClose(roundId);
        if (shown is null)
        {
            Log.TableBehind(_logger, _gameId, roundId);
        }

        return shown;
    }

    /// <summary>The pool as it stands; null when the jackpot is off, the game has no pool, or it could not be read within <see cref="ReadBudget"/>.</summary>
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
            return (await _database.BackgroundAsync(token => _store.ReadPoolAsync(_gameId, token), bounded.Token))?.Amount;
        }
        catch (Exception ex) when (Unread(ex, "pool", cancellationToken))
        {
            return null;
        }
    }

    /// <summary>
    /// Round <paramref name="roundId"/>'s shares, if it popped and the jackpot runs: every one, the largest first — what the narrator tells
    /// after the round's end (frame 908). Not read within <see cref="ReadBudget"/>: none; the round is told without it, its money paid.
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

    // A narrator's read that failed or took past ReadBudget: logged at most once a window, and the round goes on without it.
    // The host stopping is no such failure: it ends the narration as before.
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator {GameId}'s jackpot is ON — LAB ONLY: a number beside the game, popped only by an operator's ask in a round whose crash was not set, shared to everyone who bet in it — the virtual table's names shown, the real players paid by the house (docs/THIET-KE-HU.md model A, version 2); public sign-up is closed")]
        public static partial void On(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator {GameId}'s virtual table had not shown round {RoundId} through its betting at its take-off: the round decides no jackpot ask (the next take-off cancels it) and adds nothing to the pool")]
        public static partial void TableBehind(ILogger logger, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator {GameId}'s jackpot is OFF although its switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator {GameId}'s jackpot {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
        public static partial void Unread(ILogger logger, short gameId, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator {GameId}'s jackpot {What} could not be read, the round told without it ({HeldBack} more held back)")]
        public static partial void UnreadFailed(ILogger logger, Exception exception, short gameId, string what, long heldBack);
    }
}
