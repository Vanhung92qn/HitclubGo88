using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// A minigame zone watching Tài Xỉu, from its 1005 to the end of its session (<see cref="IZoneWatch"/>): what the narrator
/// tells it waits here, by version, until the socket's work loop takes it in its turn. A zone that fell behind — more than
/// <see cref="MaxWaitingFrames"/> frames waiting, a turn that could not be queued, or a close or a new round that waited
/// longer for its turn than it may be told late (<see cref="TaiXiuNarrator.ToldLateAfter"/>) — gets a fresh snapshot in
/// their place, never a close (docs/THIET-KE-P5.md §4.9).
/// </summary>
/// <remarks>
/// Versions are the narrator's: a snapshot read at version V shows everything told up to V, so what waits up to V is
/// dropped when it is shown — except a frame no snapshot shows (the void notice), kept and sent after it.
/// </remarks>
internal sealed class TaiXiuWatcher : IZoneWatch, IPacedWake
{
    /// <summary>
    /// Frames a zone may have waiting for its turn; with more, it is behind and takes a snapshot in their place. An eighth of
    /// the socket's send queue (<see cref="SocketConnection.SendQueueCapacity"/>, 256): a turn — the snapshot, these and
    /// the notices kept — can never fill that queue by itself, so a zone that only waited is never closed "too slow" for
    /// the narrator's own backlog (review P5.6, N-5: the bound was 32 NARRATIONS, and 18 of them of 15 chat lines each
    /// were 270 frames in one enqueue). At the most the narrator tells — the totals once and four chat lines a second —
    /// it is six seconds of narration.
    /// </summary>
    public const int MaxWaitingFrames = 32;

    private readonly TaiXiuNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The zone starts stale: its first turn, or its 1005's answer, is a snapshot.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _disposed;

    // Whether a turn of the work loop is on its way for the zone: none; queued — its work item is in the socket's queue;
    // paced — it waits on the narrator's wake pump for one (a narration that can wait, P-1).
    private const int NoTurn = 0;
    private const int TurnQueued = 1;
    private const int TurnPaced = 2;

    private int _queued;

    /// <summary>The deadline of frames that are as true later as now.</summary>
    private const long Never = long.MaxValue;

    // 1 while a retry of its snapshot waits out its pause (TaiXiuNarrator.RetrySnapshot).
    private int _retrying;

    // What the zone is owed a snapshot READ BY KEY for, until one was produced for it: nothing; its own 1005
    // (AnswerOwnAsync, OwnUnanswered); or an answer the server owes it in a 1005's place (AnswerByKeyAsync).
    private const int NothingOwed = 0;
    private const int OwnRequest = 1;
    private const int ServersAnswer = 2;

    private int _owedByKey;

    // Set when a TURN of the zone carried such a snapshot: the refunded rounds whose notice had gone out on the zone's
    // socket with it, or before it. The socket queues a turn's frames itself, and says so (Queued): the narrator is
    // told then — of these notices only: one handed to the zone after that turn has gone out with no answer yet.
    private long[]? _answeredWith;

    // Under _gate: the round (its id) whose close this zone was told — it took the close's frames, or was sent a
    // snapshot that shows the round closed.
    private long _closeTold;

    // Under _gate: the round (its id) whose close this zone WATCHED: the narrator offered it the close's frames, or
    // marked it stale for that close. A watcher made after a close was told was never offered it.
    private long _closeOffered;

    // Under _gate: the refunded rounds (their sessions) whose notice this zone was handed — as the refund happened
    // (it then waits here, kept, for the zone's next take) or in a snapshot's frames — and those its socket had been
    // sent before this watcher was made. Those of the narrator's memory at the most (TaiXiuNarrator.RefundNoticeOwed):
    // a handful.
    private List<long>? _noticed;

