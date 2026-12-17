using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Protocol;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.GameHost.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>An IGameSwitches that always reports the game open: for narrator harnesses that do not test a close.</summary>
internal sealed class OpenGameSwitches : IGameSwitches
{
    public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken) =>
        Task.FromResult<GameSwitchRow?>(new GameSwitchRow(gameId, true, DateTimeOffset.UnixEpoch, "a test", null));
}

/// <summary>
/// Tài Xỉu's narrator as a host runs it — its round view reading the store every 250 ms, real timers — with the clock "now"
/// the test gives it (<see cref="SteppedClock"/> to move it by hand).
/// </summary>
internal sealed class NarratorHarness : IAsyncDisposable
{
    private readonly DatabaseGate _gate = new(RealtimeMetrics.Unread, TimeProvider.System);
    private readonly TaiXiuRoundView _view;

    private NarratorHarness(
        ITaiXiuRoundStore store, ITaiXiuChat chat, TimeProvider clock, TaiXiuMetrics metrics, TimeProvider pumpClock, ITaiXiuWire wire,
        ITaiXiuMd5Commitments? commitments, IGameSwitches? switches, ITaiXiuRoundWinners? winners, ITaiXiuShownGuests? guests)
    {
        var database = new DatabaseWork(new NoLedger(), TimeProvider.System, _gate);
        _view = new TaiXiuRoundView(store, database, clock, NullLogger<TaiXiuRoundView>.Instance);
        Pump = new WakePump(pumpClock);
        Narrator = new TaiXiuNarrator(
            TaiXiuClassicGame.GameId, _view, store, switches ?? store as IGameSwitches ?? new OpenGameSwitches(), chat, wire, database, RetryJitter.None, Pump, clock, metrics,
            NullLogger<TaiXiuNarrator>.Instance, commitments, winners, guests);
    }

    public TaiXiuNarrator Narrator { get; }

    /// <summary>The narrator's wake pump: the zones of a narration that can wait are woken at its pace.</summary>
    public WakePump Pump { get; }

    /// <summary>The round as the host reads it: what a bet is checked against before its batch.</summary>
    public TaiXiuRoundView View => _view;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <param name="chat">The chat the narrator reads: none written when not given.</param>
    /// <param name="metrics">Where the narrator counts: nowhere read when not given.</param>
    /// <param name="pumpClock">The clock the wake pump paces by: real time when not given; a test's, to move its ticks by hand.</param>
    /// <param name="wire">The frames the narrator writes: Sunwin's when not given.</param>
    /// <param name="commitments">Where the rounds' commitments are read, for a wire that shows them (MD5's): none when not given.</param>
    /// <param name="switches">Where the game's switch is read: open for good when not given.</param>
    /// <param name="winners">Where a settled round's winners are read, for a wire with a lobby ticker: none when not given.</param>
    /// <param name="guests">A virtual table's guests, told beside the round's own bets: none when not given.</param>
    public static async Task<NarratorHarness> StartedAsync(
        ITaiXiuRoundStore store, TimeProvider clock, ITaiXiuChat? chat = null, TaiXiuMetrics? metrics = null, TimeProvider? pumpClock = null, ITaiXiuWire? wire = null,
        ITaiXiuMd5Commitments? commitments = null, IGameSwitches? switches = null, ITaiXiuRoundWinners? winners = null, ITaiXiuShownGuests? guests = null)
    {
        if (store is ScriptedRounds scripted)
        {
            // The database's clock is told from the host's: one clock, unless the test sets them apart (HostAhead).
            scripted.Clock ??= clock;
        }

        if (chat is ScriptedChat written)
        {
            written.Clock ??= clock;
        }

        var harness = new NarratorHarness(
            store, chat ?? new ScriptedChat { Clock = clock }, clock, metrics ?? TaiXiuMetrics.Unread, pumpClock ?? TimeProvider.System, wire ?? TaiXiuClassicSunwinWire.Instance,
            commitments, switches, winners, guests);
        await harness._view.StartAsync(Ct);
        await harness.Narrator.StartAsync(Ct);
        return harness;
    }

