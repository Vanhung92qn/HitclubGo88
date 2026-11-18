using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// A Dual zone watching Bầu Cua, from its 1950 to its 1951 or the end of its session (<see cref="IZoneWatch"/>; docs/
/// HOP-DONG-DUAL.md §2.5): what the narrator tells it waits here, by version, until the socket's work loop takes it in its
/// turn. As Tài Xỉu's TaiXiuWatcher: a zone that fell behind — more than <see cref="MaxWaitingFrames"/> frames waiting, a
/// turn that could not be queued, or a moment (a new round, a result) that waited past the time it may still be told —
/// gets a fresh table (202) in their place, never a close.
/// </summary>
/// <remarks>
/// Versions are the narrator's: a table read at version V shows everything told up to V, so what waits up to V is dropped
/// when it is shown — except a frame no table shows (a refund's notice), kept and sent after it.
/// </remarks>
internal sealed class BauCuaLocThuWatcher : IZoneWatch
{
    /// <summary>Frames a zone may have waiting; with more it is behind. An eighth of the socket's send queue (256), as Tài Xỉu's.</summary>
    public const int MaxWaitingFrames = 32;

    /// <summary>The deadline of frames as true later as now.</summary>
    public const long Never = long.MaxValue;

    private readonly BauCuaLocThuNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The zone starts stale: its 1950's answer, or its first turn, is a table.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    // 1 while a retry of its table waits out its pause.
    private int _retrying;

    // 0 until the socket's first room: that room alone recalls the table's last chat lines (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    private int _recalled;

    public BauCuaLocThuWatcher(BauCuaLocThuNarrator narrator, IZoneWatches zone, BauCuaLocThuSocket socket, long playerId, string displayName)
    {
        _narrator = narrator;
        _zone = zone;
        Socket = socket;
        PlayerId = playerId;
        DisplayName = displayName;
        Codec = zone.PushCodec;
    }

    public string Plugin => BauCuaLocThuWire.Plugin;

    public long PlayerId { get; }

    /// <summary>The player's display name, as its session has it: the client finds its own entries by it.</summary>
    public string DisplayName { get; }

    /// <summary>What the zone's SOCKET was given of the game, through this watcher or one it replaced.</summary>
    public BauCuaLocThuSocket Socket { get; }

    /// <summary>The frame type the zone logged in with: everything narrated to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>
    /// The narrator: <paramref name="frames"/> told at <paramref name="version"/> wait for the zone's turn — dropped once a
    /// table shows them, unless <paramref name="kept"/>. Frames that tell a moment are not sent once the turn comes after
    /// <paramref name="staleAfter"/>, an instant of the narrator's monotonic clock: the zone gets a table instead.
    /// <paramref name="resultOf"/> is the round (its number) whose result the frames show, 0 for any other.
    /// </summary>
    public void Offer(long version, Outgoing[] frames, bool kept = false, long staleAfter = Never, long resultOf = 0)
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

