using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>Frames told to a room, encoded at most once per codec whatever the number of sockets they go to: none writes to them.</summary>
internal sealed class BlackjackOutgoing(IReadOnlyList<JsonArray> frames)
{
    private Outgoing[]? _json;
    private Outgoing[]? _messagePack;

    public Outgoing[] In(WebSocketMessageType codec)
    {
        if (codec == WebSocketMessageType.Binary)
        {
            return Volatile.Read(ref _messagePack) ?? Interlocked.CompareExchange(ref _messagePack, Encode(codec), null) ?? _messagePack!;
        }

        return Volatile.Read(ref _json) ?? Interlocked.CompareExchange(ref _json, Encode(codec), null) ?? _json!;
    }

    private Outgoing[] Encode(WebSocketMessageType codec) => [.. frames.SelectMany(frame => SocketConnection.Encode(codec, frame))];
}

/// <summary>A room's snapshot for one socket: the 202, what follows it while bets are taken (Q10), and the number of what it shows everything up to.</summary>
internal sealed record BlackjackSnapshot(BlackjackOutgoing Table, BlackjackOutgoing Betting, long Seq);

/// <summary>
/// A socket bound to a table, from the join the game accepted to its binding's end (<see cref="IZoneWatch"/>, as the family's watch of
/// Xóc Đĩa): what the narrator tells the table waits here by its number until the socket's work loop takes it. Its first take is the
/// table's snapshot; a socket that fell behind, or that the narrator marks stale, gets a fresh snapshot in place of what waits — never a close.
/// 🔴 The 202 that answers a join is followed by <see cref="SnapshotQuiet"/> of silence: the client is changing scenes and queues the 202, not what comes
/// after it (TableViewController.ts:395-397) — probe B1 lost the 1000 sent right behind it, and the player's bet was refused as "not begun".
/// </summary>
internal sealed class BlackjackWatcher(BlackjackNarrator narrator, IHouseRoomSocket socket, short room, long playerId) : IZoneWatch
{
    /// <summary>Frames a socket may have waiting for its turn; with more, it is behind and takes a snapshot in their place.</summary>
    public const int MaxWaiting = 32;

    /// <summary>A snapshot that could not be read is tried again after this pause.</summary>
    public static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    /// <summary>The silence after the 202 of a join: what the card tables keep (<c>TablePolicy.SnapshotQuiet</c>, docs/HOP-DONG-TIEN-LEN.md §7).</summary>
    public static readonly TimeSpan SnapshotQuiet = TimeSpan.FromMilliseconds(600);

    private readonly Lock _gate = new();
    private readonly List<(long Seq, BlackjackOutgoing Frames)> _waiting = [];

    // Under _gate. The socket starts stale: its first turn is the table's snapshot.
    private bool _stale = true;
    private long _shown = -1;
    private bool _disposed;

    // Under _gate. The next snapshot is the one a join waits for; while quiet, what is told only waits; what the snapshot keeps for the end of the silence.
    private bool _joining = true;
    private bool _quiet;
    private BlackjackOutgoing? _afterQuiet;

    // Under _gate. How many times what the socket was told stopped adding up: a snapshot read across one of them shows too little.
    private long _staleCount;

    // 1 while a turn of the work loop is on its way.
    private int _queued;
    private int _retrying;

    public string Plugin => "blackjack";

    public short Room { get; } = room;

    public long PlayerId { get; } = playerId;

    /// <summary>The narrator: <paramref name="frames"/> told at <paramref name="seq"/>, waiting for the socket's turn; dropped when a snapshot shows them.</summary>
    public void Offer(long seq, BlackjackOutgoing frames)
    {
        lock (_gate)
        {
            if (_disposed || seq <= _shown)
            {
                return;
            }

            if (_waiting.Count >= MaxWaiting)
            {
                MarkStale();
            }
            else
            {
                _waiting.Add((seq, frames));
            }
        }

        Queue();
    }

    /// <summary>What the socket was told no longer adds up: its next turn is a snapshot.</summary>
    public void Stale()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            MarkStale();
        }

        Queue();
    }

    public async ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        bool joining;
        long staleCount;

        // Before anything is taken: what is told from now on queues another turn.
        Volatile.Write(ref _queued, 0);
        lock (_gate)
        {
            if (_disposed || _quiet)
            {
                return [];
            }

            if (!_stale)
            {
                var kept = _afterQuiet?.In(socket.PushCodec) ?? [];
                _afterQuiet = null;
                return [.. kept, .. TakeWaiting()];
            }

            joining = _joining;
            staleCount = _staleCount;
        }

        BlackjackSnapshot snapshot;
        try
        {
            snapshot = await narrator.SnapshotAsync(this, joining ? SnapshotQuiet : TimeSpan.Zero, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Still stale: tried again after a pause. Never the socket's fault.
            narrator.SnapshotFailed(ex);
            RetryLater();
            return [];
        }

        lock (_gate)
        {
            // Marked again while this was being read: it may not show what was marked. What marked it queued another turn.
            if (_disposed || _staleCount != staleCount)
            {
                return [];
            }

            _stale = false;
            _shown = Math.Max(_shown, snapshot.Seq);
            _waiting.RemoveAll(waiting => waiting.Seq <= _shown);
            var table = snapshot.Table.In(socket.PushCodec);
            if (joining)
            {
                _joining = false;
                _quiet = true;
                _afterQuiet = snapshot.Betting;
                _ = EndQuietAsync();
                return table;
            }

            _afterQuiet = null;
            return [.. table, .. snapshot.Betting.In(socket.PushCodec), .. TakeWaiting()];
        }
    }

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

        narrator.Leave(this);
    }

    private Outgoing[] TakeWaiting()
    {
        if (_waiting.Count == 0)
        {
            return [];
        }

        _shown = Math.Max(_shown, _waiting[^1].Seq);
        var frames = _waiting.SelectMany(waiting => waiting.Frames.In(socket.PushCodec)).ToArray();
        _waiting.Clear();
        return frames;
    }

    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1)
        {
            return;
        }

        if (!socket.Waiting(this))
        {
            Volatile.Write(ref _queued, 0);
            lock (_gate)
            {
                if (!_disposed)
                {
                    MarkStale();
                }
            }

            RetryLater();
        }
    }

    // Under _gate.
    private void MarkStale()
    {
        _stale = true;
        _staleCount += 1;
        _afterQuiet = null;
        _waiting.Clear();
    }

    private async Task EndQuietAsync()
    {
        try
        {
            await narrator.PauseAsync(SnapshotQuiet);
        }
        catch (OperationCanceledException)
        {
            // The host is ending, and the socket with it.
            return;
        }

        lock (_gate)
        {
            _quiet = false;
        }

        Queue();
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
            await narrator.PauseAsync(RetryPause);
            Volatile.Write(ref _retrying, 0);
            Queue();
        }
        catch (OperationCanceledException)
        {
            // The host is ending, and the socket with it.
        }
    }
}
