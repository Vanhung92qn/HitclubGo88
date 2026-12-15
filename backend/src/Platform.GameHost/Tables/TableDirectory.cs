using System.Collections.Concurrent;
using System.Collections.Frozen;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>A pool: every table of one game at one stake and one size. What a stake tile of the lobby names.</summary>
internal readonly record struct PoolKey(int GameId, long Stake, int Seats);

/// <summary>A table as anybody may look at it from any thread: its game, its stake, its size and its glance — no card in it.</summary>
internal readonly record struct TableLook(long TableId, int GameId, long Stake, int Places, TableGlance Glance);

/// <summary>What this host's memory holds of a seat row (<see cref="TableDirectory.HeldAs"/>).</summary>
internal enum RowHeld
{
    /// <summary>Nothing: the row is GARBAGE, and whoever found it ends it — by its id.</summary>
    No,

    /// <summary>A seat keeps THAT row's id: it is a sitting.</summary>
    BySeat,

    /// <summary>No seat keeps it, and its player has a place reserved at its table: a row that is being written — or one left by a join whose reservation is not released yet. Not garbage NOW: asked again.</summary>
    ByReservation,

    /// <summary>
    /// NOT THIS HOST'S TO JUDGE: a row of another slot, or of this slot under another epoch. An older epoch's rows are
    /// the sweep's to end (with whatever it owes their players); a newer epoch's are the seats of the host that REPLACED
    /// this one. Left alone, by everybody here.
    /// </summary>
    NotOurs,
}

/// <summary>
/// The tables a host holds: each by its id, and by its pool for matchmaking (docs/THIET-KE-P6.md §5.8). It starts a
/// table's loop when the table is opened and forgets the table when it has closed. Matchmaking lives here, inside the
/// host that holds the tables: the lobby never needs to know which table has room, and no reservation ever crosses two
/// processes.
/// </summary>
/// <remarks>
/// Any thread. What the directory reads of a table is its <see cref="TableGlance"/> — a moment old at the most; the table
/// itself has the last word (a reservation it declines sends the join to the next table).
/// </remarks>
internal sealed class TableDirectory : ITableStaging, IDisposable
{
    /// <summary>The most tables a host holds open unless told otherwise (docs/THIET-KE-P6.md §5.8, <c>Tables:MaxOpen</c>).</summary>
    public const int DefaultMostTables = 6_000;

    private readonly TableServices _services;
    private readonly FrozenDictionary<int, ITableGame> _games;
    private readonly int _mostTables;
    private readonly ConcurrentDictionary<long, Held> _tables = new();
    private readonly Lock _lock = new();
    private readonly Dictionary<PoolKey, List<TableActor>> _pools = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _ended;
    private volatile bool _closedToSeats;
    private volatile bool _fenced;

    // Stopping or disposed: nothing opens the directory to seats again.
    private volatile bool _stopping;

    // What the host has told its tables, the last and strongest of it: a table opened ACROSS the telling hears it too.
    private volatile Func<InternalMessage>? _announced;

    // Tables being opened right now: a stop waits for them too.
    private int _opening;

