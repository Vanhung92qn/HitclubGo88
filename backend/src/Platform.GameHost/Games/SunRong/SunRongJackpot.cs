using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Sun Rồng's jackpot in the host (docs/THIET-KE-HU.md model A, version 2; docs/THIET-KE-SUN-RONG.md §10 — LAB ONLY), as Aviator's:
/// whether it runs (<see cref="JackpotSwitch"/>: its switch on and public sign-up explicitly closed; off, the pool stays where it stands
/// and no close decides an ask), what a round's close adds from the virtual table (<see cref="ShownToTheClose"/>, the driver's), and
/// what the narrator and the history read. It pops nothing itself: an operator asks (the admin page, the worker's jackpot-pop), the
/// close decides, in the database. What the narrator reads is a display beside the round and never holds it up: each read within
/// <see cref="ReadBudget"/>, and past it, or failed, the round is told without it — its money paid all the same —, the failure logged
/// at most once a window.
/// </summary>
internal sealed partial class SunRongJackpot
{
    /// <summary>The longest the narrator waits for a round's pop: past it the round is told without the shares.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlyDictionary<long, long> NoShares = new Dictionary<long, long>();

    private readonly short _gameId;
    private readonly JackpotStore _store;
    private readonly SunRongHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly SunRongVirtualTable _table;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public SunRongJackpot(
        short gameId,
        bool asked,
        (bool On, string? Off) state,
        JackpotStore store,
        SunRongHistoryStore history,
        DatabaseWork database,
        SunRongVirtualTable table,
        TimeProvider time,
        ILogger<SunRongJackpot> logger)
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

    /// <summary>The game's jackpot runs: its rounds add to the pool and their closes decide asks.</summary>
    public bool On { get; }

    /// <summary>
    /// What the virtual table showed staked in round <paramref name="roundId"/> by its close, for the close to add to the pool and decide the ask over —
    /// nothing when the table is off: then only the wallets on the asked colour share a pop, and with none there the ask is cancelled. 🔴 Null while the
    /// jackpot is off, and when the table is on and cannot say (it fell behind): the close then neither grows the pool nor decides an ask — it waits, and
    /// the next close cancels it — rather than give the wallets the guests' part.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        if (!On)
        {
            return null;
        }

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

    /// <summary>
    /// The real players' shares of round <paramref name="roundId"/>'s pop, by player — what each one's own line of the result adds
    /// (<c>jW</c>, inside <c>wm</c>). Empty when the round did not pop; null when it could not be read within <see cref="ReadBudget"/>:
    /// the round is told without them, the shares paid all the same (the balance each line carries has them).
    /// </summary>
    public async Task<IReadOnlyDictionary<long, long>?> WalletSharesAsync(long roundId, CancellationToken cancellationToken)
    {
        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            var popped = await _database.BackgroundAsync(token => _store.ReadPoppedAsync(_gameId, roundId, token), bounded.Token);
            if (popped is null)
            {
                return NoShares;
            }

            var shares = await _database.BackgroundAsync(token => _store.ReadSharesAsync(popped.Id, int.MaxValue, token), bounded.Token);
            return shares.Where(share => share.Wallet).ToDictionary(share => share.PlayerId, share => share.Won);
        }
        catch (Exception ex) when (Unread(ex, "pop", cancellationToken))
        {
            return null;
        }
    }

    /// <summary>A page of the game's pops of rounds that ended, newest first, each with its largest shares: none while the jackpot is off.</summary>
    public async Task<(IReadOnlyList<SunRongJackpotPopLine> Pops, long Count)> HistoryAsync(int skip, int limit, CancellationToken cancellationToken)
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong {GameId}'s jackpot is ON — LAB ONLY: a number beside the game, popped only by an operator's ask on a colour in a round whose result was not set, shared to everyone on that colour — the virtual table's names shown, the real players paid by the house (docs/THIET-KE-HU.md model A, version 2); public sign-up is closed")]
        public static partial void On(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong {GameId}'s virtual table had not shown round {RoundId} through its last planned bet at its close: the round decides no jackpot ask (the next close cancels it) and adds nothing to the pool")]
        public static partial void TableBehind(ILogger logger, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong {GameId}'s jackpot is OFF although its switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong {GameId}'s jackpot {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
        public static partial void Unread(ILogger logger, short gameId, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong {GameId}'s jackpot {What} could not be read, the round told without it ({HeldBack} more held back)")]
        public static partial void UnreadFailed(ILogger logger, Exception exception, short gameId, string what, long heldBack);
    }
}
