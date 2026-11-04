using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;

namespace Platform.GameHost.Tables;

/// <summary>Something a table is told. Only its actor's loop reads it, one at a time (docs/THIET-KE-P6.md §5.2).</summary>
internal abstract record TableMessage;

/// <summary>
/// A message of the INTERNAL lane: a clock that came due, a binding the socket ended, the host retiring or stopping, an
/// operator's close. Never dropped and never behind a player's frame: one lost is a turn that never ends, a seat that is
/// never absent, a host that never finishes retiring. The lane bounds itself — a table has a few clocks under way, one
/// "detached" a binding, one "retire" and one "stop" a host.
/// </summary>
internal abstract record InternalMessage : TableMessage;

/// <summary>
/// A message of the PLAYERS' lane: whatever a player's frame caused. The lane is bounded, and what does not fit costs the
/// player who sent it — never the table (<see cref="TableMailbox"/>).
/// </summary>
/// <param name="PlayerId">The player whose share of the lane the message is counted against.</param>
internal abstract record PlayerMessage(long PlayerId) : TableMessage
{
    /// <summary>The table does not serve the message: whoever waits for its answer is told so. Nothing waits by default.</summary>
    public virtual void Decline()
    {
    }
}

/// <summary>A deadline of this table came due on the host's clock.</summary>
/// <param name="Deadline">As <see cref="TableClock.Schedule"/> named it: one that is no longer current changes nothing.</param>
internal sealed record ClockDue(long Deadline) : InternalMessage;

/// <summary>
/// The SOCKET ended a binding: it closed, its zone logged out, was kicked, or logged in as somebody else. It names the
/// binding, not the socket: one that arrives late never touches the binding that replaced it. The seat stays.
/// </summary>
internal sealed record BindingDetached(RoomBinding Binding) : InternalMessage;

/// <summary>The host retires: no new round here. A waiting table closes now, a table in play at the end of its result phase.</summary>
internal sealed record Retire : InternalMessage;

/// <summary>The retiring host's limit has come: a round still running is voided (reason 2) and the table closes.</summary>
internal sealed record RetireLimit : InternalMessage;

/// <summary>
/// The host serves again after it retired (its slot was switched back to: docs/THIET-KE-P6.md §4.4, step 3): a table not
/// already closing plays on, and takes seats again. What has closed stays closed.
/// </summary>
internal sealed record Unretire : InternalMessage;

/// <summary>The host stops: a round still running is voided (reason 4) and the table closes.</summary>
internal sealed record Stop : InternalMessage;

/// <summary>An operator asked for the table to be closed: a round still running is voided (reason 5).</summary>
internal sealed record CloseRequested : InternalMessage;

/// <summary>
/// The card bots' director lets a waiting table no person sits at deal its machines ONE round, staged for a person
/// (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E). Answered true when granted.
/// </summary>
internal sealed record StageRound(TableAsk<bool> Reply) : InternalMessage;

/// <summary>A machine of a staged round, near its end, asks the table to hold the round's clock for a person (part E). Answered true when held.</summary>
internal sealed record HoldRound(int Place, long PlayerId, TableAsk<bool> Reply) : InternalMessage;

/// <summary>
/// The admin's live view asks the round in play for its record so far (<see cref="IRecordedRound"/>, docs/THIET-KE-ADMIN-GAME-BAI.md
/// §7): answered with it, or null when no round plays or the round writes none.
/// </summary>
internal sealed record ReadRecord(TableAsk<TableLiveRecord?> Reply) : InternalMessage;

/// <summary>A round in play and its record so far, as a table answers <see cref="ReadRecord"/>: for the host's live writer alone.</summary>
internal sealed record TableLiveRecord(long RoundId, RoundRecord Record);

/// <summary>A place kept for a join while its seat row is written. Nobody sees it and it is never dealt in.</summary>
internal sealed record Reservation(long Id, int Seat);

/// <summary>A join asks for a place. Answered at once, without waiting for anything: a reservation, or none (no room, closing).</summary>
/// <param name="Kept">How long the place is kept: a join's own time (<see cref="TablePolicy.Reservation"/>) when null; a booking's (cmd 315) otherwise.</param>
internal sealed record Reserve(long ForPlayer, TableAsk<Reservation> Reply, TimeSpan? Kept = null) : PlayerMessage(ForPlayer)
{
    public override void Decline() => Reply.Decline();
}