    /// <summary>
    /// A zone of <paramref name="playerId"/> that sends 1005, as the host serves it (<see cref="TaiXiuSubscribeCommand"/>):
    /// its <see cref="RecordingZone.Snapshot"/> is the answer — or, before the narrator had a round to show, its first turn.
    /// </summary>
    public async Task<RecordingZone> SubscribeAsync(long playerId, WebSocketMessageType codec = WebSocketMessageType.Binary)
    {
        var zone = new RecordingZone(codec);
        var answer = await Narrator.Watch(playerId, zone).AnswerOwnAsync(codec, Ct);
        if (answer.Frames.Length > 0)
        {
            zone.Snapshot = zone.Decoded(Assert.Single(answer.Frames));
            // Handed to its socket, as the command does once the answer is queued.
            Narrator.NoticesAnswered(playerId, answer.Notices);
        }
        else
        {
            zone.Snapshot = Assert.Single(await zone.TurnAsync());
        }

        return zone;
    }

    /// <summary>
    /// A zone of <paramref name="playerId"/> that sends 1005 once the narrator has a round to show, and everything it is
    /// answered with: its snapshot, and what follows it in the same answer.
    /// </summary>
    public async Task<(RecordingZone Zone, string[] Answer)> AnsweredAsync(long playerId, WebSocketMessageType codec = WebSocketMessageType.Binary)
    {
        var zone = new RecordingZone(codec);
        var answer = await Narrator.Watch(playerId, zone).AnswerOwnAsync(codec, Ct);
        Assert.NotEmpty(answer.Frames);
        // Handed to its socket, as the command does once the answer is queued.
        Narrator.NoticesAnswered(playerId, answer.Notices);
        zone.Snapshot = zone.Decoded(answer.Frames[0]);
        return (zone, [.. answer.Frames.Select(zone.Decoded)]);
    }

    public async ValueTask DisposeAsync()
    {
        await Narrator.DisposeAsync();
        await _view.DisposeAsync();
        _gate.Dispose();
        // No host watches the narrator here: a loop of it that failed fails the test that ran it.
        if (Narrator.ExecuteTask is { IsFaulted: true } failed)
        {
            await failed;
        }
    }
}

/// <summary>
/// A host's clock the test moves: its wall clock (<see cref="TimeProvider.GetUtcNow"/>) and its monotonic one
/// (<see cref="TimeProvider.GetTimestamp"/>) — together, as time passes, or one alone: a wall clock set by NTP, or time
/// that passes while the wall clock stands. Timers run on real time, as <see cref="ManualClock"/>'s do. Nothing that is
/// measured on it has a real-time margin: what waited "a second" waited one of this clock's. Its timestamps count
/// nanoseconds, as the production hosts' do (Linux) and this workstation's do not: a deadline computed in ticks shows here.
/// </summary>
internal sealed class SteppedClock(DateTimeOffset start) : TimeProvider
{
    private const long NanosecondsPerTick = 100;

    private readonly Lock _gate = new();
    private long _wall = start.UtcTicks;
    private long _elapsed = TimeSpan.TicksPerDay;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond * NanosecondsPerTick;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return new DateTimeOffset(_wall, TimeSpan.Zero);
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _elapsed * NanosecondsPerTick;
        }
    }

    /// <summary>Time passes: both clocks move.</summary>
    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _wall += by.Ticks;
            _elapsed += by.Ticks;
        }
    }

    /// <summary>The wall clock alone is set forward (back, when negative): no time passed.</summary>
    public void AdvanceWall(TimeSpan by)
    {
        lock (_gate)
        {
            _wall += by.Ticks;
        }
    }

    /// <summary>Time passes while the wall clock stands.</summary>
    public void AdvanceMonotonic(TimeSpan by)
    {
        lock (_gate)
        {
            _elapsed += by.Ticks;
        }
    }
}

