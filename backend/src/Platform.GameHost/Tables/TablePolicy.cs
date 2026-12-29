using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The numbers of the frame's core that the REAL client decided: each was a question the design put to a probe of the
/// client (docs/THIET-KE-P6.md §9, probes S1–S10), and each is here with what the probe measured and what the lead ruled
/// on it (docs/soat/p6/phep-thu-client.md §5–§6; rulings of 2026-10-10). A number changes here and nowhere else.
/// </summary>
/// <remarks>
/// What the probes settled that is an ORDER of frames rather than a number is written at the place that sends them: the
/// owner's change (S1, <c>TableActor.TellOwnerChanged</c>), a viewer's snapshots (S3, <c>TableActor.TellViewers</c>), a
/// "ready" said while a round is on (S3, <c>TableActor.OnReadyAsync</c>), a seat taken away with ONE leave frame after its
/// binding is over (S4 / S8, <c>TableActor.RemoveSeat</c>), a room frame from a socket that is not bound (S10,
/// <c>TableRooms.IsSeatedAt</c>).
/// </remarks>
internal sealed record TablePolicy
{
    /// <summary>The values in force.</summary>
    public static TablePolicy Default { get; } = new();

    /// <summary>
    /// The quiet after the snapshot that answers a JoinRoom: every frame told to THAT binding in it is held, then sent in
    /// order — the leave frame of a seat taken away included (a leave frame that reaches a page still at the table list
    /// throws the player out to the main lobby with no words: probe S8-b2). A page that came through the table list drops
    /// what reaches it while it fades over to the table: probe S2 measured frames sent in the first 0.27–0.31 s after the
    /// snapshot dropped (0.37–0.39 s on a page at 16 frames a second) and the table drawn after 0.33–0.46 s. 600 ms (the
    /// lead, C4). A seat whose turn begins in its quiet gets the rest of the quiet on top of its clock: the machine never
    /// moves while the page's bar still runs.
    /// </summary>
    public TimeSpan SnapshotQuiet { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// How fresh the last PING (frame type 7) of a seat's socket must be for the seat to count as "somebody is behind
    /// it": 12 s — two of the client's 5 s pings and 2 s (probe S2: a visible tab pings every 5.02–5.05 s, a hidden one
    /// never; the lead, C5). A ping, not any frame: a hidden tab with "auto ready" on still answers every snapshot with
    /// a "ready".
    /// </summary>
    /// <remarks>
    /// APPLIED BY THE TABLE, on the one number its watch gives it (<see cref="ISeatWatch.SinceLastPing"/>;
    /// <c>TableActor.IsAlive</c>): a "ready" is taken only from such a seat, only such a seat is dealt in — asked before
    /// each hold attempt and again when the hold is known applied —, only such an owner starts, and the ownership goes
    /// to such a seat when there is one (docs/THIET-KE-P6.md §5.10). The gateway only reports the number: it never ends,
    /// cancels or closes a binding for being silent (the lead's ruling: a socket left open and unbound drops its
    /// player's moves without telling it). A seat that stays silent is REMOVED by the idle policy (step P6.4b).
    /// </remarks>
    public TimeSpan AliveWithin { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>
    /// How often a WAITING table looks at its seats by itself, when nothing else is due sooner: a seat falls silent
    /// without telling anybody (no frame, no message), so a table that only acted on what reaches it would never learn of
    /// it. As long as <see cref="AliveWithin"/>: a seat is found silent between 12 s and 24 s after its last ping.
    /// </summary>
    public TimeSpan PolicyTick { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>
    /// A seat at a waiting table that LOST ITS SOCKET keeps its place this long, for the player to come back; then it is
    /// removed (the owner's answer 6: 30 s). In a round a seat is never removed: the machine plays for it to the end.
    /// </summary>
    public TimeSpan AbsentSeatKept { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A seat at a waiting table found SILENT — its socket bound, no ping within <see cref="AliveWithin"/>: a hidden tab
    /// — keeps its place this long from the moment the table found it so, whoever else is at the table (the lead's
    /// ruling, 2026-10-10). The same 30 s as <see cref="AbsentSeatKept"/> today, and a number of its own: the owner may
    /// move one without the other.
    /// </summary>
    public TimeSpan SilentSeatKept { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A seat somebody is behind, at a waiting table, that has not said "ready" for this long while somebody else waits
    /// for it, is removed (the owner's answer 6: 60 s). Never the owner: an owner starts.
    /// </summary>
    public TimeSpan NotReadyKept { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// An owner that could start — somebody else is ready and there — and has not for this long gives the table to the
    /// next seat somebody is behind (the owner's answer 6: 15 s). Counted from the later of "somebody became ready" and
    /// the owner's last start; not counted while the frame itself would refuse the start.
    /// </summary>
    public TimeSpan OwnerIdle { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// A seat at a waiting table of the table stack with fewer chips than the least dealt keeps its place this long from the
    /// moment the table found it so — its page opens the top-up by itself — and then leaves (docs/THIET-KE-LIENG.md M4:
    /// 30 s; docs/THIET-KE-VI-BAN.md §8 K3).
    /// </summary>
    public TimeSpan ShortSeatKept { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>A table at which ONE seat has sat alone for this long is closed (the owner's answer 6: 15 minutes).</summary>
    public TimeSpan AloneKept { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long the card bots' director's permit lets the machines of a table no person sits at be dealt ONE round staged
    /// for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E): time for their "ready" and the start — or a countdown.
    /// </summary>
    public TimeSpan StagePermit { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The most a staged round's clock is held for a person (the owner 2026-10-29: 30 minutes): then the turn is played as
    /// any turn whose clock ran out, and the machines play the round out.
    /// </summary>
    public TimeSpan StagedHold { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Of the joins into a pool that has a held table with a place free, the share sent there — in percent (the owner
    /// 2026-10-29: about 30%, the rest to a table where the bots wait).
    /// </summary>
    public int HeldJoinPercent { get; init; } = 30;

    /// <summary>A player's "Báo quây" is RECORDED once in this long; every one is answered (docs/THIET-KE-P6.md §5.13).</summary>
    public TimeSpan ReportEvery { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The most characters of a chat line: what the client's input box takes (docs/THIET-KE-P6.md §5.13).</summary>
    public int ChatMostCharacters { get; init; } = 150;

    /// <summary>How many of its last chat lines a table keeps, to show the pages drawn after them (<see cref="Platform.Protocol.Tables.TableSnapshot.Chat"/>).</summary>
    public int ChatKept { get; init; } = 30;

    /// <summary>
    /// The pause before the registry writer sends again a statement the database did not answer: the first, and the most
    /// it grows to (doubling, spread by <see cref="Realtime.RetryJitter"/>).
    /// </summary>
    public TimeSpan RegistryRetryFirst { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <inheritdoc cref="RegistryRetryFirst"/>
    public TimeSpan RegistryRetryMost { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The pause before a look that has no answer yet is asked again (<see cref="IRegistryWrites.SeatMayExist"/>): the first, and the most it grows to.</summary>
    public TimeSpan LookAgainFirst { get; init; } = TimeSpan.FromSeconds(1);

    /// <inheritdoc cref="LookAgainFirst"/>
    public TimeSpan LookAgainMost { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long ONE attempt of a seat's INSERT may still commit after it was answered "unknown": until then "the player
    /// has no open row at that table" is not an answer to a look. The STORE's number, read from the store
    /// (<see cref="CardTableStore.SeatAttempt"/>: the runtime role's statement timeout and a margin) — never a copy.
    /// </summary>
    public TimeSpan SeatInsertMayCommitFor { get; init; } = CardTableStore.SeatAttempt;

    /// <summary>How long a place stays reserved for a join that is writing its seat row (docs/THIET-KE-P6.md §5.8).</summary>
    public TimeSpan Reservation { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the popup of a booking stands (cmd 315 <c>tfb</c>; docs/HOP-DONG-LIENG.md §2.3) — the page closes it by
    /// itself then (AloneBookRoomView.ts:96-102). The place is kept <see cref="BookingGrace"/> longer: the JoinRoom of a
    /// tap in its last moment still finds it.
    /// </summary>
    public TimeSpan Booking { get; init; } = TimeSpan.FromSeconds(15);

    /// <inheritdoc cref="Booking"/>
    public TimeSpan BookingGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a join or a leave waits for its table's answer (docs/THIET-KE-P6.md §5.9): then the socket is told "busy", or closed.</summary>
    public TimeSpan AskPatience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The pause before a hold, a settlement or a void whose outcome is not known is sent again, unchanged: the first, and
    /// the most it grows to (doubling). Spread by <see cref="Realtime.RetryJitter"/>: 5,000 tables that stalled together
    /// on a database restart do not come back together.
    /// </summary>
    public TimeSpan MoneyRetryFirst { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <inheritdoc cref="MoneyRetryFirst"/>
    public TimeSpan MoneyRetryMost { get; init; } = TimeSpan.FromSeconds(3);
}