    // The refunded rounds whose notice went out on the zone's SOCKET, through this watcher or one it replaced: the
    // socket's memory, not this watcher's (TaiXiuNarrator.Watch). A 1005 of the same socket makes a new watcher; what
    // that socket was sent is not sent it again.
    private readonly SocketNotices _went;

    public TaiXiuWatcher(TaiXiuNarrator narrator, IZoneWatches zone, long playerId, SocketNotices went)
    {
        _narrator = narrator;
        _zone = zone;
        _went = went;
        PlayerId = playerId;
        Codec = zone.PushCodec;
        if (went.ToArray() is { Length: > 0 } sent)
        {
            _noticed = [.. sent];
        }
    }

    /// <summary>The narrator's game's plugin (<see cref="TaiXiuNarrator.Plugin"/>): a zone watches each game of the family under its own.</summary>
    public string Plugin => _narrator.Plugin;

    public long PlayerId { get; }

    /// <summary>The frame type the zone logged in with: everything narrated to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>
    /// The narrator: <paramref name="frames"/> told at <paramref name="version"/>, waiting for the zone's turn — dropped when a
    /// snapshot already shows them, unless <paramref name="kept"/>. The turn is queued at once, or, when the frames can wait
    /// (<paramref name="paced"/>: the totals, a chat line in a large room), when the narrator's wake pump reaches the zone.
    /// Frames that tell a moment — a close, a new round — are not sent once the turn comes after <paramref name="staleAfter"/>,
    /// an instant of the narrator's monotonic clock: the zone gets a snapshot instead. <paramref name="closeOf"/> is the
    /// round whose close the frames tell, 0 for any other.
    /// </summary>
    public void Offer(long version, Outgoing[] frames, bool kept = false, bool paced = false, long? staleAfter = null, long closeOf = 0)
    {
        lock (_gate)
        {
            if (_disposed || (version <= _shown && !kept))
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            if (WaitingFrames() + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind("overflow");
            }

            if (closeOf != 0)
            {
                _closeOffered = closeOf;
            }

            // Even stale: a snapshot read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, kept, staleAfter ?? Never, closeOf));
        }

        if (paced)
        {
            Pace(version);
        }
        else
        {
            Queue();
        }
    }

    /// <summary>
    /// The narrator, as a round is refunded under its eyes: the notice of refunded round <paramref name="sid"/> is handed
    /// to this zone — once: nothing when the zone was handed it already — and waits here, kept through any snapshot,
    /// for the zone's next take. Handed and queued in ONE step: between two, a take could count a notice as gone out
    /// that was not in it (review of the narrator's second batch, N2R-2).
    /// </summary>
    public void OfferNotice(long version, long sid, Outgoing[] frames)
    {
        lock (_gate)
        {
            if (_disposed || (_noticed is { } noticed && noticed.Contains(sid)))
            {
                return;
            }

            (_noticed ??= []).Add(sid);
            _offered = Math.Max(_offered, version);
            if (WaitingFrames() + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind("overflow");
            }

            _waiting.Add(new Narration(version, frames, Kept: true, Never, CloseOf: 0, NoticeOf: sid));
        }

        Queue();
    }

    /// <summary>
    /// The wake pump: the zone's paced turn has come. Nothing when the zone was woken meanwhile (a narration that could not
    /// wait), took its turn, or left.
    /// </summary>
    public void WakePaced()
    {
        if (Interlocked.CompareExchange(ref _queued, TurnQueued, TurnPaced) == TurnPaced)
        {
            Wake();
        }
    }

    /// <summary>
    /// The narrator: what the zone was told no longer adds up to what is shown — its next turn is a snapshot.
    /// <paramref name="closeOf"/> is the round whose close that snapshot tells the zone in place of frames, 0 for any other.
    /// </summary>
    public void Stale(long version, long closeOf = 0)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            if (closeOf != 0)
            {
                _closeOffered = closeOf;
            }