    /// <param name="host">The claim this host holds: the directory exists once its slot's earlier epochs are swept.</param>
    public TableDirectory(SlotClaim host, IEnumerable<ITableGame> games, TableServices services, int mostTables = DefaultMostTables)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfLessThan(mostTables, 1);
        Host = host;
        _ended = _stop.Token;
        _services = services;
        _games = games.ToFrozenDictionary(game => game.GameId);
        _mostTables = mostTables;
    }

    public SlotClaim Host { get; }

    /// <summary>Tables open in memory now.</summary>
    public int Count => _tables.Count;

    /// <summary>The host holds fewer tables than its limit: a join that finds no table with room may open one.</summary>
    public bool HasRoom => _tables.Count < _mostTables;

    /// <summary>The host takes new seats and new tables: it is neither retiring, nor stopping, nor fenced.</summary>
    public bool TakesSeats => !_closedToSeats;

    /// <summary>A table reported that its host's claim no longer holds the slot. The host must stop (step P6.6 acts on it).</summary>
    public bool Fenced => _fenced;

    /// <summary>A game this host serves tables of, or null.</summary>
    public ITableGame? Game(int gameId) => _games.GetValueOrDefault(gameId);

    /// <summary>
    /// Whether <paramref name="gameId"/>'s switch is open, as the host last read it (<see cref="TableServices.GameIsOpen"/>: its
    /// <see cref="GameSwitchCache"/>, a second or two old; a game never read is closed): what a booking and a new seat are let in on.
    /// </summary>
    public bool GameIsOpen(int gameId) => _services.GameIsOpen(gameId);

    public TableActor? Find(long tableId) => _tables.TryGetValue(tableId, out var held) ? held.Table : null;

    /// <summary>The players seated or with a place kept at the tables open now, as each table's glance says. Any thread.</summary>
    public IEnumerable<long> Players()
    {
        foreach (var held in _tables.Values)
        {
            var glance = held.Table.Glance;
            foreach (var player in glance.Seated.Concat(glance.Reserved))
            {
                yield return player;
            }
        }
    }

    /// <summary>Every table open now, as anybody may look at it: what the card bots' director reads (docs/THIET-KE-BOT-GAME-BAI.md §4.2). Any thread.</summary>
    public IReadOnlyList<TableLook> Look() =>
        [.. _tables.Values.Select(held => new TableLook(held.Table.TableId, held.Table.GameId, held.Table.Stake, held.Table.Places, held.Table.Glance))];

    /// <summary>
    /// THE GARBAGE RULE's one question (docs/THIET-KE-P6.md §5.8), asked of ONE look at the table: a seat row of this
    /// host's slot UNDER THIS HOST'S EPOCH is ended only when NO seat in memory keeps its id AND its player has no place
    /// reserved at its table.
    /// Everybody who may end a row that was FOUND — a login, a tile, a join, and the registry writer told to look
    /// (<see cref="IRegistryWrites.SeatMayExist"/>) — asks here, after it read the row from the database; a row whose id
    /// was HANDED over by the seat that kept it (<see cref="IRegistryWrites.SeatEnded"/>) is ended without asking.
    /// </summary>
    /// <remarks>
    /// A row of ANOTHER epoch of this host's own slot is not this host's to end (the gateway's review, P6.3a): an older
    /// epoch's rows are the sweep's — it ends them together with what it owes their players — and a newer epoch's are
    /// the seats of the host that REPLACED this one; ending one leaves a seat in that host's memory without its row.
    /// Nor is a row of another slot. A row of this epoch at a table this host no longer holds is held by nothing: garbage.
    /// </remarks>
    public RowHeld HeldAs(SeatRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Slot != Host.Slot || row.TableEpoch != Host.Epoch)
        {
            return RowHeld.NotOurs;
        }

        if (Find(row.Key.TableId)?.Glance is not { } glance)
        {
            return RowHeld.No;
        }

        return glance.Keeps(row.Id) ? RowHeld.BySeat : glance.Reserved.Contains(row.Key.PlayerId) ? RowHeld.ByReservation : RowHeld.No;
    }

    /// <summary>
    /// The table of <paramref name="pool"/> a join should ask next, or null when a new one must be opened: a table that
    /// WAITS first, the fullest first (so that tables fill up and start); then a table in play with a free place, where
    /// the newcomer watches until the next round. Never one of <paramref name="tried"/>. Where the pool has a table whose
    /// round is held for a person (<see cref="TableGlance.Held"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E) and another that
    /// waits, about one join in three (<see cref="TablePolicy.HeldJoinPercent"/>) is sent there first — the fullest such table.
    /// A pool has one table as a rule (§4.9): the director's pace, not this draw, makes how often a join finds a round held.
    /// </summary>
    public TableActor? Match(PoolKey pool, IReadOnlySet<long> tried)
    {
        ArgumentNullException.ThrowIfNull(tried);
        lock (_lock)
        {
            if (!_pools.TryGetValue(pool, out var tables))
            {
                return null;
            }

            TableActor? best = null;
            TableActor? held = null;
            (bool InPlay, int Free, long TableId) rank = default;
            (int Free, long TableId) heldRank = default;
            foreach (var table in tables)
            {
                var glance = table.Glance;
                if (!glance.TakesSeats || glance.Free <= 0 || tried.Contains(table.TableId))
                {
                    continue;
                }

                var its = (glance.InPlay, glance.Free, table.TableId);
                if (best is null || its.CompareTo(rank) < 0)
                {
                    (best, rank) = (table, its);
                }

                if (glance.Held && (held is null || (glance.Free, table.TableId).CompareTo(heldRank) < 0))
                {
                    (held, heldRank) = (table, (glance.Free, table.TableId));
                }
            }

            // Drawn only where there is a held table to send the join to: a pool without one asks nothing of the source.
            return held is not null && _services.Random.NextBelow(100) < _services.Policy.HeldJoinPercent ? held : best;
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> StageAsync(long tableId, CancellationToken cancellationToken) =>
        AskAsync(tableId, reply => new StageRound(reply), cancellationToken);

    /// <inheritdoc/>
    public ValueTask<bool> HoldAsync(long tableId, int place, long playerId, CancellationToken cancellationToken) =>
        AskAsync(tableId, reply => new HoldRound(place, playerId, reply), cancellationToken);

    /// <inheritdoc/>
    public bool IsHeld(long tableId) => Find(tableId)?.Glance.Held == true;

    /// <inheritdoc/>
    public bool IsPermitted(long tableId) => Find(tableId)?.Glance.StagePermit == true;

    /// <summary>
    /// The round in play at one of these tables, with its record so far, for the host's live writer (docs/THIET-KE-ADMIN-GAME-BAI.md
    /// §7): null when the table is not here, plays no round, failed on it, or did not take the question up in time.
    /// </summary>
    public async ValueTask<TableLiveRecord?> RecordAsync(long tableId, CancellationToken cancellationToken)
    {
        if (Find(tableId) is not { } table)
        {
            return null;
        }

        var reply = new TableAsk<TableLiveRecord?>();
        if (!table.Post(new ReadRecord(reply)))
        {
            return null;
        }

        var asked = await reply.WithinAsync(_services.Policy.AskPatience, _services.Time, cancellationToken);
        return asked is { Answered: true } ? asked.Answer : null;
    }

    // A question for one table's own lane, answered in its turn: false when the table is not here, is gone, said no, or did
    // not take the question up within the policy's patience.
    private async ValueTask<bool> AskAsync(long tableId, Func<TableAsk<bool>, InternalMessage> question, CancellationToken cancellationToken)
    {
        if (Find(tableId) is not { } table)
        {
            return false;
        }

        var reply = new TableAsk<bool>();
        if (!table.Post(question(reply)))
        {
            return false;
        }

        var asked = await reply.WithinAsync(_services.Policy.AskPatience, _services.Time, cancellationToken);
        return asked is { Answered: true, Answer: true };
    }

    /// <summary>
    /// A table whose row was just opened under this host's claim: built, its loop started. Null when the host no longer
    /// takes tables — the caller hands the row to the registry writer to close.
    /// </summary>
    public TableActor? Open(long tableId, PoolKey pool)
    {
        Interlocked.Increment(ref _opening);
        try
        {
            return Admit(tableId, pool);
        }
        finally
        {
            Interlocked.Decrement(ref _opening);
        }
    }

    private TableActor? Admit(long tableId, PoolKey pool)
    {
        if (_closedToSeats || Game(pool.GameId) is not { } game)
        {
            return null;
        }

        var table = new TableActor(new TableIdentity(tableId, game, pool.Stake, pool.Seats, Host), _services, Closed);
        lock (_lock)
        {
            if (!_pools.TryGetValue(pool, out var tables))
            {
                _pools[pool] = tables = [];
            }

            tables.Add(table);
        }

        // The table is IN the directory before its loop takes its first step: a loop that ends at once (the host ended
        // meanwhile) finds itself there to remove, and never leaves a dead table behind for a join to be matched to.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tables[tableId] = new Held(table, pool, RunAsync(table, start.Task));
        start.SetResult();

        // The host tells its tables by going through the directory. A table that came in after such a telling had passed
        // — this one was let in before it, and registered after — is told now: no table plays on a retiring host unheard,
        // and a stop never waits for a loop nobody told to stop. (Told twice does no harm.)
        if (_announced is { } announced)
        {
            table.Post(announced());
        }

        return table;
    }

    /// <summary>The host retires: no new seat, no new table; every table is told (a waiting one closes now).</summary>
    public void Retire()
    {
        _closedToSeats = true;
        Announce(() => new Retire());
    }

    /// <summary>
    /// The host serves again after it retired — its slot was switched back to: seats and tables are taken again, and every
    /// table not already closing plays on. A directory that stops, or found its host fenced, stays closed.
    /// </summary>
    public void Unretire()
    {
        if (_stopping || _fenced)
        {
            return;
        }

        // Not remembered for the tables opened from now on, as a retirement is: they have nothing to undo — and a message
        // in the lane of a table that has no seat yet gives it a turn, at whose end an empty table closes.
        _announced = null;
        _closedToSeats = false;
        foreach (var held in _tables.Values)
        {
            held.Table.Post(new Unretire());
        }
    }

    /// <summary>The retiring host's limit has come: every round still running is voided, every table closes.</summary>
    public void RetireLimit()
    {
        _closedToSeats = true;
        Announce(() => new RetireLimit());
    }

    /// <summary>An operator asked for one table to be closed. False when this host does not hold it.</summary>
    public bool RequestClose(long tableId) => Find(tableId)?.Post(new CloseRequested()) == true;

    /// <summary>
    /// The host stops: every table is told to close — a round still running is voided first — and this returns once every
    /// table's loop has ended. A caller that cannot wait that long disposes the directory: the loops then end where they
    /// are, and what they left is the next start-up's sweep.
    /// </summary>
    public async Task StopAsync()
    {
        _stopping = true;
        _closedToSeats = true;
        Announce(() => new Stop());

        // Every loop — one that is registered while the others are being told, or just after, included: until no table
        // is left and none is being opened.
        //
        // THE OPENINGS ARE READ FIRST, the tables second (review FC2-3). An opening that will still register a table
        // read "the host takes seats" before this stop said otherwise, so it was counted in _opening before this loop
        // began, and it leaves that count only AFTER its table is registered. "No opening", read first, therefore means
        // every such table is in the directory (or has closed and gone) by the time the tables are read. Read the
        // other way round, a table registered between the two reads was missed, and the stop returned while that
        // table's loop still ran.
        while (true)
        {
            var opening = Volatile.Read(ref _opening) > 0;
            var loops = _tables.Values.Select(held => held.Loop).ToList();
            if (loops.Count > 0)
            {
                await Task.WhenAll(loops);
            }
            else if (opening)
            {
                await Task.Yield();
            }
            else
            {
                return;
            }
        }
    }

    /// <summary>The host ends NOW: every loop stops where it is.</summary>
    public void Dispose()
    {
        _stopping = true;
        _closedToSeats = true;
        _stop.Cancel();
        _stop.Dispose();
    }

    /// <summary>Tells every table the host holds — and remembers it for a table that is being opened right now.</summary>
    private void Announce(Func<InternalMessage> message)
    {
        _announced = message;
        foreach (var held in _tables.Values)
        {
            held.Table.Post(message());
        }
    }

    private async Task RunAsync(TableActor table, Task registered)
    {
        try
        {
            await registered;
            await table.RunAsync(_ended);
        }
        catch (Exception fault)
        {
            // The loop itself died: something threw where no handler was left — which nothing a table calls is allowed to
            // do (a watch and the registry's hand-over never throw; what a table counts and writes while it closes
            // cannot: review FM2-2). Nothing will ever take a turn at this table again, so what it kept is handed to the
            // registry writer HERE, before anything is counted or written: the rows of its seats as it last published
            // them, then its own. A round it left is then "playing" under a CLOSED row — where the resolver of rounds in
            // doubt looks — and is ended after its grace, without a restart of this host.
            foreach (var row in table.Glance.Rows)
            {
                _services.Registry.SeatEnded(row);
            }

            _services.Registry.TableClosed(table.TableId);
            try
            {
                _services.Metrics.ActorFault();
                TableLog.LoopDied(_services.Logger, table.TableId, TableLog.Describe(fault));
            }
            catch (Exception)
            {
                // What counts and writes threw too: the hand-over above is done, and this loop's task still ends well.
            }
        }
        finally
        {
            Forget(table);
        }
    }

    private void Closed(TableActor table, bool fenced)
    {
        if (fenced)
        {
            _fenced = true;
            _closedToSeats = true;
        }

        Forget(table);
    }

    private void Forget(TableActor table)
    {
        if (!_tables.TryRemove(table.TableId, out var held))
        {
            return;
        }

        lock (_lock)
        {
            if (_pools.TryGetValue(held.Pool, out var tables) && tables.Remove(table) && tables.Count == 0)
            {
                _pools.Remove(held.Pool);
            }
        }
    }

    private sealed record Held(TableActor Table, PoolKey Pool, Task Loop);
}
