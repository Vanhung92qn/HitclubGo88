using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// A zone watching a gen-B Live game, from its join or snapshot request to its leave, its unsubscribe or the end of its session
/// (<see cref="IZoneWatch"/>) — Tài Xỉu Live's watcher on Sunwin, for this wire: what the narrator tells it waits here, by version, until the
/// socket's work loop takes it in ONE turn; at most one turn of the zone waits in the socket's queue, so a bet's answer never queues behind
/// what is told. A zone that fell behind gets a fresh table (its snapshot) in place of what waits, never a close.
/// </summary>
/// <remarks>
/// Versions are the narrator's: a table told at version V shows everything told up to V, so what waits up to V is dropped when it is shown —
/// but a frame no table shows (a refund's notice, a bet's truth), kept and sent after it. A chat line has no
/// version (<see cref="OfferAside"/>): told from any zone's work loop, it must never pass the narration in flight, nor count as told.
/// </remarks>
internal sealed class LiveGenerationBWatcher : IZoneWatch
{
    /// <summary>Frames a zone may have waiting; with more it is behind.</summary>
    public const int MaxWaitingFrames = 32;

    // What a frame aside waits at: below every version, so taking it never says a narrated version was shown.
    private const long Aside = -1;

    private readonly ILiveGenerationBNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The zone starts stale: its snapshot's answer, or its first turn, is a table.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    // 1 while a retry of its table waits out its pause.
    private int _retrying;

    public LiveGenerationBWatcher(ILiveGenerationBNarrator narrator, IZoneWatches zone, long playerId, string displayName)
    {
        _narrator = narrator;
        _zone = zone;
        PlayerId = playerId;
        DisplayName = displayName;
        Codec = zone.PushCodec;
    }

    public string Plugin => _narrator.Plugin;

    public long PlayerId { get; }

    public string DisplayName { get; }

    /// <summary>The frame type the zone logged in with: everything narrated to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>The narrator: <paramref name="frames"/> told at <paramref name="version"/> wait for the zone's turn; dropped once a table shows them, unless <paramref name="kept"/>.</summary>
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
                _narrator.FellBehind();
            }

            // Even stale: a table read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, kept));
        }

        Queue();
    }

    /// <summary>
    /// A chat line, from any thread: it waits beside the narration, in the order told, and never moves the zone's versions — a line taken
    /// before the narration in flight would otherwise drop it as shown. A table drops it: every table carries the room's newest lines
    /// (the snapshot's <c>cH</c>), the line among them. Nothing for a zone whose next turn is a table, for the same reason.
    /// </summary>
    public void OfferAside(Outgoing[] frames)
    {
        lock (_gate)
        {
            if (_disposed || _stale)
            {
                return;
            }

            if (_waiting.Sum(narration => narration.Frames.Length) + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind();
            }
            else
            {
                _waiting.Add(new Narration(Aside, frames, Kept: false));
            }
        }

        Queue();
    }

    /// <summary>The narrator: what the zone was told no longer adds up, or it asked for the table again; its next turn is a table.</summary>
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

    /// <summary>The narrator, as a table told at <paramref name="version"/> is about to go out: what waits up to it is dropped.</summary>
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

    /// <summary>Work loop, the client's snapshot request, on the zone's watcher: a table read now, in the frame type the request came in.</summary>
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
        lock (_gate)
        {
            // Fallen behind again while the table was read: what waits no longer follows it without a gap, and the turn queued
            // since brings a newer one. What is KEPT goes now all the same.
            after = _stale ? TakeKept() : TakeWaiting();
        }

        return after.Length == 0 ? table : [.. table, .. after];
    }

    /// <summary>Under _gate: everything told so far is replaced by a table, but what no table shows.</summary>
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

    /// <summary>Under _gate: everything that waits, in the order told.</summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        // The newest version among them: a line aside after the narration never lowers it.
        _shown = Math.Max(_shown, _waiting.Max(narration => narration.Version));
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

            _narrator.FellBehind();
        }
    }

    private readonly record struct Narration(long Version, Outgoing[] Frames, bool Kept);
}

/// <summary>What a watcher asks of its game's narrator (<see cref="LiveGenerationBNarrator{TGame}"/>).</summary>
internal interface ILiveGenerationBNarrator
{
    /// <summary>The game's plugin: the zone watches it under that name.</summary>
    string Plugin { get; }

    /// <summary>A zone fell behind: its next turn is a table.</summary>
    void FellBehind();

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    void Leave(LiveGenerationBWatcher watcher);

    /// <summary>The table as told, for one zone; null before the first telling.</summary>
    Task<Outgoing[]?> TableAsync(LiveGenerationBWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken);

    /// <summary>A zone's table could not be read.</summary>
    void TableFailed(Exception exception);

    /// <summary>A zone's table could not be read: its turn comes again after a pause, once at a time.</summary>
    void RetryTable(LiveGenerationBWatcher watcher);

    /// <summary>The lobby icon's frame, read now; null when there is nothing to tell yet.</summary>
    Outgoing[]? LobbyFrame(WebSocketMessageType codec);

    /// <summary>A lobby watch disposed: the zone's 10002, its LogOut, or its socket's end.</summary>
    void LeaveLobby(LiveGenerationBLobbyWatch watch);
}