            FallBehind();
        }

        Queue();
    }

    /// <summary>
    /// The narrator, as a snapshot read at <paramref name="version"/> is about to be sent: what waits up to it is dropped,
    /// and the zone is no longer stale — unless it went stale after that snapshot was read.
    /// </summary>
    public void Shown(long version)
    {
        lock (_gate)
        {
            _shown = Math.Max(_shown, version);
            if (version >= _staleAt)
            {
                _stale = false;
            }

            _waiting.RemoveAll(narration => !narration.Kept && narration.Version <= _shown);
        }
    }

    public async ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken) =>
        (await TakeAsync(turn: true, Codec, cancellationToken)).Frames;

    /// <summary>
    /// Work loop, the client's cmd 1005 (<see cref="TaiXiuSubscribeCommand"/>), on the watcher just made for it: the zone
    /// is answered with a snapshot read by key, in <paramref name="codec"/> — the frame type the request came in — and
    /// with what waits here already: a refund told while that snapshot was read is a notice in this very answer. Empty
    /// when there is nothing to show yet or the read failed: the zone stays owed its answer, and a later turn of it
    /// carries it — read by key then too (review P5.6 round 2, NC-1; the narrator's second batch, N2C-2).
    /// </summary>
    public ValueTask<ZoneAnswer> AnswerOwnAsync(WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        Volatile.Write(ref _owedByKey, OwnRequest);
        return AnswerAsync(codec, cancellationToken);
    }

    /// <summary>
    /// Work loop, from a command: the zone is answered NOW with the game as it stands, its player's position read by
    /// key — an answer the SERVER owes it in a 1005's place: a bet learnt after its round, which gets no frame 1000
    /// (<see cref="TaiXiuBetCommand"/>; review P5.6 round 3, M3-2). Through THIS watcher, not a new one in its place:
    /// what the zone was told is remembered — its close: the bettor's own 1004 goes first when it never had it, and
    /// never a second time — what is kept follows the snapshot in the same answer (a refund's notice; round 4, M4-4),
    /// and what else waited is replaced by the snapshot. Empty when the snapshot could not be read: it is tried again
    /// as any snapshot is, still by key.
    /// </summary>
    public ValueTask<ZoneAnswer> AnswerByKeyAsync(CancellationToken cancellationToken)
    {
        // Whatever it was owed before: a snapshot read by key answers its own 1005 too, if that one still had none.
        Volatile.Write(ref _owedByKey, ServersAnswer);
        return AnswerAsync(Codec, cancellationToken);
    }

    private ValueTask<ZoneAnswer> AnswerAsync(WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                FallBehind();
            }
        }

        return TakeAsync(turn: false, codec, cancellationToken);
    }

    /// <param name="turn">
    /// The socket's own turn for the zone (it queues what is returned); false for an answer a command queues itself, and
    /// says so to the narrator itself (<see cref="TaiXiuSubscribeCommand.Hand"/>).
    /// </param>
    /// <param name="codec">The frame type of a snapshot, when one is taken: what waits is in the zone's own.</param>
    private async ValueTask<ZoneAnswer> TakeAsync(bool turn, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        if (turn)
        {
            // Before anything is taken: what is told from now on queues another turn.
            Volatile.Write(ref _queued, NoTurn);
        }

        var late = false;
        lock (_gate)
        {
            if (_disposed)
            {
                return ZoneAnswer.Nothing;
            }

            if (!_stale)
            {
                if (!WaitedTooLong())
                {
                    return new ZoneAnswer(TakeWaiting(), []);
                }

                // A close or a new round that waited more than a second for this turn — the zone's work loop was busy:
                // sent now, its frames would be told as late as if the narrator had seen it late (review P5.6, N-3).
                FallBehind();
                late = true;
            }
        }

        if (late)
        {
            _narrator.FellBehind("late");
        }

        // As its own 1005 asked, while that one is still unanswered — or as the server owes it: by key either way, never
        // from what this host remembers.
        var owed = Volatile.Read(ref _owedByKey);
        Outgoing[]? snapshot;
        try
        {
            snapshot = await _narrator.SnapshotAsync(this, codec, asked: owed == OwnRequest, cancellationToken, byKey: owed == ServersAnswer);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale, still owed what it was owed: it tries again after a pause, or at the next narration. Never
            // the socket's fault.
            _narrator.SnapshotFailed(ex);
            _narrator.RetrySnapshot(this);
            return ZoneAnswer.Nothing;
        }

        if (snapshot is null)
        {
            // Nothing to show yet: the narrator's first telling brings the zone its turn, and what it is owed stands.
            return ZoneAnswer.Nothing;
        }

        Outgoing[] after;
        long[] notices = [];
        var again = false;
        lock (_gate)
        {
            if (_stale)
            {
                // Fallen behind again while the snapshot was read — more told than may wait, a retell: what waits no longer
                // follows this snapshot without a gap, and the turn queued since brings a newer one. What is KEPT goes
                // now all the same: a notice is as true after this snapshot as after the next.
                after = TakeKept();
            }
            else if (!WaitedTooLong())
            {
                after = TakeWaiting();
            }
            else
            {
                // Told while the snapshot was read, and the read took too long: a newer snapshot follows.
                FallBehind();
                again = true;
                after = TakeKept();
            }

            if (owed != NothingOwed)
            {
                // The notices that have gone out on this socket once these frames are sent: in them, or in a turn before
                // them. Said HERE, under the lock the frames were taken under — a notice handed a moment later is in
                // the zone's next turn, and no answer's.
                notices = _went.ToArray();
            }
        }

        if (again)
        {
            _narrator.FellBehind("late");
            Queue();
        }

        if (turn && notices.Length > 0)
        {
            Volatile.Write(ref _answeredWith, notices);
        }

        return new ZoneAnswer(after.Length == 0 ? snapshot : [.. snapshot, .. after], notices);
    }

    /// <summary>
    /// Work loop: the socket's send queue took the frames of the zone's last turn. When that turn carried the answer to
    /// a request of the zone's own, its debts end here — the one rule of every such answer, said by the socket for the
    /// turn it queues itself as <see cref="TaiXiuSubscribeCommand.Hand"/> says it for the answer a command queues.
    /// </summary>
    public void Queued()
    {
        if (Volatile.Read(ref _answeredWith) is not null && Interlocked.Exchange(ref _answeredWith, null) is { } answered)
        {
            _narrator.NoticesAnswered(PlayerId, answered);
        }
    }

    /// <summary>
    /// The zone's own 1005 got no snapshot read by key: the request was over its budget and only made the zone watch (one
    /// whose read failed, or that came before there was anything to show, is marked by <see cref="AnswerOwnAsync"/>
    /// itself). Until one has answered it, every turn of the zone asks as that 1005 did — a snapshot from what this
    /// host remembers of the round would lack a bet another host took, and the client then hides the player's bet for the
    /// rest of the betting time (review P5.6 round 2, NC-1). Nothing is served from memory meanwhile: no game for a second
    /// is better than a game that shows a bettor no bet.
    /// </summary>
    public void OwnUnanswered() => Volatile.Write(ref _owedByKey, OwnRequest);

    /// <summary>
    /// The narrator, as a snapshot it read by key for the zone is about to be sent: the zone is owed none any longer —
    /// neither for its own 1005 nor in a 1000's place.
    /// </summary>
    public void OwnAnswered() => Volatile.Write(ref _owedByKey, NothingOwed);

    /// <summary>Whether the zone was told the close of round <paramref name="roundId"/> — by its frames, or by a snapshot.</summary>
    public bool ToldClose(long roundId)
    {
        lock (_gate)
        {
            return _closeTold == roundId;
        }
    }

    /// <summary>The narrator, as a snapshot that shows round <paramref name="roundId"/> closed is about to be sent.</summary>
    public void CloseShown(long roundId)
    {
        lock (_gate)
        {
            _closeTold = roundId;
        }
    }

    /// <summary>
    /// Whether this zone WATCHED the close of round <paramref name="roundId"/>: the narrator offered it that close — its
    /// frames, or a snapshot in their place. Such a zone is owed its player's own 1004 whoever asks for the snapshot
    /// that tells it the close; a watcher made after the close was told is not (N2C-1).
    /// </summary>
    public bool OfferedClose(long roundId)
    {
        lock (_gate)
        {
            return _closeOffered == roundId;
        }
    }

    /// <summary>
    /// The narrator, about to put the notice of refunded round <paramref name="sid"/> behind a snapshot of this zone: true
    /// the first time, false once the zone was handed it — a zone is told a refund once, however many snapshots it is pushed.
    /// </summary>
    public bool TryNotice(long sid)
    {
        lock (_gate)
        {
            if (_noticed is { } noticed && noticed.Contains(sid))
            {
                return false;
            }

            (_noticed ??= []).Add(sid);
            // In the frames of the snapshot that is about to be returned: out with them.
            _went.Add(sid);
            return true;
        }
    }

    /// <summary>True for the one caller that may start a retry of the zone's snapshot: none waits yet.</summary>
    public bool TryBeginRetry() => Interlocked.Exchange(ref _retrying, 1) == 0;

    /// <summary>The narrator, once a retry's pause is over: the zone has a turn again, which reads its snapshot if it still needs one.</summary>
    public void Retry()
    {
        Volatile.Write(ref _retrying, 0);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        Queue();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _waiting.Clear();
        }

        // A zone that waited its paced turn is not woken for nothing once it left.
        Volatile.Write(ref _queued, NoTurn);
        _narrator.Leave(this);
    }

    /// <summary>
    /// Under _gate: whether a narration that tells a moment — a close, a new round — has waited past the time it may still
    /// be told as it happened. The clock is read only when one waits: the totals and the chat never go stale.
    /// </summary>
    private bool WaitedTooLong()
    {
        long? now = null;
        foreach (var narration in _waiting)
        {
            if (narration.StaleAfter != Never && (now ??= _narrator.Timestamp) > narration.StaleAfter)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Under _gate: the frames of everything that waits.</summary>
    private int WaitingFrames()
    {
        var frames = 0;
        foreach (var narration in _waiting)
        {
            frames += narration.Frames.Length;
        }

        return frames;
    }

    /// <summary>Under _gate: everything told so far is replaced by a snapshot — but what no snapshot shows.</summary>
    private void FallBehind()
    {
        _stale = true;
        _staleAt = Math.Max(_staleAt, _offered);
        _waiting.RemoveAll(narration => !narration.Kept);
    }

    /// <summary>
    /// Under _gate: the frames no snapshot shows — the notices kept — leave with the snapshot that is about to go alone.
    /// What else waits stays for the snapshot after it, and the zone's place among the versions does not move.
    /// </summary>
    private Outgoing[] TakeKept()
    {
        List<Outgoing>? kept = null;
        foreach (var narration in _waiting)
        {
            if (narration.Kept)
            {
                (kept ??= []).AddRange(narration.Frames);
                Went(narration);
            }
        }

        if (kept is null)
        {
            return [];
        }

        _waiting.RemoveAll(narration => narration.Kept);
        return [.. kept];
    }

    /// <summary>
    /// Under _gate. One narration's frames are handed over as they are — the array every zone of the codec was offered,
    /// which nobody writes to (P-1: a turn mostly takes one); several are joined into one of the zone's own.
    /// </summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        _shown = Math.Max(_shown, _waiting[^1].Version);
        var frames = _waiting[0].Frames;
        if (_waiting[0].CloseOf != 0)
        {
            _closeTold = _waiting[0].CloseOf;
        }

        Went(_waiting[0]);
        if (_waiting.Count > 1)
        {
            var length = 0;
            foreach (var narration in _waiting)
            {
                length += narration.Frames.Length;
                if (narration.CloseOf != 0)
                {
                    _closeTold = narration.CloseOf;
                }

                Went(narration);
            }

            frames = new Outgoing[length];
            var next = 0;
            foreach (var narration in _waiting)
            {
                narration.Frames.CopyTo(frames, next);
                next += narration.Frames.Length;
            }
        }

        _waiting.Clear();
        return frames;
    }

    /// <summary>
    /// One turn of the work loop for the zone, now — unless one is queued already. A zone waiting its paced turn is woken
    /// for this one: its turn takes everything that waits, in the order told.
    /// </summary>
    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, TurnQueued) != TurnQueued)
        {
            Wake();
        }
    }

    /// <summary>One turn when the wake pump's pace allows, unless one is queued or waited for already.</summary>
    private void Pace(long version)
    {
        if (Interlocked.CompareExchange(ref _queued, TurnPaced, NoTurn) == NoTurn)
        {
            _narrator.WakeLater(this, version);
        }
    }

    /// <summary>The zone's turn goes into its socket's work queue. Missed — the queue is full — the zone falls behind.</summary>
    private void Wake()
    {
        if (!_zone.Waiting(this))
        {
            Volatile.Write(ref _queued, NoTurn);
            lock (_gate)
            {
                FallBehind();
            }

            _narrator.FellBehind("queue-full");
        }
    }

    /// <summary>A struct, in the zone's list: one is made for every zone at every narration (P-1).</summary>
    /// <param name="StaleAfter">
    /// The instant of the narrator's monotonic clock past which its frames are no longer sent as they are;
    /// <see cref="Never"/> when they never go stale.
    /// </param>
    /// <param name="CloseOf">The round whose close the frames tell (its id); 0 for anything else.</param>
    /// <param name="NoticeOf">The refunded round whose notice the frames are (its session); 0 for anything else.</param>
    private readonly record struct Narration(long Version, Outgoing[] Frames, bool Kept, long StaleAfter, long CloseOf, long NoticeOf = 0);

    /// <summary>Under _gate: <paramref name="narration"/> leaves for the socket — a notice among it has gone out.</summary>
    private void Went(Narration narration)
    {
        if (narration.NoticeOf != 0)
        {
            _went.Add(narration.NoticeOf);
        }
    }
}

