using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.TrenDuoi;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>
/// A minigame zone playing Trên Dưới, from its first 1500 to the end of its session (<see cref="IZoneWatch"/>). Its
/// <see cref="Token"/> is what the session's row names as the socket that holds it (docs/THIET-KE-TREN-DUOI.md §7). It remembers
/// what it told the zone, so <see cref="TrenDuoiNarrator"/> can tell it only what moved without it — the game's guess when the
/// time ran out, on this host or another.
/// </summary>
internal sealed class TrenDuoiWatch : IZoneWatch
{
    /// <summary>How long a click may have been on its way when the game's guess was told: past it the client has drawn the new card (it draws half a second after the frame).</summary>
    private static readonly TimeSpan CrossingTime = TimeSpan.FromSeconds(1);

    private readonly TimeProvider time;
    private readonly TrenDuoiNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly Queue<Outgoing[]> _waiting = new();

    // Under _gate. The session as this zone was last told it. While a request of the zone is in flight the narrator stays out:
    // the request's own answer tells it.
    private long _session;
    private int _step;
    private bool _ended = true;
    private int _inFlight;
    private bool _owedInfo;
    private long _crossesUntil;
    private bool _disposed;

    public TrenDuoiWatch(TrenDuoiNarrator narrator, IZoneWatches zone, long playerId, TimeProvider time)
    {
        this.time = time;
        _narrator = narrator;
        _zone = zone;
        PlayerId = playerId;
        Codec = zone.PushCodec;
    }

    public string Plugin => TrenDuoiWire.Plugin;

    public Guid Token { get; } = Guid.NewGuid();

    public long PlayerId { get; }

    public WebSocketMessageType Codec { get; }

    /// <summary>A request of the zone starts: until <see cref="Done"/> the narrator tells it nothing.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            _inFlight++;
        }
    }

    public void Done()
    {
        lock (_gate)
        {
            _inFlight--;
        }
    }

    /// <summary>The zone is being told this session at this step, by a request's answer.</summary>
    public void Told(long session, int step, bool ended)
    {
        lock (_gate)
        {
            _session = session;
            _step = step;
            _ended = ended;
            _owedInfo = false;
        }
    }

    /// <summary>
    /// The step this zone was told of the session, so that a move names what it saw; null when it was told another session or
    /// none, or when the game's own move was told it so recently that the player's click may have crossed it on the wire.
    /// </summary>
    public int? SeenStep(long session)
    {
        lock (_gate)
        {
            return session == _session && !_ended && time.GetTimestamp() >= _crossesUntil ? _step : null;
        }
    }

    /// <summary>The zone was told no session: 1500 without <c>ss</c>.</summary>
    public void ToldNone() => Told(0, 0, true);

    /// <summary>A request that could not be answered (a budget, a database that failed): its next narrator turn sends the game.</summary>
    public void OweInfo()
    {
        lock (_gate)
        {
            _owedInfo = true;
        }
    }

    public bool TakeOwedInfo()
    {
        lock (_gate)
        {
            if (!_owedInfo || _inFlight > 0 || _disposed)
            {
                return false;
            }

            _owedInfo = false;
            return true;
        }
    }

    /// <summary>
    /// What the zone has not been told of where its session stands, as frames; none when it knows. More than one step behind
    /// (a socket that came back while the game kept guessing) the zone gets the game whole: <see cref="OweInfo"/>.
    /// </summary>
    public IReadOnlyList<System.Text.Json.Nodes.JsonArray> Catch(TrenDuoiPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        lock (_gate)
        {
            if (_disposed || _inFlight > 0 || position.SessionId != _session || (_ended && position.Step == _step))
            {
                return [];
            }

            if (position.Step == _step + 1 && position.LastStep is { } step && position.Status != TrenDuoiStatus.Stopped)
            {
                _step = position.Step;
                _ended = step.Lost;
                _crossesUntil = time.GetTimestamp() + (long)(CrossingTime.TotalSeconds * time.TimestampFrequency);
                _owedInfo = false;
                return [TrenDuoiFrames.Step(new TrenDuoiStepShown(step.Card, step.Credit, step.Stake, step.SessionId, step.Up, step.Down, step.Lost, step.Jackpot, step.AtCeiling))];
            }

            if (position.Step == _step && position.Status == TrenDuoiStatus.Stopped)
            {
                _ended = true;
                return [TrenDuoiFrames.Stopped(position.Credit)];
            }

            // Behind by more than one. Never for a read older than what the zone was told since: that shows the session ahead.
            if (position.Step > _step)
            {
                _owedInfo = true;
            }

            return [];
        }
    }

    /// <summary>The narrator: frames for the zone's next turn. Never a close for them: a zone that cannot queue a turn gets the game later.</summary>
    public void Offer(params System.Text.Json.Nodes.JsonArray[] frames)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _waiting.Enqueue(Encode(Codec, frames));
        }

        if (!_zone.Waiting(this))
        {
            OweInfo();
        }
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_disposed || _waiting.Count == 0)
            {
                return ValueTask.FromResult(Array.Empty<Outgoing>());
            }

            var all = _waiting.SelectMany(frames => frames).ToArray();
            _waiting.Clear();
            return ValueTask.FromResult(all);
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

        _narrator.Forget(this);
    }
}
