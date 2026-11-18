using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XocDia;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// One frame the narrator tells a room, encoded at most once per codec whatever the number of sockets it goes to: the
/// zones of a room share it, and none writes to it.
/// </summary>
internal sealed class XocDiaTold(JsonArray frame)
{
    private Outgoing[]? _json;
    private Outgoing[]? _messagePack;

    public JsonArray Frame { get; } = frame;

    public Outgoing[] In(WebSocketMessageType codec)
    {
        if (codec == WebSocketMessageType.Binary)
        {
            return Volatile.Read(ref _messagePack) ?? Interlocked.CompareExchange(ref _messagePack, Encode(codec), null) ?? _messagePack!;
        }

        return Volatile.Read(ref _json) ?? Interlocked.CompareExchange(ref _json, Encode(codec), null) ?? _json!;
    }

    private Outgoing[] Encode(WebSocketMessageType codec) => SocketConnection.Encode(codec, Frame);
}

/// <summary>
/// A socket watching one room of a Xóc Đĩa version — from the request that joins it to the one that leaves it, its next room,
/// or the end of its session (<see cref="IZoneWatch"/>; the family's since 2026-10-16, docs/THIET-KE-XOC-DIA.md §12.2 6c: Tứ
/// Linh's watcher moved here): what the version's narrator tells the room waits here, by version, until the socket's work loop
/// takes it in its turn. Its first take is the room's snapshot (202); a socket that fell behind — more than
/// <see cref="MaxWaitingFrames"/> frames waiting, a turn that could not be queued — or that the narrator marks stale gets a
/// fresh snapshot in their place, never a close (as Tài Xỉu's <see cref="TaiXiu.TaiXiuWatcher"/>, without its refund
/// notices: a refunded Xóc Đĩa round is shown by a snapshot). What only the version knows — its snapshot, where a fall behind
/// is counted, how long a retry waits, who forgets a watch that ends — it answers (the abstract members); where a turn is asked
/// for is the socket's (a Dual zone's, a house room's).
/// </summary>
/// <remarks>
/// Versions are the room's: a snapshot read at version V shows everything told up to V, so what waits up to V is dropped
/// when it is shown, and what was told after it follows it. A chat line is no part of the room a snapshot shows — the client
/// keeps no chat — so it waits as a LINE (<see cref="OfferLine"/>), in order with the frames: no snapshot's version cuts it,
/// a refresh (<see cref="Stale"/>) keeps it, and it follows the snapshot. Only a watch that is behind — too much waiting, its
/// turn not queued — drops its lines with its frames (2026-10-16: a line told just before a refresh was lost, its writer's
/// own among them).
/// </remarks>
internal abstract class XocDiaWatcher : IZoneWatch
{
    /// <summary>Frames and lines a zone may have waiting for its turn; with more, it is behind and takes a snapshot in their place.</summary>
    public const int MaxWaitingFrames = 32;

    /// <summary>A snapshot that could not be read is tried again after this pause.</summary>
    public static readonly TimeSpan SnapshotRetryPause = TimeSpan.FromSeconds(1);

    private readonly Func<IZoneWatch, bool> _turn;
    private readonly Lock _gate = new();
    // A line's version is never read: no snapshot shows it.
    private readonly List<(long Version, XocDiaTold Told, bool Line)> _waiting = [];

    // Under _gate. The zone starts stale: its first turn is the room's snapshot.
    private bool _stale = true;
    private long _shown = -1;
    private bool _disposed;

    // 1 while a turn of the work loop is on its way for the zone.
    private int _queued;

    // 1 while a retry of the snapshot waits out its pause.
    private int _retrying;

    // Under _gate: the room's last chat lines, for right after the socket's first snapshot — once (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    private XocDiaTold[]? _recalled;

    /// <param name="codec">The frame type the socket's zone logged in with.</param>
    /// <param name="turn">Asks the socket for a turn of its work loop for this watch (<see cref="IZoneWatches.Waiting"/>); false when it could not be queued.</param>
    protected XocDiaWatcher(string plugin, long playerId, string displayName, WebSocketMessageType codec, Func<IZoneWatch, bool> turn)
    {
        _turn = turn;
        Plugin = plugin;
        PlayerId = playerId;
        DisplayName = displayName;
        Codec = codec;
    }

    public string Plugin { get; }

    public long PlayerId { get; }

    public string DisplayName { get; }

    /// <summary>The frame type the zone logged in with: everything told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>
    /// The round (its id) whose betting start owes this zone a snapshot: it joined while that round was being shaken and was
    /// told to wait; at the start of betting it is told the round in play, its countdown with it. 0 for none. Any thread.
    /// </summary>
    public long WaitsForBettingOf
    {
        get => Interlocked.Read(ref _waitsForBettingOf);
        set => Interlocked.Exchange(ref _waitsForBettingOf, value);
    }

    private long _waitsForBettingOf;

    /// <summary>The narrator: <paramref name="told"/> at <paramref name="version"/>, waiting for the zone's turn — dropped when a snapshot shows it.</summary>
    public void Offer(long version, XocDiaTold told)
    {
        lock (_gate)
        {
            if (_disposed || version <= _shown)
            {
                return;
            }

            if (_waiting.Count + 1 > MaxWaitingFrames)
            {
                FallBehind(keepLines: false);
                FellBehind("overflow");
            }
            else
            {
                // Even stale: a snapshot read before this version may be on its way, and this comes after it.
                _waiting.Add((version, told, Line: false));
            }
        }

        Queue();
    }

