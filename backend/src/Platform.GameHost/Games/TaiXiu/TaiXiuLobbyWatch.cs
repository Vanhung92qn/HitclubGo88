using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// A minigame zone whose LOBBY ICON follows Tài Xỉu (generation B's 1015 and 1016, docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9): from the
/// lobby's 10001 to the end of the zone's session, while the zone does not watch the game itself. What the narrator tells the icon
/// waits here, by version, until the socket's work loop takes it in its turn; a zone that fell behind — more than
/// <see cref="MaxWaitingFrames"/> frames waiting, a turn that could not be queued, a new round or a close taken past the instant it may
/// still be told — gets a fresh 1016 in their place, never a close. The narrator never waits on it: everything here is done under
/// this watch's own lock, and a full queue is a fresh 1016 later.
/// </summary>
/// <remarks>
/// The zone's 1005 suspends it — the game's window tells it everything then, and the icon reads the window's frames as well
/// (T095/TXMinigameNode.ts:219-240) —, its 1006 resumes it with a fresh 1016 (<see cref="Resume"/>). Its key in the zone,
/// <see cref="KeyOf"/> its game's plugin, is never on the wire: it keeps the icon's watch apart from the window's (<c>taixiuPlugin</c>),
/// and one game's icon apart from another's — Tài Xỉu's and MD5's follow on one zone, each its own round (MD5's 2011 and 1015,
/// docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.10).
/// </remarks>
internal sealed class TaiXiuLobbyWatch : IZoneWatch, IPacedWake
{
    /// <summary>
    /// The zone's key of the icon watch of the game on <paramref name="plugin"/>: the game's plugin and the place it is watched from — not
    /// a name the client sends. Tài Xỉu's is <c>taixiuPlugin@lobby</c>, as it always was.
    /// </summary>
    public static string KeyOf(string plugin) => plugin + "@lobby";

    /// <summary>
    /// Frames a zone may have waiting for its turn; with more, it is behind and takes a 1016 in their place. The icon is told at most a
    /// 1015 a second — the totals — and one at a new round and at a close: eight is several seconds of it.
    /// </summary>
    public const int MaxWaitingFrames = 8;

    /// <summary>The deadline of frames that are as true later as now.</summary>
    private const long Never = long.MaxValue;

    // Whether a turn of the work loop is on its way for the zone: none; queued; paced — it waits on the narrator's wake pump.
    private const int NoTurn = 0;
    private const int TurnQueued = 1;
    private const int TurnPaced = 2;

    private readonly TaiXiuNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly List<Narration> _waiting = [];

    // Under _gate. The zone starts stale: its first turn is a 1016.
    private long _shown = -1;
    private long _offered = -1;
    private bool _stale = true;
    private long _staleAt;
    private bool _suspended;
    private bool _disposed;

    // Under _gate: the ticker's line waiting for the zone's next turn (Announce), whatever the icon does.
    private Outgoing[]? _announced;

    private int _queued;

    public TaiXiuLobbyWatch(TaiXiuNarrator narrator, IZoneWatches zone, bool suspended)
    {
        _narrator = narrator;
        _zone = zone;
        _suspended = suspended;
        Codec = zone.PushCodec;
        Plugin = narrator.LobbyKey;
    }

    /// <summary>The zone's key of this watch, its narrator's (<see cref="KeyOf"/>).</summary>
    public string Plugin { get; }

    /// <summary>The frame type the zone logged in with: everything told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>
    /// The narrator: <paramref name="frames"/> told at <paramref name="version"/>, waiting for the zone's turn — dropped when a 1016
    /// already shows them, or while the zone watches the game itself. Frames that tell a moment — a new round, a close — are not sent
    /// once the turn comes after <paramref name="staleAfter"/>, an instant of the narrator's monotonic clock: a 1016 goes instead.
    /// </summary>
    public void Offer(long version, Outgoing[] frames, bool paced = false, long? staleAfter = null)
    {
        lock (_gate)
        {
            if (_disposed || _suspended || version <= _shown)
            {
                return;
            }

            _offered = Math.Max(_offered, version);
            if (WaitingFrames() + frames.Length > MaxWaitingFrames)
            {
                FallBehind();
                _narrator.FellBehind("lobby-overflow");
            }

            // Even stale: a 1016 read before this version may be on its way, and this comes after it.
            _waiting.Add(new Narration(version, frames, staleAfter ?? Never));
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
    /// The narrator: the lobby ticker's line of a settled round (<see cref="TaiXiuBigWins"/>), sent at the zone's next turn — while the zone
    /// watches the game too (the ticker is the header's, not the icon's), and whether the icon fell behind or not. It is not the icon's: no
    /// 1016 replaces it. One waits at most: a newer line takes the place of one not sent yet, so a zone that takes no turn holds one line.
    /// </summary>
    public void Announce(Outgoing[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _announced = frames;
        }

        Queue();
    }

    /// <summary>The narrator: what the icon was told no longer adds up to the round — a retelling. Its next turn is a 1016.</summary>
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
            if (_suspended)
            {
                return;
            }
        }

        Queue();
    }