            // Even stale: a table read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, kept, staleAfter, resultOf));
        }

        Queue();
    }

    /// <summary>The narrator: what the zone was told no longer adds up to the game — its next turn is a table.</summary>
    public void Stale(long version)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            FallBehind();
        }

        Queue();
    }

    /// <summary>
    /// The narrator, as a table read at <paramref name="version"/> is about to go out: what waits up to it is dropped, and
    /// the zone is no longer stale — unless it went stale after that table was read.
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

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken) => TakeAsync(turn: true, Codec, cancellationToken);

    /// <summary>
    /// Work loop, the client's 1950 (<see cref="BauCuaLocThuSubscribeCommand"/>), on the watcher just made for it: a table read
    /// now, in <paramref name="codec"/> — the frame type the request came in — with what waits here already. Empty when
    /// there is nothing to show yet or the read failed: a later turn of the zone brings it.
    /// </summary>
    public ValueTask<Outgoing[]> AnswerAsync(WebSocketMessageType codec, CancellationToken cancellationToken)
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

    public void Queued()
    {
    }

    /// <summary>True for the one caller that may start a retry of the zone's table: none waits yet.</summary>
    public bool TryBeginRetry() => Interlocked.Exchange(ref _retrying, 1) == 0;

    /// <summary>Whether the socket has not had its first room yet: that room recalls the table's last chat lines.</summary>
    public bool Recalls => Volatile.Read(ref _recalled) == 0;

    /// <summary>The socket's first room, once: true the first time — the room recalls the table's last lines — and false after.</summary>
    public bool TakeRecall() => Interlocked.Exchange(ref _recalled, 1) == 0;

    /// <summary>The narrator, once a retry's pause is over: the zone has a turn again, which reads its table if it still needs one.</summary>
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

        _narrator.Leave(this);
    }

    /// <param name="turn">The socket's own turn for the zone (it queues what is returned); false for the 1950's answer.</param>
    /// <param name="codec">The frame type of a table, when one is taken: what waits is in the zone's own.</param>
    private async ValueTask<Outgoing[]> TakeAsync(bool turn, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        if (turn)
        {
            // Before anything is taken: what is told from now on queues another turn.
            Volatile.Write(ref _queued, 0);
        }

        var late = false;
        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            if (!_stale)
            {
                if (!WaitedTooLong())
                {
                    return TakeWaiting();
                }

                // A moment that waited past its time for this turn — the zone's work loop was busy: sent now, it would
                // be told as late as if the narrator had seen it late.
                FallBehind();
                late = true;
            }
        }

        if (late)
        {
            _narrator.FellBehind("late");
        }

        Outgoing[]? table;
        try
        {
            table = await _narrator.TableAsync(this, codec, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale: it tries again after a pause, or at the next narration. Never the socket's fault.
            _narrator.TableFailed(ex);
            _narrator.RetryTable(this);
            return [];
        }

        if (table is null)
        {
            // Nothing to show yet: the narrator's first telling brings the zone its turn.
            return [];
        }

        Outgoing[] after;
        var again = false;
        lock (_gate)
        {
            if (_stale)
            {
                // Fallen behind again while the table was read: what waits no longer follows it without a gap, and the
                // turn queued since brings a newer one. What is KEPT goes now all the same.
                after = TakeKept();
            }
            else if (!WaitedTooLong())
            {
                after = TakeWaiting();
            }
            else
            {
                FallBehind();
                again = true;
                after = TakeKept();
            }
        }

        if (again)
        {
            _narrator.FellBehind("late");
            Queue();
        }

        return after.Length == 0 ? table : [.. table, .. after];
    }

    /// <summary>Under _gate: whether a moment waiting has passed the time it may still be told as it happened.</summary>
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

    /// <summary>Under _gate: everything told so far is replaced by a table — but what no table shows.</summary>
    private void FallBehind()
    {
        _stale = true;
        _staleAt = Math.Max(_staleAt, _offered);
        _waiting.RemoveAll(narration => !narration.Kept);
    }

    /// <summary>Under _gate: the frames no table shows leave with the table that is about to go alone.</summary>
    private Outgoing[] TakeKept()
    {
        List<Outgoing>? kept = null;
        foreach (var narration in _waiting)
        {
            if (narration.Kept)
            {
                (kept ??= []).AddRange(narration.Frames);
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
    /// Under _gate: everything that waits, in the order told. One narration's frames are handed over as they are — the array
    /// every zone of the codec was offered, which nobody writes to; several are joined into one of the zone's own.
    /// </summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        _shown = Math.Max(_shown, _waiting[^1].Version);
        foreach (var narration in _waiting)
        {
            if (narration.ResultOf != 0)
            {
                Socket.Gave(narration.ResultOf);
            }
        }

        Outgoing[] frames;
        if (_waiting.Count == 1)
        {
            frames = _waiting[0].Frames;
        }
        else
        {
            frames = [.. _waiting.SelectMany(narration => narration.Frames)];
        }

        _waiting.Clear();
        return frames;
    }

    /// <summary>One turn of the work loop for the zone, now — unless one is queued already.</summary>
    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_zone.Waiting(this))
        {
            // The socket's queue is full, or it is closing: the zone falls behind, never a close for it.
            Volatile.Write(ref _queued, 0);
            lock (_gate)
            {
                FallBehind();
            }

            _narrator.FellBehind("queue-full");
        }
    }

    /// <param name="StaleAfter">The instant of the narrator's monotonic clock past which the frames are not sent as they are.</param>
    /// <param name="ResultOf">The round (its number) whose result the frames show; 0 for anything else.</param>
    private readonly record struct Narration(long Version, Outgoing[] Frames, bool Kept, long StaleAfter, long ResultOf);
}

/// <summary>
/// What one socket's Dual zone was given of Bầu Cua, through every watcher its 1950s make — kept by the narrator for as long
/// as the socket lives (<see cref="BauCuaLocThuNarrator.Watch"/>): the newest result it was shown. The client appends every result
/// it is given to its soi cầu and never clears it (BauCuaController.ts:1135-1148, 1682): a result goes to a socket once.
/// </summary>
internal sealed class BauCuaLocThuSocket
{
    private long _lastResult;

    /// <summary>The newest round (its number) whose result the socket was given; 0 for none.</summary>
    public long LastResult => Volatile.Read(ref _lastResult);

    /// <summary>The socket was given the result of round <paramref name="gn"/> — and every one before it. Any thread.</summary>
    public void Gave(long gn)
    {
        var seen = Volatile.Read(ref _lastResult);
        while (gn > seen)
        {
            var was = Interlocked.CompareExchange(ref _lastResult, gn, seen);
            if (was == seen)
            {
                return;
            }

            seen = was;
        }
    }
}