/// <summary>
/// A minigame zone as a narrator sees it (<see cref="IZoneWatches"/>): each turn it queues is counted, and the test plays the
/// socket's work loop — <see cref="TurnAsync"/> takes what waits, as JSON text, in the order the client would get it.
/// </summary>
internal sealed class RecordingZone(WebSocketMessageType codec) : IZoneWatches
{
    private static readonly JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Channel<bool> _turns = Channel.CreateUnbounded<bool>();
    private readonly List<long> _wakes = [];
    private IZoneWatch? _watch;

    /// <summary>The 1005 the zone was answered with.</summary>
    public string Snapshot { get; set; } = "";

    /// <summary>While true, no turn can be queued — a socket whose work queue is full.</summary>
    public bool Full { get; set; }

    /// <summary>While set, queuing a turn for the zone throws it: the fault no path expects.</summary>
    public Exception? WakeFault { get; set; }

    /// <summary>Run as a turn is queued for the zone: what happens while the narrator hands a change to the room.</summary>
    public Action? Woken { get; set; }

    public WebSocketMessageType PushCodec => codec;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Watch(IZoneWatch watch)
    {
        if (_watch is { } watched && !ReferenceEquals(watched, watch))
        {
            watched.Dispose();
        }

        _watch = watch;
    }

    public void Unwatch(string plugin) => throw new NotSupportedException("Tài Xỉu never leaves a watch.");

    public bool IsWatching(string plugin) => _watch?.Plugin == plugin;

    public IZoneWatch? Watching(string plugin) => IsWatching(plugin) ? _watch : null;

    public bool Waiting(IZoneWatch watch)
    {
        if (WakeFault is { } fault)
        {
            throw fault;
        }

        if (Full)
        {
            return false;
        }

        lock (_wakes)
        {
            _wakes.Add(System.Diagnostics.Stopwatch.GetTimestamp());
        }

        Woken?.Invoke();
        return _turns.Writer.TryWrite(true);
    }

    /// <summary>When each turn was queued for the zone (Stopwatch timestamps), in order.</summary>
    public IReadOnlyList<long> Wakes
    {
        get
        {
            lock (_wakes)
            {
                return [.. _wakes];
            }
        }
    }

    /// <summary>The zone's next turn: what waits for it, decoded from its codec.</summary>
    public async Task<string[]> TurnAsync(TimeSpan? patience = null) => [.. (await TakeTurnAsync(patience)).Select(Decoded)];

    /// <summary>The zone's next turn as the socket would send it: the encoded frames themselves, shared or not.</summary>
    public async Task<Outgoing[]> TakeTurnAsync(TimeSpan? patience = null)
    {
        if (!await NextTurnAsync(patience ?? TimeSpan.FromSeconds(5)))
        {
            throw new Xunit.Sdk.XunitException("No turn was queued for the zone.");
        }

        return await TakeNowAsync();
    }

    /// <summary>
    /// While true, the socket's send queue takes nothing: a turn's frames are taken from the watch and go nowhere — the
    /// socket of a client that stopped reading, as it closes.
    /// </summary>
    public bool Refusing { get; set; }

    /// <summary>
    /// A turn of the zone taken now, queued or not — as when the work loop reaches one queued a moment ago — and handed to
    /// the send queue, as the socket does (SocketSession.SendWatchedAsync): the watch is told when the queue took it.
    /// </summary>
    public async ValueTask<Outgoing[]> TakeNowAsync()
    {
        var watch = _watch!;
        var frames = await watch.TakeAsync(Ct);
        if (frames.Length > 0 && !Refusing)
        {
            watch.Queued();
        }

        return frames;
    }