    /// <summary>Work loop, the zone's 1005: the game's window tells the zone everything from now on, and nothing waits here for it.</summary>
    public void Suspend()
    {
        lock (_gate)
        {
            _suspended = true;
            _waiting.Clear();
        }
    }

    /// <summary>
    /// Work loop, the zone's 1006: the window closed — the icon follows the round again, from a fresh 1016, then the 1015s told after it.
    /// Nothing for a zone not suspended: its icon follows already.
    /// </summary>
    public void Resume()
    {
        lock (_gate)
        {
            if (_disposed || !_suspended)
            {
                return;
            }

            _suspended = false;
            FallBehind();
        }

        Queue();
    }

    /// <summary>Whether the zone watches the game itself now, and the icon follows nothing here.</summary>
    public bool Suspended
    {
        get
        {
            lock (_gate)
            {
                return _suspended;
            }
        }
    }

    /// <summary>
    /// Work loop: what waits for the icon — the 1015s told since it was last taken, or a 1016 in their place when it fell behind —, then
    /// the ticker's line when one waits (<see cref="Announce"/>). Read from what the narrator remembers, never the database: nothing to wait
    /// for.
    /// </summary>
    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: what is told from now on queues another turn.
        Volatile.Write(ref _queued, NoTurn);
        Outgoing[]? announced;
        lock (_gate)
        {
            announced = _disposed ? null : _announced;
            _announced = null;
        }

        var icon = TakeIcon();
        return ValueTask.FromResult(announced is null ? icon : icon.Length == 0 ? announced : [.. icon, .. announced]);
    }

    /// <summary>Work loop, <see cref="TakeAsync"/>: what waits for the icon.</summary>
    private Outgoing[] TakeIcon()
    {
        var late = false;
        lock (_gate)
        {
            if (_disposed || _suspended)
            {
                return [];
            }

            if (!_stale)
            {
                if (!WaitedTooLong())
                {
                    return TakeWaiting();
                }

                // A new round or a close that waited past its instant for this turn: told now, the icon would count from it late.
                FallBehind();
                late = true;
            }
        }

        if (late)
        {
            _narrator.FellBehind("lobby-late");
        }

        if (_narrator.LobbySnapshot(Codec) is not { } snapshot)
        {
            // Nothing told yet: the narrator's first telling marks the zone stale, and brings it its turn.
            return [];
        }

        lock (_gate)
        {
            if (_disposed || _suspended)
            {
                return [];
            }

            _shown = Math.Max(_shown, snapshot.Version);
            if (snapshot.Version >= _staleAt)
            {
                _stale = false;
            }

            _waiting.RemoveAll(narration => narration.Version <= _shown);
            if (_stale)
            {
                // A retelling came while the 1016 was read: the turn it queued brings a newer one, and what waits follows that.
                return snapshot.Frames;
            }

            var after = TakeWaiting();
            return after.Length == 0 ? snapshot.Frames : [.. snapshot.Frames, .. after];
        }
    }

    /// <summary>Nothing to say: no request of the zone's is answered through this watch.</summary>
    public void Queued()
    {
    }

    /// <summary>The wake pump: the zone's paced turn has come — nothing when it was woken meanwhile, took its turn, or left.</summary>
    public void WakePaced()
    {
        if (Interlocked.CompareExchange(ref _queued, TurnQueued, TurnPaced) == TurnPaced)
        {
            Wake();
        }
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
            _announced = null;
        }

        Volatile.Write(ref _queued, NoTurn);
        _narrator.LeaveLobby(this);
    }

    /// <summary>Under _gate: whether a new round or a close waited past the instant it may still be told as it happened.</summary>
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

    /// <summary>Under _gate.</summary>
    private int WaitingFrames()
    {
        var frames = 0;
        foreach (var narration in _waiting)
        {
            frames += narration.Frames.Length;
        }

        return frames;
    }

    /// <summary>Under _gate: everything told so far is replaced by a 1016.</summary>
    private void FallBehind()
    {
        _stale = true;
        _staleAt = Math.Max(_staleAt, _offered);
        _waiting.Clear();
    }

    /// <summary>Under _gate: one narration's frames as they are — shared by every zone of the codec, written by nobody —; several joined.</summary>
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

    /// <summary>One turn of the work loop for the zone, now — unless one is queued already. A zone waiting its paced turn is woken for it.</summary>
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

    /// <summary>The zone's turn goes into its socket's work queue. Missed — the queue is full, the socket closing — the zone falls behind.</summary>
    private void Wake()
    {
        if (!_zone.Waiting(this))
        {
            Volatile.Write(ref _queued, NoTurn);
            lock (_gate)
            {
                FallBehind();
            }

            _narrator.FellBehind("lobby-queue-full");
        }
    }

    /// <param name="StaleAfter">The instant of the narrator's monotonic clock past which the frames are not sent as they are.</param>
    private readonly record struct Narration(long Version, Outgoing[] Frames, long StaleAfter);
}

/// <summary>The lobby icon's 1016 as the narrator read it, and the narrator's version it shows (<see cref="TaiXiuNarrator.LobbySnapshot"/>).</summary>
internal readonly record struct TaiXiuLobbyShown(Outgoing[] Frames, long Version);