/// <summary>The seat row of a reservation is written: the seat becomes real and <paramref name="Watch"/> its socket's line.</summary>
/// <param name="SeatRowId">The row the join opened (<see cref="Platform.Infrastructure.Tables.Seating.Seated"/>): THIS sitting. The seat keeps it to its end.</param>
/// <param name="Balances">The player's balances as the join read them: what the seat shows, never what money is decided on.</param>
internal sealed record Confirm(long ReservationId, long SeatRowId, Session Session, PlayerBalances Balances, ISeatWatch Watch, TableAsk<RoomJoin.Joined> Reply)
    : PlayerMessage(Session.PlayerId)
{
    public override void Decline() => Reply.Decline();
}

/// <summary>A join gave its reservation up: the row was not written.</summary>
internal sealed record Release(long ForPlayer, long ReservationId) : PlayerMessage(ForPlayer);

/// <summary>A player with a seat here comes back on a new socket.</summary>
internal sealed record Rejoin(Session Session, ISeatWatch Watch, TableAsk<RoomJoin.Joined> Reply) : PlayerMessage(Session.PlayerId)
{
    public override void Decline() => Reply.Decline();
}

/// <summary>A LeaveRoom.</summary>
/// <param name="Binding">The binding of the socket that sent it, or null.</param>
internal sealed record Leave(Session Session, RoomBinding? Binding, TableAsk<LeaveAnswer> Reply) : PlayerMessage(Session.PlayerId)
{
    public override void Decline() => Reply.Decline();
}

/// <summary>What a table says to a LeaveRoom.</summary>
/// <param name="Left">False: the seat is dealt in to a round that is running, and stays.</param>
internal readonly record struct LeaveAnswer(bool Left);

/// <summary>A room command of a bound socket. Fire and forget: what it causes comes through the binding's watch.</summary>
internal sealed record RoomCommandReceived(RoomBinding Binding, long Command, JsonObject Body) : PlayerMessage(Binding.PlayerId);

/// <summary>A player's balances changed somewhere (the cluster bus): only what the seat shows follows. Lost, it is lost.</summary>
internal sealed record BalanceSeen(PlayerBalances Balances) : PlayerMessage(Balances.PlayerId);

/// <summary>What an asker learnt.</summary>
/// <param name="Answered">The table answered: <paramref name="Answer"/> is its answer.</param>
/// <param name="GaveUp">The asker's patience ran out (or it was cancelled) before the table took the ask up. False with <paramref name="Answered"/> false: the table DECLINED.</param>
internal readonly record struct Asked<T>(bool Answered, bool GaveUp, T? Answer);

/// <summary>
/// A question a socket's work loop asks a table and waits for, with a deadline. Either the table takes it up
/// (<see cref="TryClaim"/>) and answers within the same turn, or the asker gives up first — exactly one of the two, so a
/// table never seats, binds or frees anything for somebody who has already been told "busy".
/// </summary>
internal sealed class TableAsk<T>
{
    private const int Open = 0;
    private const int Claimed = 1;
    private const int GivenUp = 2;

    private readonly TaskCompletionSource<Asked<T>> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _state;

    /// <summary>The table, before it changes anything for the ask: false when the asker gave up — nothing is done then.</summary>
    public bool TryClaim() => Interlocked.CompareExchange(ref _state, Claimed, Open) == Open;

    /// <summary>The table's answer.</summary>
    public void Answer(T answer) => _answer.TrySetResult(new Asked<T>(Answered: true, GaveUp: false, answer));

    /// <summary>The table does not serve the ask: it is closed, has no room, or failed on it.</summary>
    public void Decline() => _answer.TrySetResult(default);

    /// <summary>
    /// The asker: what the table said, or "gave up" once <paramref name="patience"/> is over (or the asker is cancelled)
    /// and the table has not taken the ask up. An ask the table HAS taken up is waited for: its answer is on its way.
    /// </summary>
    public async Task<Asked<T>> WithinAsync(TimeSpan patience, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            return await _answer.Task.WaitAsync(patience, time, cancellationToken);
        }
        catch (Exception gaveUp) when (gaveUp is TimeoutException or OperationCanceledException)
        {
            return Interlocked.CompareExchange(ref _state, GivenUp, Open) == Open
                ? new Asked<T>(Answered: false, GaveUp: true, default)
                : await _answer.Task;
        }
    }
}