/// <summary>
/// The refunded rounds (their sessions) whose notice went out on one socket's minigame zone, to one player: kept by the
/// narrator for as long as the socket lives (<see cref="TaiXiuNarrator.Watch"/>), through every watcher its 1005s make.
/// </summary>
internal sealed class SocketNotices(long playerId)
{
    private readonly Lock _gate = new();
    private List<long>? _sids;

    /// <summary>The player the socket's zone was logged in as when these went out.</summary>
    public long PlayerId { get; } = playerId;

    public void Add(long sid)
    {
        lock (_gate)
        {
            if (_sids is not { } sids || !sids.Contains(sid))
            {
                (_sids ??= []).Add(sid);
            }
        }
    }

    public long[] ToArray()
    {
        lock (_gate)
        {
            return _sids is { } sids ? [.. sids] : [];
        }
    }
}

/// <summary>
/// What one take of a zone's watcher hands its socket: the frames, and — when they carry the answer to a request of the
/// zone's own, or one the server owes it — the refunded rounds whose notice has gone out to the zone once these frames
/// are sent: in them, or in a turn before them. Those debts end when the send queue takes the frames, and no other's
/// (<see cref="TaiXiuNarrator.NoticesAnswered"/>).
/// </summary>
internal readonly record struct ZoneAnswer(Outgoing[] Frames, long[] Notices)
{
    /// <summary>Nothing to send.</summary>
    public static readonly ZoneAnswer Nothing = new([], []);
}
