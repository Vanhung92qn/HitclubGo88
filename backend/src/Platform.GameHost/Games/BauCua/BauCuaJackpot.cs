using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.BauCua;
using Platform.Protocol.Jackpot;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// A Bầu Cua version's jackpot in the host (docs/THIET-KE-HU.md, "Bầu Cua theo Mô hình A" — LAB ONLY): whether it runs
/// (<see cref="JackpotSwitch"/>: its switch on and public sign-up explicitly closed; off, the version shows no meter and its
/// close decides no ask), what the virtual table showed staked by a round's close (<see cref="ShownToTheClose"/>, the
/// driver's), and what the narrators read: the pool's meter, a round's pop, the history. It pops nothing itself: an
/// operator asks (the worker's jackpot-pop), the round's close decides, in the database. What the narrators read is a display
/// beside the round and never holds the round up (lead 2026-10-22): each read within <see cref="ReadBudget"/>, and past it, or
/// failed, the round is told without it — the meter as last shown, no pop — the failure logged at most once a window.
/// </summary>
internal sealed partial class BauCuaJackpot
{
    /// <summary>The longest a narrator waits for the pool, or for a round's pop: past it the round is told without them.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly short _gameId;
    private readonly JackpotStore _store;
    private readonly DatabaseWork _database;
    private readonly BauCuaVirtualTable _table;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _unread;

    public BauCuaJackpot(
        short gameId,
        bool asked,
        (bool On, string? Off) state,
        JackpotStore store,
        DatabaseWork database,
        BauCuaVirtualTable table,
        TimeProvider time,
        ILogger<BauCuaJackpot> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _gameId = gameId;
        _store = store;
        _database = database;
        _table = table;
        _time = time;
        _logger = logger;
        _unread = new LogThrottle(time, LogWindow);
        On = state.On;
        if (asked && !state.On)
        {
            // Asked for, refused: its switch is on, and sign-up is not explicitly closed.
            Log.Refused(logger, gameId, state.Off ?? "it may not run");
        }
    }

    /// <summary>The version's jackpot runs: a meter shown, its rounds' closes deciding asks.</summary>
    public bool On { get; }

    /// <summary>
    /// What the virtual table showed staked in round <paramref name="roundId"/> by its close — exactly what it shows, the
    /// frames still to come counted as it will count them (<see cref="BauCuaVirtualTable.ShownToTheClose"/>) — or nothing when
    /// the table is off: nobody but the players on any gate. 🔴 Null when the table is on and has not begun the round: a pop shared
    /// then would give the players the guests' part of real coins; the round closes plainly and decides no ask instead.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId) => _table.Enabled ? _table.ShownToTheClose(roundId) : JackpotClose.Nothing;

    /// <summary>
    /// The pool as it stands — or, when it could not be read within <see cref="ReadBudget"/>, <paramref name="lastShown"/>, the
    /// meter the narrator last told; null when the version's jackpot is off or it has no pool.
    /// </summary>
    public async Task<long?> PotAsync(long? lastShown, CancellationToken cancellationToken)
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
            return lastShown;
        }
    }

    /// <summary>
    /// Round <paramref name="roundId"/>'s pop, if it popped and the jackpot runs: the pool after it (its seed, or more if the
    /// next round already added) and its winners, the largest share first — what the narrators tell after the payment. Not
    /// read within <see cref="ReadBudget"/>: none — the round is told without it; the pool is right at the next round's meter.
    /// </summary>
    public async Task<(long PotAfter, IReadOnlyList<JackpotWinnerShown> Winners)?> PoppedAsync(long roundId, CancellationToken cancellationToken)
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
            if (popped is null)
            {
                return null;
            }

            var shares = await _database.BackgroundAsync(token => _store.ReadSharesAsync(popped.Id, int.MaxValue, token), bounded.Token);
            var pool = await _database.BackgroundAsync(token => _store.ReadPoolAsync(_gameId, token), bounded.Token);
            return (pool?.Amount ?? 0, [.. shares.Select(share => new JackpotWinnerShown(share.PlayerId, share.Won))]);
        }
        catch (Exception ex) when (Unread(ex, "pop", cancellationToken))
        {
            return null;
        }
    }

    /// <summary>A page of the version's pops, newest first, each with its largest shares: none while the jackpot is off.</summary>
    public async Task<(IReadOnlyList<BauCuaJackpotPopShown> Pops, long Count)> HistoryAsync(int limit, int skip, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return ([], 0);
        }

        var (items, count) = await _database.BackgroundAsync(token => _store.ReadHistoryAsync(_gameId, limit, skip, token), cancellationToken);
        return ([.. items.Select(item => new BauCuaJackpotPopShown(
            item.Pop.DecidedAt ?? item.Pop.AskedAt,
            item.Pop.Amount ?? 0,
            item.Pop.Results ?? [],
            [.. item.Winners.Select(winner => new BauCuaJackpotWinnerShown(winner.DisplayName, winner.Won, winner.Stake))]))], count);
    }

    /// <summary>
    /// The version's newest pops as they were decided — each with its round, its gate, its amount and time — and their largest
    /// shares (FourReels' 1415, docs/cong/go88/HOP-DONG-BAU-CUA.md §10): none while the jackpot is off.
    /// </summary>
    public async Task<IReadOnlyList<(JackpotPop Pop, IReadOnlyList<JackpotShare> Winners)>> PopsAsync(int limit, CancellationToken cancellationToken)
    {
        if (!On)
        {
            return [];
        }

        var (items, _) = await _database.BackgroundAsync(token => _store.ReadHistoryAsync(_gameId, limit, 0, token), cancellationToken);
        return items;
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
        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua {GameId}'s jackpot is OFF although its switch is on: {Why}")]
        public static partial void Refused(ILogger logger, short gameId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua {GameId}'s jackpot {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
        public static partial void Unread(ILogger logger, short gameId, string what, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua {GameId}'s jackpot {What} could not be read, the round told without it ({HeldBack} more held back)")]
        public static partial void UnreadFailed(ILogger logger, Exception exception, short gameId, string what, long heldBack);
    }
}