    /// <summary>Turns until one holds a frame other than 1008 (the totals, told whenever they change): its frames.</summary>
    public async Task<string[]> TurnBeyondTotalsAsync(TimeSpan? patience = null)
    {
        while (true)
        {
            var frames = (await TurnAsync(patience)).Where(frame => !frame.StartsWith("""[5,{"cmd":1008,""", StringComparison.Ordinal)).ToArray();
            if (frames.Length > 0)
            {
                return frames;
            }
        }
    }

    /// <summary>
    /// The frames of the zone's turns, but the 1008s, up to and including the first that starts with
    /// <paramref name="prefix"/>: frames told one change after another may come in one turn or several.
    /// </summary>
    public async Task<List<string>> UntilAsync(string prefix)
    {
        var frames = new List<string>();
        while (!frames.Any(frame => frame.StartsWith(prefix, StringComparison.Ordinal)))
        {
            frames.AddRange(await TurnBeyondTotalsAsync());
        }

        return frames;
    }

    /// <summary>True when no turn is queued for <paramref name="quiet"/> — three reads of the round view and more.</summary>
    public async Task<bool> QuietAsync(TimeSpan? quiet = null) => !await NextTurnAsync(quiet ?? TimeSpan.FromMilliseconds(900));

    /// <summary>
    /// True when nothing is TOLD to the zone for <paramref name="quiet"/>: a turn queued meanwhile that brings no frame is no
    /// telling — two narrations queue a turn each, and when the first take came after both it carried both (T-18: under
    /// load, "told twice" for an empty turn; every frame had been told once). A test of a WAKE asks <see cref="QuietAsync"/>.
    /// Real time either way: a frame told later than the window passes unseen, never the other way round.
    /// </summary>
    public async Task<bool> NothingToldAsync(TimeSpan? quiet = null)
    {
        var watching = System.Diagnostics.Stopwatch.StartNew();
        var window = quiet ?? TimeSpan.FromMilliseconds(900);
        while (watching.Elapsed < window)
        {
            if (!await NextTurnAsync(window - watching.Elapsed))
            {
                return true;
            }

            if ((await TakeNowAsync()).Length > 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The zone stops watching, as when its session ends.</summary>
    public void Leave() => _watch?.Dispose();

    /// <summary>Whether a turn was queued within <paramref name="patience"/> (it is then the test's to take).</summary>
    private async Task<bool> NextTurnAsync(TimeSpan patience)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience);
        try
        {
            await _turns.Reader.ReadAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// A frame of the zone as the client reads it; it must be in the zone's codec. Decoded as the client does — MessagePack to
    /// JSON — and not by <see cref="WireCodec"/>, whose decoder is for the client's own frames: it refuses more than
    /// <see cref="WireCodec.MaxNodes"/> values, and a snapshot with its chat holds more.
    /// </summary>
    public string Decoded(Outgoing outgoing)
    {
        Assert.Equal(codec, outgoing.Codec);
        var frame = outgoing.Codec == WebSocketMessageType.Binary
            ? JsonNode.Parse(MessagePack.MessagePackSerializer.ConvertToJson(outgoing.Bytes, cancellationToken: Ct))
            : JsonNode.Parse(outgoing.Bytes);
        return frame!.ToJsonString(Unescaped);
    }
}

/// <summary>
/// Rounds the test writes (<see cref="Show"/>, <see cref="Put"/>) and the narrator reads, as it would read them from
/// game.round: the newest round, any round by id, the results, each round's totals and positions. Nothing else is served.
/// </summary>
internal sealed class ScriptedRounds : ITaiXiuRoundStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<long, RoundRecord> _rounds = [];
    private readonly Dictionary<long, SideTotals> _totals = [];
    private readonly Dictionary<long, PositionRecord[]> _positions = [];
    private RoundRecord? _latest;
    private int _positionReads;
    private int _positionsReads;
    private long _positionsReadAt;
    private int _totalsReads;
    private int _refundedReads;
    private int _latestWaiting;

    /// <summary>How often one player's position was read by its key: a snapshot's own read.</summary>
    public int PositionReads => Volatile.Read(ref _positionReads);

    /// <summary>How often a round's positions were read whole.</summary>
    public int PositionsReads => Volatile.Read(ref _positionsReads);

    /// <summary>When the last whole read of a round's positions answered (a Stopwatch timestamp).</summary>
    public long PositionsReadAt => Volatile.Read(ref _positionsReadAt);

    /// <summary>How often a round's totals were read.</summary>
    public int TotalsReads => Volatile.Read(ref _totalsReads);

    /// <summary>How often the bettors of refunded rounds were read.</summary>
    public int RefundedReads => Volatile.Read(ref _refundedReads);

    /// <summary>While set, a read of one player's position fails with it: a database that is away.</summary>
    public Exception? PositionFault { get; set; }

    /// <summary>While set, a read of the results fails with it.</summary>
    public Exception? HistoryFault { get; set; }

    /// <summary>While set and not completed, a read of one player's position waits for it: a database that is slow.</summary>
    public TaskCompletionSource? PositionHold { get; set; }

    /// <summary>While set and not completed, a read of a round's totals waits for it.</summary>
    public TaskCompletionSource? TotalsHold { get; set; }

    /// <summary>While set and not completed, a read of the newest round waits for it: the host's view reads nothing new.</summary>
    public TaskCompletionSource? LatestHold { get; set; }

    /// <summary>Reads of the newest round waiting on <see cref="LatestHold"/> now: at 1, the host's view stands still.</summary>
    public int LatestWaiting => Volatile.Read(ref _latestWaiting);

    /// <summary>While set and not completed, a read of a round's positions, whole, waits for it.</summary>
    public TaskCompletionSource? PositionsHold { get; set; }

    /// <summary>The host's clock; the database's is <see cref="HostAhead"/> behind it. The narrator harness sets it.</summary>
    public TimeProvider? Clock { get; set; }

    /// <summary>How far this host's wall clock runs ahead of the database's (behind, when negative): the rounds' stamps are the database's.</summary>
    public TimeSpan HostAhead { get; set; }

    /// <summary>The round as the game's newest.</summary>
    public void Show(RoundRecord round)
    {
        lock (_lock)
        {
            _rounds[round.Id] = round;
            _latest = round;
        }
    }

    /// <summary>A round as read by its id — the newest stays what it was.</summary>
    public void Put(RoundRecord round)
    {
        lock (_lock)
        {
            _rounds[round.Id] = round;
        }
    }

    public void Totals(long roundId, SideTotals totals)
    {
        lock (_lock)
        {
            _totals[roundId] = totals;
        }
    }

    public void Positions(long roundId, params PositionRecord[] positions)
    {
        lock (_lock)
        {
            _positions[roundId] = positions;
        }
    }

    public async Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) =>
        (await ReadLatestRoundSeenAsync(cancellationToken)).Round;

    public async Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        if (LatestHold is { } hold)
        {
            Interlocked.Increment(ref _latestWaiting);
            try
            {
                await hold.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _latestWaiting);
            }
        }

