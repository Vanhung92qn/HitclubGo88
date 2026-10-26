using System.Text.Json.Nodes;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The tables of a host as a socket's work loop reaches them (<see cref="ITableRooms"/>; docs/THIET-KE-P6.md §5.8, §5.9,
/// §5.12). It runs ON the socket's work loop, which may wait — for the database, for a table's answer — as a LogIn does;
/// a table never waits for any of it.
/// </summary>
/// <remarks>
/// <para>A seat is ADDED database first: the join asks a table for a reservation (answered at once), writes the seat's
/// row, and only then has the table make the seat real. Every answer of the registry that is not "seated" gives the
/// reservation back; a place the database calls taken sends the join on to the next table; a row that may exist
/// without a seat is handed to the registry writer to LOOK for (<see cref="IRegistryWrites.SeatMayExist"/>).</para>
/// <para>A join that names a pool is refused with words — its page is at the table list, which shows them. A join that
/// names a table's own id is accepted or its socket is closed, never refused: its page may be AT the table, where the
/// answer is not read and a refusal leaves the table blank for good (docs/HOP-DONG-TIEN-LEN.md §3.1). A leave is answered
/// "left", refused with the one sentence the client knows, or its socket is closed.</para>
/// </remarks>
/// <param name="slotIsReady">
/// Whether another table server's slot holds its tables and answers sockets now (held, swept, a fresh heartbeat): what a
/// seat row on another slot is sent back to. The host's cache of the slots answers it (step P6.6).
/// </param>
internal sealed class TableRooms(
    TableDirectory directory,
    ISeatRegistry registry,
    IRegistryWrites writes,
    Func<int, bool> slotIsReady,
    TimeProvider time,
    TablePolicy policy,
    TableMetrics metrics,
    ILogger logger) : ITableRooms
{
    /// <summary>
    /// How many tables one join may find closed under it, or with its place still held by a row in the database, before it
    /// says "busy". A table that the joins coming with it filled is not counted: the join goes on to the next table, or a
    /// new one (§5.8) — players re-tapping together after a restart are no limit.
    /// </summary>
    public const int MostTablesMissed = 3;

    // The opening each pool has under way that still has a place for a join, under the lock of the look and of the start
    // of an opening: a join that finds no table with a place takes a place in that opening rather than opening a table of
    // its own (§5.8). A join that finds all its places taken starts the next opening.
    private readonly Lock _openingLock = new();
    private readonly Dictionary<PoolKey, Opening> _opening = [];

    public async ValueTask<TableLastRoom?> LastRoomAsync(PlayerStanding standing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(standing);
        if (standing.Seat is not { } row)
        {
            return null;
        }

        if (row.Slot != directory.Host.Slot)
        {
            return slotIsReady(row.Slot) ? new TableLastRoom(row.Key.TableId, row.Slot, row.GameId) : null;
        }

        switch (directory.HeldAs(row))
        {
            case RowHeld.NotOurs:
                // This slot, another epoch: the row is left alone, and the login is answered as one without a table
                // HERE. An older epoch's table is gone with its host (the sweep ends its rows); a newer epoch's is at
                // the host that replaced this one — which sends nobody anywhere: it is about to learn it is fenced.
                return null;
            case RowHeld.No:
                // A row of THIS host's epoch that no memory holds is garbage — a removal still on its way to the
                // database, a death between the row and its confirmation. It is ended here, in the asking socket's own
                // turn, and the player is answered as one without a seat whatever the database says: nobody stays
                // shut out for longer than one ask.
                await registry.EndSeatAsync(row.Id, cancellationToken);
                return null;
            default:
                // A seat its player left in mid-round is kept for its round's money alone: the row is no garbage, and
                // the login is not sent back to it.
                return directory.Find(row.Key.TableId)?.Glance.IsLeaving(row.Id) == true ? null : new TableLastRoom(row.Key.TableId, row.Slot, row.GameId);
        }
    }

    public async ValueTask<RoomJoin> JoinAsync(RoomJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var join = request.RoomId >= TableWire.FirstPoolNumber
            ? await JoinPoolAsync(request, cancellationToken)
            : await JoinBackAsync(request, cancellationToken);
        metrics.Join(join switch { RoomJoin.Joined => "joined", RoomJoin.Refused => "refused", _ => "closed" });
        return join;
    }

    public async ValueTask<RoomLeave> LeaveAsync(RoomLeaveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (directory.Find(request.Binding?.TableId ?? request.RoomId) is not { } table)
        {
            // No such table here: nothing to leave. The page goes back to the table list.
            return RoomLeave.Left;
        }

        var ask = new TableAsk<LeaveAnswer>();
        switch (table.TryPost(new Leave(request.Session, request.Binding, ask)))
        {
            case Delivery.Closed:
                return RoomLeave.Left;
            case Delivery.Full:
                return RoomLeave.Close;
            default:
                break;
        }

        var asked = await ask.WithinAsync(policy.AskPatience, time, cancellationToken);
        if (!asked.Answered)
        {
            // The table did not answer in time, or failed on it. Never a refusal in other words: any other text makes
            // the client leave a table at which it still has a seat.
            return RoomLeave.Close;
        }

        return asked.Answer.Left ? RoomLeave.Left : RoomLeave.RefusedWhilePlaying;
    }

    public void Command(RoomBinding binding, long command, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(body);
        directory.Find(binding.TableId)?.TryPost(new RoomCommandReceived(binding, command, body));
    }

    /// <remarks>
    /// A room frame from a socket that is NOT bound, of a player who has a seat at that table: the gateway closes that
    /// socket (1012), its page reconnects, is sent back and takes the seat over — the tab in use is the tab that plays
    /// (probe S10: step by step as expected, and no tug-of-war while nobody taps). Two cases are dropped and counted
    /// instead, by the gateway (the lead, C15 / C17): a socket the table has JUST unbound — its seat is gone, so this
    /// answers false for it — and a socket whose own JoinRoom for the seat still waits in the table's lane.
    /// </remarks>
    public bool IsSeatedAt(long playerId, long tableId) => directory.Find(tableId)?.Glance.Holds(playerId) == true;

    public void Detached(RoomBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        directory.Find(binding.TableId)?.Post(new BindingDetached(binding));
    }

    /// <summary>A join back by a table's own id: accepted for a player whose seat is in memory, and otherwise the socket is closed.</summary>
    private async ValueTask<RoomJoin> JoinBackAsync(RoomJoinRequest request, CancellationToken cancellationToken)
    {
        if (directory.Find(request.RoomId) is not { } table)
        {
            return new RoomJoin.Close();
        }

        var ask = new TableAsk<RoomJoin.Joined>();
        if (table.TryPost(new Rejoin(request.Session, request.Watch, ask)) != Delivery.Taken)
        {
            return new RoomJoin.Close();
        }

        var asked = await ask.WithinAsync(policy.AskPatience, time, cancellationToken);
        return asked is { Answered: true, Answer: { } joined } ? joined : new RoomJoin.Close();
    }

    /// <summary>A join into a pool: matched to a table, a place reserved, the seat's row written, the seat confirmed — or refused with words.</summary>
    private async ValueTask<RoomJoin> JoinPoolAsync(RoomJoinRequest request, CancellationToken cancellationToken)
    {
        if (!PoolNumber.TryDecode(request.RoomId, out var number)
            || directory.Game(number.GameId) is not { } game
            || number.StakeIndex >= game.Rules.Stakes.Length
            || !game.Rules.TableSizes.Contains(number.Seats))
        {
            return new RoomJoin.Refused(TableWords.StakeNotOpen);
        }

        if (!directory.TakesSeats)
        {
            return new RoomJoin.Refused(TableWords.Busy);
        }

        var player = request.Session.PlayerId;
        var stake = game.Rules.Stakes[number.StakeIndex];
        if (await registry.ReadStandingAsync(player, cancellationToken) is not StoreAnswer<PlayerStanding>.Done { Value: var standing })
        {
            return new RoomJoin.Refused(TableWords.Busy);
        }

        if (standing.Seat is { } row)
        {
            if (IsHeld(row) || await registry.EndSeatAsync(row.Id, cancellationToken) is not StoreAnswer<bool>.Done)
            {
                // A seat somebody really holds — here, on another slot, or under another epoch of this one (not this
                // host's to end) — or a garbage row that could not be ended just now.
                return new RoomJoin.Refused(TableWords.SeatedElsewhere);
            }

            // The garbage row is ended — at a table of the table stack, with its chips cashed out: what the player stands
            // on is read again, not judged on the stack it had (review rs-vb1, L8).
            if (await registry.ReadStandingAsync(player, cancellationToken) is not StoreAnswer<PlayerStanding>.Done { Value: var after })
            {
                return new RoomJoin.Refused(TableWords.Busy);
            }

            standing = after;
        }

        // Refused early, on a read: the hold decides money, under its lock (docs/THIET-KE-P6.md §5.6).
        if (standing.TableStack != 0)
        {
            TableLog.StrandedAtJoin(logger, player, standing.TableStack);
            return new RoomJoin.Refused(TableWords.StrandedStack);
        }

        var toSit = game.HoldFor(stake, number.Seats);
        if (standing.Balances.Gold < toSit)
        {
            return new RoomJoin.Refused(TableWords.NeedsAtLeast(toSit, stake));
        }

        var pool = new PoolKey(game.GameId, stake, number.Seats);
        var asked = new HashSet<long>();
        var missed = 0;
        while (missed < MostTablesMissed)
        {
            var table = number.CreateNew ? await NewTableAsync(pool, cancellationToken) : await MatchAsync(pool, asked, cancellationToken);
            if (table is null)
            {
                return new RoomJoin.Refused(TableWords.Busy);
            }

            asked.Add(table.TableId);
            var reserve = new TableAsk<Reservation>();
            var delivery = table.TryPost(new Reserve(player, reserve));
            if (delivery == Delivery.Closed)
            {
                missed++;
                continue;
            }

            if (delivery == Delivery.Full || await reserve.WithinAsync(policy.AskPatience, time, cancellationToken) is not { GaveUp: false } answer)
            {
                // The table is waiting for its hold or its settlement: the one who wants to sit waits, never the round.
                return new RoomJoin.Refused(TableWords.Busy);
            }

            if (answer.Answer is not { } reservation)
            {
                // No place there any more: the joins that came with this one took it — a herd re-tapping together after a
                // restart or a colour switch. No limit: the next table, or a new one, never "busy" for that. (Each table is
                // asked once by a join; every taken place is somebody seated: a herd runs out of joins, not of tables.)
                continue;
            }

            if (await SeatAsync(request, standing, table, reservation, cancellationToken) is { } join)
            {
                return join;
            }

            // That place has an open row in the database though memory calls it free — a removal still on its way
            // there, or a row the writer is still looking for. It is free again soon, and not for this join: the next
            // table (review FC2-1: every join of the pool was matched to that table and read "busy").
            missed++;
        }

        return new RoomJoin.Refused(TableWords.Busy);
    }

    /// <summary>
    /// The table of the pool a join asks next: one with a place — or, when the pool has none, a new one. A join that finds
    /// none while a table is being opened for its pool takes a place in THAT opening, as long as it has one (the opening
    /// hands out its table's places); the join that finds them all taken starts the next opening. So joins of one pool
    /// that come together fill new tables one after another — never one table each — and the joins of one opening share
    /// its answer: the table, or none when it could not be opened (the database is asked once for them, not once a join in
    /// turn behind the others' timeouts). Null: no table can be had now.
    /// </summary>
    private async ValueTask<TableActor?> MatchAsync(PoolKey pool, IReadOnlySet<long> asked, CancellationToken cancellationToken)
    {
        Opening? mine = null;
        Task<TableActor?> opening;
        lock (_openingLock)
        {
            if (directory.Match(pool, asked) is { } table)
            {
                return table;
            }

            if (_opening.TryGetValue(pool, out var theirs) && theirs.Unclaimed > 0)
            {
                theirs.Unclaimed--;
                opening = theirs.Table.Task;
            }
            else
            {
                // None under way, or every place of the one under way is some join's: the next table, while that one opens.
                mine = new Opening(pool.Seats);
                _opening[pool] = mine;
                opening = mine.Table.Task;
            }
        }

        if (mine is null)
        {
            return await opening.WaitAsync(cancellationToken);
        }

        TableActor? opened = null;
        try
        {
            opened = await NewTableAsync(pool, cancellationToken);
            return opened;
        }
        finally
        {
            // The table is in the directory by now: a join that comes after this finds it by matching.
            lock (_openingLock)
            {
                if (_opening.TryGetValue(pool, out var current) && current == mine)
                {
                    _opening.Remove(pool);
                }
            }

            mine.Table.SetResult(opened);
        }
    }

    /// <summary>A new table of the pool: its row opened under this host's claim, the table built and its loop started. Null when none can be opened now.</summary>
    private async ValueTask<TableActor?> NewTableAsync(PoolKey pool, CancellationToken cancellationToken)
    {
        if (!directory.HasRoom || await registry.OpenTableAsync(directory.Host, pool.GameId, pool.Stake, pool.Seats, cancellationToken) is not TableOpening.Opened opened)
        {
            return null;
        }

        if (directory.Open(opened.TableId, pool) is not { } table)
        {
            writes.TableClosed(opened.TableId);
            return null;
        }

        return table;
    }

    /// <summary>A table being opened for a pool: its answer, and how many more joins it has a place for.</summary>
    private sealed class Opening(int places)
    {
        public TaskCompletionSource<TableActor?> Table { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The places no join has taken yet (under the opening lock). The join that opens the table has the first.</summary>
        public int Unclaimed { get; set; } = places - 1;
    }

    /// <summary>The seat's row, database first, then the table's confirmation: "one table per account" and "one player per place" are the database's indexes.</summary>
    /// <returns>The join's answer — or null when the PLACE is taken in the database: the join asks another table.</returns>
    private async ValueTask<RoomJoin?> SeatAsync(RoomJoinRequest request, PlayerStanding standing, TableActor table, Reservation reservation, CancellationToken cancellationToken)
    {
        var player = request.Session.PlayerId;
        var key = new SeatKey(table.TableId, reservation.Seat, player);
        var seating = await registry.SeatAsync(directory.Host, key, cancellationToken);
        if (seating is not Seating.Seated seated)
        {
            // The reservation goes back FIRST: an idle table has taken the release before anybody can look. A table
            // that waits for its round's money takes it only when the ledger has answered — the look waits for it.
            table.TryPost(new Release(player, reservation.Id));
            switch (seating)
            {
                case Seating.Unknown:
                    // The row may exist and nobody knows its id: the writer looks for it — again and again, until it
                    // has an answer — so that nobody is shut out by it, at this place or at any table.
                    writes.SeatMayExist(key);
                    return new RoomJoin.Refused(TableWords.Busy);
                case Seating.PlaceTaken:
                    return null;
                case Seating.SeatedElsewhere:
                    return new RoomJoin.Refused(TableWords.SeatedElsewhere);
                default:
                    return new RoomJoin.Refused(TableWords.Busy);
            }
        }

        var confirm = new TableAsk<RoomJoin.Joined>();
        if (table.TryPost(new Confirm(reservation.Id, seated.SeatRowId, request.Session, standing.Balances, request.Watch, confirm)) == Delivery.Taken
            && await confirm.WithinAsync(policy.AskPatience, time, cancellationToken) is { Answered: true, Answer: { } joined })
        {
            return joined;
        }

        // The reservation ran out, or the table closed, or did not answer in time: the row just written is nobody's seat.
        writes.SeatEnded(seated.SeatRowId);
        return new RoomJoin.Refused(TableWords.Busy);
    }

    /// <summary>
    /// A seat row that is NOT garbage here: its table is open under this host's epoch and a seat there keeps THAT row —
    /// or the player has a place reserved there, whose row is being written — or the row is not this host's to judge
    /// at all (another slot; another epoch of this slot). A sitting is its row: a row of the same player at the same
    /// table that no seat keeps is garbage all the same. The rule is the directory's
    /// (<see cref="TableDirectory.HeldAs"/>): one place, for everybody who may end a row that was found.
    /// </summary>
    private bool IsHeld(SeatRow row) => directory.HeldAs(row) != RowHeld.No;
}
