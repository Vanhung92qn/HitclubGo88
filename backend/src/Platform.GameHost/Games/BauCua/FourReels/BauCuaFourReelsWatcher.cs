using System.Net.WebSockets;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// A socket bound to the generation-B Bầu Cua's room, from its join to the end of its binding (<see cref="IZoneWatch"/>; docs/
/// HOP-DONG-PHONG-NHA.md §3): what the narrator tells it waits
/// here, by version, until the socket's work loop takes it in its turn. A socket that fell behind — more than
/// <see cref="MaxWaitingFrames"/> frames waiting, a turn that could not be queued, or a moment (a round's start) that waited past
/// the time it may still be told — gets a fresh room (202) in their place, never a close. It starts that way: its first turn,
/// right behind the join's answer, is the room. Told the room is closed (<see cref="End"/>), it is told nothing more: the page
/// went back to the lobby.
/// </summary>
/// <remarks>
/// Versions are the narrator's: a room read at version V shows everything told up to V, so what waits up to V is dropped when
/// it is shown — except a frame no room shows (a refund's notice, the close), kept and sent after it. The client replaces its soi
/// cầu with every room's (BauCuaController.ts:1530-1536).
/// </remarks>
internal sealed class BauCuaFourReelsWatcher : IZoneWatch
{
    /// <summary>Frames a socket may have waiting; with more it is behind. An eighth of the socket's send queue (256).</summary>
    public const int MaxWaitingFrames = 32;

    /// <summary>The deadline of frames as true later as now.</summary>
    public const long Never = long.MaxValue;

    private readonly BauCuaFourReelsNarrator _narrator;
    private readonly IHouseRoomSocket _socket;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The socket starts stale: its first turn is the room.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _disposed;
    private bool _ended;

    // 1 while a turn of the work loop is queued for the socket.
    private int _queued;

    // 1 while a retry of its room waits out its pause.
    private int _retrying;

    public BauCuaFourReelsWatcher(BauCuaFourReelsNarrator narrator, IHouseRoomSocket socket, long playerId, string displayName, short? avatarId)
    {
        _narrator = narrator;
        _socket = socket;
        PlayerId = playerId;
        DisplayName = displayName;
        AvatarId = avatarId;
        Codec = socket.PushCodec;
    }

    public string Plugin => "baucua-fourreels";

    public long PlayerId { get; }

    /// <summary>The player's display name, as its session has it: what the room lists it by.</summary>
    public string DisplayName { get; }

    /// <summary>The avatar the player chose, as its session has it; null for none.</summary>
    public short? AvatarId { get; }

    /// <summary>The frame type the socket's zone logged in with: everything narrated to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>
    /// The narrator: <paramref name="frames"/> told at <paramref name="version"/> wait for the socket's turn — dropped once a
    /// room shows them, unless <paramref name="kept"/>. Frames that tell a moment are not sent once the turn comes after
    /// <paramref name="staleAfter"/>, an instant of the narrator's monotonic clock: the socket gets a room instead.
    /// </summary>
    public void Offer(long version, Outgoing[] frames, bool kept = false, long staleAfter = Never)
    {
        lock (_gate)
        {
            if (_disposed || _ended || (version <= _shown && !kept))
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            if (WaitingFrames() + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind("overflow");
            }

            // Even stale: a room read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, kept, staleAfter));
        }

        Queue();
    }

    /// <summary>The narrator: what the socket was told no longer adds up to the game — its next turn is a room.</summary>
    public void Stale(long version)
    {
        lock (_gate)
        {
            if (_disposed || _ended)
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            FallBehind();
        }

        Queue();
    }

    /// <summary>
    /// The narrator, as a room read at <paramref name="version"/> is about to go out: what waits up to it is dropped, and the
    /// socket is no longer stale — unless it went stale after that room was read.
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

    /// <summary>The game, as the join that made it returns: the socket's first turn, which takes the room.</summary>
    public void Start() => Queue();

    /// <summary>
    /// The narrator, once <paramref name="closing"/> — the room closed (<c>[4, true, 2, …]</c>) — is offered: the page goes back
    /// to the lobby on it, so nothing is told after it, and no room is read again. What waits goes first, the close last.
    /// </summary>
    public void End(long version, Outgoing[] closing)
    {
        lock (_gate)
        {
            if (_disposed || _ended)
            {
                return;
            }

            _waiting.Add(new Narration(version, closing, Kept: true, Never));
            _ended = true;
        }

        Queue();
    }

    public async ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: what is told from now on queues another turn.
        Volatile.Write(ref _queued, 0);
        var late = false;
        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            if (_ended)
            {
                // Told the close: what waits goes, a room never.
                return _stale ? TakeKept() : TakeWaiting();
            }

            if (!_stale)
            {
                if (!WaitedTooLong())
                {
                    return TakeWaiting();
                }

                // A moment that waited past its time for this turn — the socket's work loop was busy: sent now, it would be
                // told as late as if the narrator had seen it late.
                FallBehind();
                late = true;
            }
        }

        if (late)
        {
            _narrator.FellBehind("late");
        }

        Outgoing[] room;
        try
        {
            room = await _narrator.RoomAsync(this, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale: it tries again after a pause, or at the next narration. Never the socket's fault.
            _narrator.RoomFailed(ex);
            _narrator.RetryRoom(this);
            return [];
        }

        Outgoing[] after;
        var again = false;
        lock (_gate)
        {
            if (_stale)
            {
                // Fallen behind again while the room was read: what waits no longer follows it without a gap, and the turn
                // queued since brings a newer one. What is KEPT goes now all the same.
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

        return after.Length == 0 ? room : [.. room, .. after];
    }

    public void Queued()
    {
    }

    /// <summary>True for the one caller that may start a retry of the socket's room: none waits yet.</summary>
    public bool TryBeginRetry() => Interlocked.Exchange(ref _retrying, 1) == 0;

    /// <summary>The narrator, once a retry's pause is over: the socket has a turn again, which reads its room if it still needs one.</summary>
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

    /// <summary>The binding ended (its socket closed, left, logged out, or bound elsewhere): the watcher tells nothing more.</summary>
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

    /// <summary>Under _gate: everything told so far is replaced by a room — but what no room shows.</summary>
    private void FallBehind()
    {
        _stale = true;
        _staleAt = Math.Max(_staleAt, _offered);
        _waiting.RemoveAll(narration => !narration.Kept);
    }

    /// <summary>Under _gate: the frames no room shows leave with the room that is about to go alone.</summary>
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
    /// every socket of the codec was offered, which nobody writes to; several are joined into one of the socket's own.
    /// </summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        _shown = Math.Max(_shown, _waiting[^1].Version);
        var frames = _waiting.Count == 1 ? _waiting[0].Frames : [.. _waiting.SelectMany(narration => narration.Frames)];
        _waiting.Clear();
        return frames;
    }

    /// <summary>One turn of the work loop for the socket, now — unless one is queued already.</summary>
    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_socket.Waiting(this))
        {
            // The socket's queue is full, or it is closing: the socket falls behind, never a close for it.
            Volatile.Write(ref _queued, 0);
            lock (_gate)
            {
                FallBehind();
            }

            _narrator.FellBehind("queue-full");
        }
    }

    /// <param name="StaleAfter">The instant of the narrator's monotonic clock past which the frames are not sent as they are.</param>
    private readonly record struct Narration(long Version, Outgoing[] Frames, bool Kept, long StaleAfter);
}
