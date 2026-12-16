using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Protocol.Aviator.Classic;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// A minigame zone watching Aviator Classic, from its 100000 to its 100001 or the end of its session (<see cref="IZoneWatch"/>;
/// docs/cong/go88/HOP-DONG-AVIATOR.md §2): Sun Phung's watcher (<c>AviatorSunPhungWatcher</c>) for this version's narrator. What the narrator
/// tells it waits here, by version, until the socket's work loop takes it in ONE turn: however much is told, at most one turn of the zone
/// waits in the socket's queue, so a hand's cash-out never queues behind the sky (docs/THIET-KE-AVIATOR.md §8.4). A zone that fell behind
/// gets a fresh snapshot (100000) in place of what waits, never a close.
/// </summary>
/// <remarks>Versions are the narrator's: a snapshot read at version V shows everything told up to V, so what waits up to V is dropped when it is shown, except a frame no snapshot shows (an automatic cash-out's, a share's, a refund's), kept and sent after the first snapshot read once it was told: never after an older one.</remarks>
internal sealed class AviatorClassicWatcher : IZoneWatch
{
    /// <summary>Frames a zone may have waiting; with more it is behind.</summary>
    public const int MaxWaitingFrames = 32;

    private readonly AviatorClassicNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The zone starts stale: its 100000's answer, or its first turn, is a snapshot.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    // 1 while a retry of its snapshot waits out its pause.
    private int _retrying;

    public AviatorClassicWatcher(AviatorClassicNarrator narrator, IZoneWatches zone, long playerId, string displayName)
    {
        _narrator = narrator;
        _zone = zone;
        PlayerId = playerId;
        DisplayName = displayName;
        Codec = zone.PushCodec;
    }

    public string Plugin => AviatorClassicWire.Plugin;

    public long PlayerId { get; }

    public string DisplayName { get; }

    /// <summary>The frame type the zone logged in with: everything narrated to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>The narrator: <paramref name="frames"/> told at <paramref name="version"/> wait for the zone's turn; dropped once a snapshot shows them, unless <paramref name="kept"/>.</summary>
    public void Offer(long version, Outgoing[] frames, bool kept = false)
    {
        lock (_gate)
        {
            if (_disposed || (version <= _shown && !kept))
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            if (_waiting.Sum(narration => narration.Frames.Length) + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind("overflow");
            }

            // Even stale: a snapshot read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, kept));
        }

        Queue();
    }

    /// <summary>
    /// The narrator: what the zone was told no longer adds up to the game; its next turn is a snapshot, then
    /// <paramref name="after"/>, frames no snapshot shows, kept through it. One step under the gate: told as an Offer then a
    /// Stale, a turn run between the two sent the frames alone, before the snapshot that should have come first.
    /// </summary>
    public void Stale(long version, Outgoing[]? after = null)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            FallBehind();
            if (after is { Length: > 0 })
            {
                _waiting.Add(new Narration(version, after, Kept: true));
            }
        }

        Queue();
    }

    /// <summary>The narrator, as a snapshot read at <paramref name="version"/> is about to go out: what waits up to it is dropped.</summary>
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

    /// <summary>Work loop, the client's 100000, on the watcher just made for it: a snapshot read now, in the frame type the request came in.</summary>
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

        _narrator.Leave(this);
    }

    private async ValueTask<Outgoing[]> TakeAsync(bool turn, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        if (turn)
        {
            // Before anything is taken: what is told from now on queues another turn.
            Volatile.Write(ref _queued, 0);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            if (!_stale)
            {
                return TakeWaiting();
            }
        }

        Outgoing[]? snapshot;
        try
        {
            snapshot = await _narrator.SnapshotAsync(this, codec, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale: it tries again after a pause, or at the next narration. Never the socket's fault.
            _narrator.SnapshotFailed(ex);
            _narrator.RetrySnapshot(this);
            return [];
        }

        if (snapshot is null)
        {
            // Nothing to show yet: the narrator's first telling brings the zone its turn.
            return [];
        }

        Outgoing[] after;
        lock (_gate)
        {
            // Fallen behind again while the snapshot was read: what waits no longer follows it without a gap, and the turn queued
            // since brings a newer one. What is KEPT goes now if it was told by the version this snapshot was read at; told after it
            // (a refund told while the snapshot was read), it waits for the newer snapshot: never between an older snapshot and the newer one.
            after = _stale ? TakeKept() : TakeWaiting();
        }

        return after.Length == 0 ? snapshot : [.. snapshot, .. after];
    }

    /// <summary>Under _gate: everything told so far is replaced by a snapshot, but what no snapshot shows.</summary>
    private void FallBehind()
    {
        _stale = true;
        _staleAt = Math.Max(_staleAt, _offered);
        _waiting.RemoveAll(narration => !narration.Kept);
    }

    /// <summary>
    /// Under _gate: the frames no snapshot shows, told by the version of the snapshot about to go alone (<see cref="_shown"/>), leave with
    /// it; those told after it stay for the next snapshot.
    /// </summary>
    private Outgoing[] TakeKept()
    {
        List<Outgoing>? kept = null;
        foreach (var narration in _waiting)
        {
            if (narration.Kept && narration.Version <= _shown)
            {
                (kept ??= []).AddRange(narration.Frames);
            }
        }

        if (kept is null)
        {
            return [];
        }

        _waiting.RemoveAll(narration => narration.Kept && narration.Version <= _shown);
        return [.. kept];
    }

    /// <summary>Under _gate: everything that waits, in the order told.</summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        _shown = Math.Max(_shown, _waiting[^1].Version);
        Outgoing[] frames = _waiting.Count == 1 ? _waiting[0].Frames : [.. _waiting.SelectMany(narration => narration.Frames)];
        _waiting.Clear();
        return frames;
    }

    /// <summary>One turn of the work loop for the zone, now, unless one is queued already.</summary>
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

    private readonly record struct Narration(long Version, Outgoing[] Frames, bool Kept);
}