        // The round and the database's clock in one look, as one statement reads them: a round shown after the test moved
        // the clock is never read with the time before.
        lock (_lock)
        {
            return new RoundSeen(_latest, (Clock ?? TimeProvider.System).GetUtcNow() - HostAhead);
        }
    }

    public Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_rounds.GetValueOrDefault(roundId));
        }
    }

    /// <summary>The jackpot the store shows (game.jackpot_pool's amount): read by a narrator whose wire shows one.</summary>
    public long? JackpotShown { get; set; } = 1_000_000_000;

    public Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken) => Task.FromResult(JackpotShown);

    /// <summary>What every round popped, by round id: <see cref="ReadJackpotAtCloseAsync"/> tells it with <see cref="JackpotShown"/>.</summary>
    public Dictionary<long, long> Popped { get; } = [];

    public Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult(JackpotShown is { } pool ? new TaiXiuJackpotAtClose(pool, Popped.TryGetValue(roundId, out var popped) ? popped : null) : null);

    public Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken)
    {
        if (HistoryFault is { } fault)
        {
            return Task.FromException<IReadOnlyList<RoundRecord>>(fault);
        }

        lock (_lock)
        {
            IReadOnlyList<RoundRecord> history = [.. _rounds.Values
                .Where(round => round.Status is RoundStatus.Closed or RoundStatus.Settled)
                .OrderBy(round => round.Sid)
                .TakeLast(count)];
            return Task.FromResult(history);
        }
    }

    public async Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _totalsReads);
        if (TotalsHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        lock (_lock)
        {
            return _totals.GetValueOrDefault(roundId);
        }
    }

    public async Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _positionsReads);
        if (PositionsHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        lock (_lock)
        {
            Volatile.Write(ref _positionsReadAt, System.Diagnostics.Stopwatch.GetTimestamp());
            return _positions.GetValueOrDefault(roundId) ?? [];
        }
    }

    public Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _refundedReads);
        lock (_lock)
        {
            IReadOnlyList<RefundedBettorRecord> bettors = [.. _rounds.Values
                .Where(round => round.Status == RoundStatus.Voided && round.Sid >= fromSid && round.Sid <= untilSid && round.VoidedAt >= since)
                .OrderBy(round => round.Sid)
                .SelectMany(round => (_positions.GetValueOrDefault(round.Id) ?? [])
                    .Select(position => new RefundedBettorRecord(round.Sid, round.VoidedAt!.Value, position.PlayerId)))];
            return Task.FromResult(bettors);
        }
    }

    public async Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _positionReads);
        if (PositionFault is { } fault)
        {
            throw fault;
        }

        if (PositionHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        lock (_lock)
        {
            return (_positions.GetValueOrDefault(roundId) ?? []).SingleOrDefault(position => position.PlayerId == playerId);
        }
    }

    /// <summary>
    /// Many pairs: each as <see cref="ReadPositionAsync"/> reads it — this store has no statement to send, and what a test
    /// scripts for the read of one position (how often, its fault, its hold) is what the read of many is made of.
    /// </summary>
    public async Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken)
    {
        var found = new Dictionary<(long RoundId, long PlayerId), PositionRecord>();
        foreach (var pair in pairs)
        {
            if (await ReadPositionAsync(pair.RoundId, pair.PlayerId, cancellationToken) is { } position)
            {
                found[pair] = position;
            }
        }

        return found;
    }

    /// <summary>What a session detail is answered with, whichever session is asked for; none when not set.</summary>
    public SessionDetailRecord? SessionDetail { get; set; }

    public Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken) =>
        Task.FromResult(SessionDetail);

    public Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>
