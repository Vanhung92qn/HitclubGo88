using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno's jackpots JP6 and JP8 in the host (docs/THIET-KE-KENO.md §4.15; model A version 2 — LAB ONLY), as Roulette's: whether they run
/// (<see cref="JackpotSwitch"/> for the GAME, 415: its switch on and public sign-up explicitly closed; off, the game shows no meter and its close decides
/// no ask), what the virtual table showed bought by a round's close (<see cref="ShownToTheClose"/>, the driver's), and what the narrator and the REST
/// read: the two meters, a round's pop with its winners, the history. It pops nothing itself: an operator asks (the admin page, the worker's jackpot-pop),
/// the round's close decides, in the database. What the narrator reads is a display beside the round and never holds it up: each read within
/// <see cref="ReadBudget"/>, and past it, or failed, the round is told without it — the meters as last shown, no pop — the failure logged at most once a
/// window. A real player's share is paid by the settlement, never here: the frames tell what the ledger already holds.
/// </summary>
internal sealed partial class KenoJackpot
{
    /// <summary>The longest the narrator waits for the pools, or for a round's pop: past it the round is told without them.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly short _gameId;
    private readonly JackpotStore _store;
    private readonly KenoHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly KenoVirtualTable _table;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public KenoJackpot(
        short gameId,
        bool asked,
        (bool On, string? Off) state,
        JackpotStore store,
        KenoHistoryStore history,
        DatabaseWork database,
        KenoVirtualTable table,
        TimeProvider time,
        ILogger<KenoJackpot> logger)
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

    /// <summary>The game's jackpots run: two meters shown, its rounds' closes deciding asks.</summary>
    public bool On { get; }

    /// <summary>
    /// What the virtual table showed bought in round <paramref name="roundId"/> by its close (<see cref="KenoVirtualTable.ShownToTheClose"/>) — or nothing
    /// when the table is off or has not begun the round: the players' tickets alone.
    /// </summary>
    public KenoJackpotClose ShownToTheClose(long roundId) => _table.Enabled ? _table.ShownToTheClose(roundId) : KenoJackpotClose.Nothing;

    /// <summary>
    /// The two meters as they stand — or, when they could not be read within <see cref="ReadBudget"/>, <paramref name="lastShown"/>, the ones the narrator
    /// last told; null when the jackpots are off.
    /// </summary>
    public async Task<KenoJackpotMeters?> MetersAsync(KenoJackpotMeters? lastShown, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return null;
        }

        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            return Meters(await _database.BackgroundAsync(token => _store.ReadPoolsAsync(KenoJackpots.PoolsOf(_gameId), token), bounded.Token)) ?? lastShown;
        }
        catch (Exception ex) when (Unread(ex, "meters", cancellationToken))
        {
            return lastShown;
        }
    }

    /// <summary>
    /// What phase 4 of settled round <paramref name="roundId"/> tells of the jackpots, null while they do not run: the meters after the round, and its pop
    /// with every winner. Not read within <see cref="ReadBudget"/>: the meters as last shown and no pop — the pop is in the history.
    /// </summary>
    public async Task<KenoJackpotShown?> FinishedAsync(long roundId, KenoJackpotMeters? lastShown, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return null;
        }

        try
        {
            using var budget = new CancellationTokenSource(ReadBudget, _time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            var popped = await _database.BackgroundAsync(token => _history.ReadRoundJackpotAsync(roundId, token), bounded.Token);
            var meters = Meters(await _database.BackgroundAsync(token => _store.ReadPoolsAsync(KenoJackpots.PoolsOf(_gameId), token), bounded.Token)) ?? lastShown;
            return new KenoJackpotShown(meters, popped is null ? null : PopOf(popped));
        }
        catch (Exception ex) when (Unread(ex, "pop", cancellationToken))
        {
            return new KenoJackpotShown(lastShown, null);
        }
    }

    /// <summary>
    /// A page of the game's pops, newest first, each with its largest shares (<see cref="KenoWire.JackpotWinnersShown"/>), and how many there are: none
    /// while the jackpots are off.
    /// </summary>
    public async Task<(IReadOnlyList<KenoJackpotHistoryRow> Rows, long Count)> HistoryAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return ([], 0);
        }

        var (pops, count) = await _database.BackgroundAsync(
            token => _history.ReadJackpotHistoryAsync(skip, limit, KenoWire.JackpotWinnersShown, token), cancellationToken);
        return ([.. pops
            .Where(pop => pop.Balls is { Count: 10 })
            .Select(pop => new KenoJackpotHistoryRow(
                pop.DecidedAt.ToUnixTimeMilliseconds(),
                pop.Gn,
                pop.Amount,
                (int)pop.Tier,
                pop.Balls!,
                [.. pop.Winners.Where(winner => winner.Numbers is { Count: > 0 })
                    .Select(winner => new KenoJackpotHistoryWinner(winner.PlayerId, winner.DisplayName, winner.Won, winner.Numbers!))]))], count);
    }

    /// <summary>A round's pop as the frames tell it: every winner on the notice in share order (the first <see cref="KenoWire.JackpotWinnersShown"/>), and each real player's own.</summary>
    public static KenoJackpotPop PopOf(KenoJackpotRecord popped)
    {
        ArgumentNullException.ThrowIfNull(popped);
        var winners = popped.Winners
            .Select(winner => (winner.Wallet, Frame: new KenoJackpotWinner(winner.PlayerId, winner.DisplayName, KenoRoom.AvatarOf(winner.PlayerId), winner.Won, winner.Numbers ?? [])))
            .ToList();
        return new KenoJackpotPop(
            (int)popped.Tier,
            [.. winners.Take(KenoWire.JackpotWinnersShown).Select(winner => winner.Frame)],
            winners.Where(winner => winner.Wallet).ToDictionary(winner => winner.Frame.PlayerId, winner => winner.Frame));
    }

    // The two meters, or null when a pool is not there.
    private KenoJackpotMeters? Meters(IReadOnlyList<JackpotPool> pools)
    {
        var six = pools.FirstOrDefault(pool => pool.GameId == KenoJackpots.PoolOf(_gameId, global::Games.Keno.JackpotTier.Six));
        var eight = pools.FirstOrDefault(pool => pool.GameId == KenoJackpots.PoolOf(_gameId, global::Games.Keno.JackpotTier.Eight));
        return six is null || eight is null ? null : new KenoJackpotMeters(six.Amount, eight.Amount);
    }

    // A narrator's read that failed or took past ReadBudget: logged at most once a window, and the round goes on without it. The host stopping is no
    // such failure: it ends the narration as before.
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno {GameId}'s jackpots JP6 and JP8 are ON — LAB ONLY: two numbers beside the game, popped only by an operator's ask, laid on a ticket of its tier at the close, shared to every ticket of the tier the balls hold — real players paid by the house through the ledger (docs/THIET-KE-HU.md model A version 2); public sign-up is closed")]
        public static partial void On(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno {GameId}'s jackpots are OFF although their switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno {GameId}'s jackpot {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
        public static partial void Unread(ILogger logger, short gameId, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno {GameId}'s jackpot {What} could not be read, the round told without it ({HeldBack} more held back)")]
        public static partial void UnreadFailed(ILogger logger, Exception exception, short gameId, string what, long heldBack);
    }
}