    /// <summary>
    /// The narrator: a chat line for the zone — what no snapshot shows. It waits in order with the frames, is kept through a
    /// refresh and follows the snapshot; only a zone that is behind (more than <see cref="MaxWaitingFrames"/> waiting, a turn
    /// that could not be queued) drops it.
    /// </summary>
    public void OfferLine(XocDiaTold told)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_waiting.Count + 1 > MaxWaitingFrames)
            {
                FallBehind(keepLines: false);
                FellBehind("overflow");
            }
            else
            {
                _waiting.Add((0, told, Line: true));
            }
        }

        Queue();
    }

    /// <summary>
    /// The narrator, at the join, before the zone is told anything: the room's last chat <paramref name="lines"/>, sent right after the
    /// zone's first snapshot — once, before whatever was told since. The client keeps no chat and asks for none: this is how a joiner
    /// sees what the room was saying.
    /// </summary>
    public void Recall(IReadOnlyList<XocDiaTold> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        lock (_gate)
        {
            _recalled = lines.Count == 0 ? null : [.. lines];
        }
    }

    /// <summary>
    /// The narrator: what the zone was told no longer adds up to what is shown — its next turn is a snapshot, the lines waiting
    /// after it.
    /// </summary>
    public void Stale()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            FallBehind(keepLines: true);
        }

        Queue();
    }

    public async ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: what is told from now on queues another turn.
        Volatile.Write(ref _queued, 0);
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

        XocDiaSnapshot? snapshot;
        try
        {
            snapshot = await SnapshotAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale: tried again after a pause. Never the socket's fault.
            SnapshotFailed(ex);
            RetryLater();
            return [];
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            _stale = false;
            _shown = Math.Max(_shown, snapshot.Version);
            _waiting.RemoveAll(waiting => !waiting.Line && waiting.Version <= _shown);
            var after = TakeWaiting();
            var shown = snapshot.Told.In(Codec);
            if (_recalled is { } recalled)
            {
                // The first snapshot: the room's last lines right after it, before what was told since.
                _recalled = null;
                return [.. shown, .. recalled.SelectMany(line => line.In(Codec)), .. after];
            }

            return after.Length == 0 ? shown : [.. shown, .. after];
        }
    }

    /// <summary>Nothing to settle: no frame of this zone is owed to anybody once queued.</summary>
    public void Queued()
    {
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

        Left();
    }

    /// <summary>The room's snapshot for this watch, read now: its 202 and the room's version it shows everything up to.</summary>
    protected abstract Task<XocDiaSnapshot> SnapshotAsync(CancellationToken cancellationToken);

    /// <summary>The watch fell behind (<paramref name="reason"/>: overflow, queue-full): the version counts it.</summary>
    protected abstract void FellBehind(string reason);

    /// <summary>A snapshot could not be read: the version tells it; the watch tries again after a pause.</summary>
    protected abstract void SnapshotFailed(Exception exception);

    /// <summary>The pause before a snapshot is tried again, on the version's clock; cancelled when the host ends.</summary>
    protected abstract Task PauseAsync(TimeSpan pause);

    /// <summary>The watch is disposed: its version's narrator forgets it.</summary>
    protected abstract void Left();

    /// <summary>
    /// Under _gate: what waits is replaced by a snapshot — all of it for a zone that is behind, the frames only for a refresh
    /// (<paramref name="keepLines"/>): its lines follow the snapshot.
    /// </summary>
    private void FallBehind(bool keepLines)
    {
        _stale = true;
        if (keepLines)
        {
            _waiting.RemoveAll(waiting => !waiting.Line);
        }
        else
        {
            _waiting.Clear();
        }
    }

    /// <summary>Under _gate: the frames waiting, in the order told, and the zone's place among the versions.</summary>
    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        // The zone's place among the versions: its newest frame's — a line has none.
        for (var i = _waiting.Count - 1; i >= 0; i--)
        {
            if (!_waiting[i].Line)
            {
                _shown = Math.Max(_shown, _waiting[i].Version);
                break;
            }
        }

        if (_waiting.Count == 1)
        {
            var only = _waiting[0].Told.In(Codec);
            _waiting.Clear();
            return only;
        }

        var frames = new List<Outgoing>(_waiting.Count);
        foreach (var (_, told, _) in _waiting)
        {
            frames.AddRange(told.In(Codec));
        }

        _waiting.Clear();
        return [.. frames];
    }

    /// <summary>One turn of the work loop for the zone, unless one is queued already. Missed — the queue is full — the zone falls behind.</summary>
    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1)
        {
            return;
        }

        if (!_turn(this))
        {
            Volatile.Write(ref _queued, 0);
            lock (_gate)
            {
                if (!_disposed)
                {
                    FallBehind(keepLines: false);
                }
            }

            FellBehind("queue-full");
        }
    }

    private void RetryLater()
    {
        if (Interlocked.Exchange(ref _retrying, 1) == 1)
        {
            return;
        }

        _ = RetryAsync();
    }

    private async Task RetryAsync()
    {
        try
        {
            await PauseAsync(SnapshotRetryPause);
        }
        catch (OperationCanceledException)
        {
            // The host ended.
            return;
        }
        finally
        {
            Volatile.Write(ref _retrying, 0);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        Queue();
    }
}

/// <summary>A room's snapshot for one watch: the 202 frame, and the room's version it shows everything up to.</summary>
internal sealed record XocDiaSnapshot(XocDiaTold Told, long Version);