/// Chat lines the test writes and the narrator reads, as game.chat_message would hold them: ids in the order given —
/// <see cref="WriteLate"/> writes one whose COMMIT came after lines with higher ids — each stamped by the database's
/// clock as it is written.
/// </summary>
internal sealed class ScriptedChat : ITaiXiuChat
{
    private readonly Lock _lock = new();
    private readonly List<ChatLineRecord> _lines = [];
    private readonly Dictionary<string, long> _unnamed = new(StringComparer.Ordinal);
    private long _nextId = 1;
    private int _reads;
    private int _held;

    /// <summary>The database's clock: it stamps each line and each read. The narrator harness sets it — the host's.</summary>
    public TimeProvider? Clock { get; set; }

    /// <summary>While set, reading the chat fails with it: a database that is away.</summary>
    public Exception? Fault { get; set; }

    /// <summary>
    /// While set, a read of the lines not seen waits for it BEFORE it looks: what the test does meanwhile — the clock moved,
    /// lines written — is seen by that one read, whole.
    /// </summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Reads waiting on <see cref="Hold"/>.</summary>
    public int Held => Volatile.Read(ref _held);

    /// <summary>Reads of the lines not seen that were answered.</summary>
    public int Reads => Volatile.Read(ref _reads);

    /// <summary>The lines a single read of the lines not seen was asked to leave out, at the most: how much a narrator remembers.</summary>
    public int MostSeen { get; private set; }

    private DateTimeOffset Now => (Clock ?? TimeProvider.System).GetUtcNow();

    /// <param name="by">
    /// The writer's player id; 0 when the test does not care who wrote: the writer is then one of that NAME — the same for
    /// every line under it — with no zone anywhere.
    /// </param>
    /// <returns>The line's id.</returns>
    public long Write(string from, string body, long by = 0)
    {
        lock (_lock)
        {
            Add(Line(_nextId, by, from, body));
            return _nextId++;
        }
    }

    /// <summary>Lines written together: no read sees some of them without the others.</summary>
    public void WriteAll(IEnumerable<(string From, string Body)> lines) => WriteAll(lines.Select(line => (0L, line.From, line.Body)));

    /// <summary>Lines written together, each by the player whose id it carries.</summary>
    public void WriteAll(IEnumerable<(long By, string From, string Body)> lines)
    {
        lock (_lock)
        {
            foreach (var (by, from, body) in lines)
            {
                Add(Line(_nextId++, by, from, body));
            }
        }
    }

    /// <summary>A line under an id older than the newest written: another host's, committed late.</summary>
    public void WriteLate(long id, string from, string body, long by = 0)
    {
        lock (_lock)
        {
            Add(Line(id, by, from, body));
        }
    }

    /// <summary>Reserves an id for a line <see cref="WriteLate"/> writes later.</summary>
    public long Reserve()
    {
        lock (_lock)
        {
            return _nextId++;
        }
    }

    public Task PostAsync(long playerId, string body, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken)
    {
        if (Fault is { } fault)
        {
            return Task.FromException<ChatRead>(fault);
        }

        lock (_lock)
        {
            return Task.FromResult(new ChatRead([.. _lines.TakeLast(count)], Now, 0));
        }
    }

    public async Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken)
    {
        if (Hold is { } hold)
        {
            Interlocked.Increment(ref _held);
            try
            {
                await hold.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _held);
            }
        }

        if (Fault is { } fault)
        {
            throw fault;
        }

        lock (_lock)
        {
            MostSeen = Math.Max(MostSeen, seen.Count);
            var known = seen.ToHashSet();
            ChatLineRecord[] unseen = [.. _lines.Skip(FirstAbove(after)).Where(line => !known.Contains(line.Id))];
            ChatLineRecord[] page = newest ? unseen[Math.Max(0, unseen.Length - limit)..] : unseen[..Math.Min(limit, unseen.Length)];
            Interlocked.Increment(ref _reads);
            return new ChatRead(page, Now, unseen.Length - page.Length);
        }
    }

    /// <summary>Under _lock: the lines stay in the order of their ids, whenever each was written.</summary>
    private void Add(ChatLineRecord line)
    {
        var at = _lines.Count;
        while (at > 0 && _lines[at - 1].Id > line.Id)
        {
            at--;
        }

        _lines.Insert(at, line);
    }

    /// <summary>Under _lock: where the lines with an id above <paramref name="id"/> begin.</summary>
    private int FirstAbove(long id)
    {
        var (low, high) = (0, _lines.Count);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_lines[middle].Id > id)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    /// <summary>Under _lock.</summary>
    private ChatLineRecord Line(long id, long by, string from, string body)
    {
        if (by == 0 && !_unnamed.TryGetValue(from, out by))
        {
            // Below every player's id: nobody's zone.
            _unnamed.Add(from, by = -(_unnamed.Count + 1));
        }

        return new ChatLineRecord(id, by, from, body, Now);
    }
}
