using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime;
using System.Text.Json.Serialization;
using Platform.Infrastructure.Diagnostics;

namespace Platform.LoadGen;

/// <summary>
/// What a run measured, phase by phase (ramp to a step, hold at it, shut down): every sample and event lands in the phase
/// current when it happened, so the latency of a held load is never mixed with the ramp's.
/// </summary>
internal sealed class RunStats(TimeProvider time)
{
    private readonly Lock _phases = new();
    private readonly List<PhaseStats> _done = [];
    private readonly ConcurrentDictionary<long, long> _reconnectAttempts = new();
    private PhaseStats? _current;
    private long _socketsIn;
    private long _playersLoggedIn;
    private long _socketsReconnecting;

    public PhaseStats Current => Volatile.Read(ref _current) ?? throw new InvalidOperationException("No phase has begun.");

    /// <summary>The name of the phase the run is in; none before its first and after its last.</summary>
    public string? Phase => Volatile.Read(ref _current)?.Name;

    /// <summary>Sockets logged in: one that is open and waits for the answer to its LogIn is not the run's yet.</summary>
    public long SocketsIn => Interlocked.Read(ref _socketsIn);

    public long PlayersLoggedIn => Interlocked.Read(ref _playersLoggedIn);

    /// <summary>Sockets that ended and are being reconnected (a reconnecting run), not back yet.</summary>
    public long SocketsReconnecting => Interlocked.Read(ref _socketsReconnecting);

    public void BeginPhase(string name)
    {
        lock (_phases)
        {
            EndCurrent();
            Volatile.Write(ref _current, new PhaseStats(name, time.GetUtcNow()));
        }
    }

    public IReadOnlyList<PhaseStats> Finish()
    {
        lock (_phases)
        {
            EndCurrent();
            Volatile.Write(ref _current, null);
            return [.. _done];
        }
    }

    public void SocketLoggedIn() => Interlocked.Increment(ref _socketsIn);

    /// <summary>A socket that was logged in is let go of.</summary>
    public void SocketGone() => Interlocked.Decrement(ref _socketsIn);

    public void PlayerLoggedIn() => Interlocked.Increment(ref _playersLoggedIn);

    public void PlayerGone() => Interlocked.Decrement(ref _playersLoggedIn);

    public void ReconnectBegan() => Interlocked.Increment(ref _socketsReconnecting);

    /// <summary>The socket is back, or the run is over.</summary>
    public void ReconnectEnded() => Interlocked.Decrement(ref _socketsReconnecting);

    /// <summary>
    /// An attempt to open a socket that ended, failed or not, counted by the UTC second it began: when the door was
    /// knocked on, which an outage's verdict reads against its own clock (V8, docs/THIET-KE-P4.md §7).
    /// </summary>
    public void ReconnectAttempted() => _reconnectAttempts.AddOrUpdate(time.GetUtcNow().ToUnixTimeSeconds(), 1, static (_, n) => n + 1);

    /// <summary>Attempts by UTC second (Unix time), in order.</summary>
    public IReadOnlyDictionary<long, long> ReconnectAttempts => new SortedDictionary<long, long>(_reconnectAttempts);

    private void EndCurrent()
    {
        if (_current is { } phase)
        {
            phase.End(time.GetUtcNow(), SocketsIn, PlayersLoggedIn, SocketsReconnecting);
            _done.Add(phase);
        }
    }
}

/// <summary>One phase of a run.</summary>
internal sealed class PhaseStats(string name, DateTimeOffset startedAt)
{
    private readonly GcSample _gcAtStart = GcSample.Take();
    private GcSample? _gcAtEnd;
    private readonly ConcurrentDictionary<string, long> _events = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _recovered = new(StringComparer.Ordinal);
    private long _balancesKept;
    private long _lobbyWithRoom;

    public string Name { get; } = name;

    public DateTimeOffset StartedAt { get; } = startedAt;

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Sockets logged in, and players logged in on all of theirs (both zones), when the phase ended.</summary>
    public long SocketsAtEnd { get; private set; }

    public long PlayersAtEnd { get; private set; }

    /// <summary>Sockets that had ended and were not back when the phase ended (a reconnecting run).</summary>
    public long ReconnectingAtEnd { get; private set; }

    /// <summary>From the ping sent to its pong read: what the client's own reconnect clock measures (5 s → it reconnects).</summary>
    public LatencyHistogram Pong { get; } = new();

    /// <summary>TCP, TLS and the WebSocket upgrade, through Caddy.</summary>
    public LatencyHistogram Connect { get; } = new();

    /// <summary>From the LogIn frame sent to its <c>[1,true]</c>.</summary>
    public LatencyHistogram LogIn { get; } = new();

    /// <summary>A reconnecting run (LoadRunOptions.Reconnect): from a socket's end to the <c>[1,true]</c> of its next one.</summary>
    public LatencyHistogram Reconnect { get; } = new();

    /// <summary>
    /// The lobby's LogIns alone (zone Simms on the lobby's path): from the frame sent to its <c>[1,true]</c>. On a host with
    /// card tables each pays a read of where its player stands (GW-M2) — the minigame's do not, and <see cref="LogIn"/>
    /// holds both.
    /// </summary>
    public LatencyHistogram LobbyLogIn { get; } = new();

    /// <summary>Named counts: failures by kind, closes by code, timeouts. Empty in a clean phase.</summary>
    public IReadOnlyDictionary<string, long> Events => _events;

    /// <summary>Sockets brought back, by the close code (or "none", "pong-overdue") they had ended with.</summary>
    public IReadOnlyDictionary<string, long> Recovered => _recovered;

    /// <summary>Lobby logins after a player's first that showed the gold of the first (cmd 100).</summary>
    public long BalancesKept => Interlocked.Read(ref _balancesKept);

    /// <summary>Tài Xỉu: the bets, their answers, the narrator's frames as they reached the sockets (TaiXiuLoad).</summary>
    public TaiXiuPhaseStats TaiXiu { get; } = new();

    /// <summary>The card tables: the seated players' rounds and moves (TienLenLoad).</summary>
    public TablesPhaseStats Tables { get; } = new();

    /// <summary>Lobby LogIns answered with a room to go back to (<c>lr</c> of cmd 100): the player had a seat, and it was read.</summary>
    public long LobbyWithRoom => Interlocked.Read(ref _lobbyWithRoom);

    public void Count(string kind) => _events.AddOrUpdate(kind, 1, static (_, n) => n + 1);

    public void Recover(string code) => _recovered.AddOrUpdate(code, 1, static (_, n) => n + 1);

    public void BalanceKept() => Interlocked.Increment(ref _balancesKept);

    public void LobbyLogInWithRoom() => Interlocked.Increment(ref _lobbyWithRoom);

    public void End(DateTimeOffset endedAt, long sockets, long players, long reconnecting)
    {
        _gcAtEnd = GcSample.Take();
        EndedAt = endedAt;
        SocketsAtEnd = sockets;
        PlayersAtEnd = players;
        ReconnectingAtEnd = reconnecting;
    }

    public PhaseReport ToReport() => new(
        Name,
        StartedAt,
        EndedAt,
        SocketsAtEnd,
        PlayersAtEnd,
        LatencyReport.Of(Pong),
        LatencyReport.Of(Connect),
        LatencyReport.Of(LogIn),
        new SortedDictionary<string, long>(_events, StringComparer.Ordinal),
        ReconnectingAtEnd,
        LatencyReport.Of(Reconnect),
        new SortedDictionary<string, long>(_recovered, StringComparer.Ordinal),
        BalancesKept,
        GeneratorGcReport.Between(_gcAtStart, _gcAtEnd ?? GcSample.Take()),
        TaiXiu.ToReport(),
        LatencyReport.Of(LobbyLogIn),
        LobbyWithRoom,
        Tables.ToReport());
}

/// <summary>The card tables in one phase (TienLenLoad).</summary>
internal sealed class TablesPhaseStats
{
    private readonly ConcurrentDictionary<string, long> _missed = new(StringComparer.Ordinal);
    private long _joined;
    private long _rounds;
    private long _moves;
    private long _stoodUp;
    private long _left;
    private long _startsRefused;
    private long _alone;

    /// <summary>From a seat's move sent (253, 254) to the 251 that tells it — the move answered (V25: p99 under 50 ms).</summary>
    public LatencyHistogram Move { get; } = new();

    /// <summary>From the move that ends a round to its 252, sent once the settlement has committed.</summary>
    public LatencyHistogram Finish { get; } = new();

    /// <summary>From the owner's "start" to its own 250: the hold of every seat, committed, then the cards.</summary>
    public LatencyHistogram Deal { get; } = new();

    public void Joined() => Interlocked.Increment(ref _joined);

    /// <summary>A round ended (252): counted once, by the seat that went out — or that won it at the deal.</summary>
    public void RoundEnded() => Interlocked.Increment(ref _rounds);

    public void MoveSent() => Interlocked.Increment(ref _moves);

    /// <summary>The server stood a seat up with its words (a table closed: a retiring slot at a colour switch).</summary>
    public void StoodUp() => Interlocked.Increment(ref _stoodUp);

    /// <summary>A seat left as it asked to, at the run's end.</summary>
    public void Left() => Interlocked.Increment(ref _left);

    /// <summary>An owner's "start" answered with words (busy: a result still shown, or nobody ready any more).</summary>
    public void StartRefused() => Interlocked.Increment(ref _startsRefused);

    /// <summary>A seat left a table it sat alone at, to tap the tile again.</summary>
    public void Alone() => Interlocked.Increment(ref _alone);

    /// <summary>A seat not taken, by why: the tile's words, a login or a join refused or closed, an opening failed.</summary>
    public void Missed(string why) => _missed.AddOrUpdate(why, 1, static (_, n) => n + 1);

    public TablesPhaseReport ToReport() => new(
        Interlocked.Read(ref _joined),
        Interlocked.Read(ref _rounds),
        Interlocked.Read(ref _moves),
        Interlocked.Read(ref _stoodUp),
        Interlocked.Read(ref _left),
        Interlocked.Read(ref _startsRefused),
        Interlocked.Read(ref _alone),
        new SortedDictionary<string, long>(_missed, StringComparer.Ordinal),
        LatencyReport.Of(Move),
        LatencyReport.Of(Finish),
        LatencyReport.Of(Deal));
}

/// <param name="Joined">Seats taken (JoinRoom answered true).</param>
/// <param name="Rounds">Rounds that ended at the seated players' tables (252), each counted once.</param>
/// <param name="Moves">Moves the seats sent (253, 254).</param>
/// <param name="StoodUp">Seats the server stood up with its words.</param>
/// <param name="Left">Seats that left as asked, at the run's end.</param>
/// <param name="StartsRefused">Owners' starts answered with words.</param>
/// <param name="Alone">Seats that left a table nobody joined them at, to tap the tile again.</param>
/// <param name="Missed">Seats not taken, by why.</param>
internal sealed record TablesPhaseReport(
    [property: JsonPropertyName("joined")] long Joined,
    [property: JsonPropertyName("rounds")] long Rounds,
    [property: JsonPropertyName("moves")] long Moves,
    [property: JsonPropertyName("stoodUp")] long StoodUp,
    [property: JsonPropertyName("left")] long Left,
    [property: JsonPropertyName("startsRefused")] long StartsRefused,
    [property: JsonPropertyName("alone")] long Alone,
    [property: JsonPropertyName("missed")] IReadOnlyDictionary<string, long> Missed,
    [property: JsonPropertyName("move")] LatencyReport Move,
    [property: JsonPropertyName("finish")] LatencyReport Finish,
    [property: JsonPropertyName("deal")] LatencyReport Deal);

/// <summary>Tài Xỉu in one phase (TaiXiuLoad).</summary>
internal sealed class TaiXiuPhaseStats
{
    private readonly ConcurrentDictionary<string, long> _refused = new(StringComparer.Ordinal);
    private long _rounds;
    private long _sent;
    private long _taken;
    private long _staked;
    private long _skipped;
    private long _skippedPending;
    private long _lost;
    private long _notices;
    private long _snapshots;
    private long _resnapshots;
    private long _refreshSent;
    private long _refreshAnswered;
    private long _refreshUnanswered;
    private long _refreshKept;
    private long _chatSent;
    private long _chatSkipped;
    private long _chatReceived;
    private long _chatRefused;

    /// <summary>From a bet sent to its answer — taken (1000) or refused (cmd 1) — as the client waits for it.</summary>
    public LatencyHistogram Confirm { get; } = new();

    /// <summary>Per socket, from the first arrival of a round's 1002 at any socket of the run to its own: the narrator's fan-out.</summary>
    public LatencyHistogram NewRoundSpread { get; } = new();

    /// <summary>The same for a round's 1003, the dice.</summary>
    public LatencyHistogram ResultSpread { get; } = new();

    /// <summary>From a lobby's balance refresh (cmd 310) — the oldest waiting — to the cmd 310 that answers it.</summary>
    public LatencyHistogram Refresh { get; } = new();

    /// <summary>Bets of the last measured phase still unanswered past the patience when it ended (LoadRun sets it).</summary>
    public long OverdueAtEnd { get; set; }

    /// <summary>
    /// Bets sent and never answered when the run's sockets closed, however long they waited (LoadRun sets it on the last
    /// phase): with the lost ones, the bets the host may have taken unknown to this run.
    /// </summary>
    public long PendingAtEnd { get; set; }

    public void RoundOpened() => Interlocked.Increment(ref _rounds);

    public void Sent() => Interlocked.Increment(ref _sent);

    public void Taken(TimeSpan took, long amount)
    {
        Interlocked.Increment(ref _taken);
        Interlocked.Add(ref _staked, amount);
        Confirm.Record(took);
    }

    public void Refused(string reason, TimeSpan took)
    {
        _refused.AddOrUpdate(reason, 1, static (_, n) => n + 1);
        Confirm.Record(took);
    }

    /// <summary>
    /// A bet not sent: its pick's socket had ended, or no bettor could bet again so soon (TaiXiuLoadOptions.BetInterval) —
    /// or, <paramref name="pending"/>, its pick was waiting on too many bets already: the host answers slower than the run
    /// bets, and the run sheds the load it was asked for.
    /// </summary>
    public void Skipped(bool pending)
    {
        Interlocked.Increment(ref _skipped);
        if (pending)
        {
            Interlocked.Increment(ref _skippedPending);
        }
    }

    /// <summary>Bets a replaced socket still waited for: their answers never come.</summary>
    public void Lost(long bets) => Interlocked.Add(ref _lost, bets);

    /// <summary>A refund notice (E8-i): a round of a bettor was voided.</summary>
    public void Notice() => Interlocked.Increment(ref _notices);

    /// <summary>
    /// A 1005 read. <paramref name="again"/>: not its socket's first — the narrator sent it in place of frames the socket
    /// fell behind on.
    /// </summary>
    public void Snapshot(bool again)
    {
        Interlocked.Increment(ref _snapshots);
        if (again)
        {
            Interlocked.Increment(ref _resnapshots);
        }
    }

    public void RefreshSent() => Interlocked.Increment(ref _refreshSent);

    /// <summary>A cmd 310 of a lobby that does not bet showed the gold of that lobby's first login.</summary>
    public void RefreshKept() => Interlocked.Increment(ref _refreshKept);

    /// <summary>A cmd 310 answered this many refreshes of a lobby, the oldest sent <paramref name="waited"/> before.</summary>
    public void RefreshAnswered(int refreshes, TimeSpan waited)
    {
        Interlocked.Add(ref _refreshAnswered, refreshes);
        Refresh.Record(waited);
    }

    /// <summary>Refreshes of a lobby that no cmd 310 answered within the patience.</summary>
    public void RefreshUnanswered(long refreshes) => Interlocked.Add(ref _refreshUnanswered, refreshes);

    public void ChatSent() => Interlocked.Increment(ref _chatSent);

    /// <summary>A chat line not written: its pick's socket had ended, or had written one too recently.</summary>
    public void ChatSkipped() => Interlocked.Increment(ref _chatSkipped);

    /// <summary>A 1011 arrived at a socket: every line written is one for every socket watching.</summary>
    public void ChatReceived() => Interlocked.Increment(ref _chatReceived);

    public void ChatRefused() => Interlocked.Increment(ref _chatRefused);

    public TaiXiuPhaseReport ToReport() => new(
        Interlocked.Read(ref _rounds),
        Interlocked.Read(ref _sent),
        Interlocked.Read(ref _taken),
        Interlocked.Read(ref _staked),
        new SortedDictionary<string, long>(_refused, StringComparer.Ordinal),
        Interlocked.Read(ref _skipped),
        Interlocked.Read(ref _skippedPending),
        Interlocked.Read(ref _lost),
        Interlocked.Read(ref _notices),
        OverdueAtEnd,
        PendingAtEnd,
        Interlocked.Read(ref _snapshots),
        Interlocked.Read(ref _resnapshots),
        LatencyReport.Of(Confirm),
        LatencyReport.Of(NewRoundSpread),
        LatencyReport.Of(ResultSpread),
        new TaiXiuRefreshReport(
            Interlocked.Read(ref _refreshSent), Interlocked.Read(ref _refreshAnswered), Interlocked.Read(ref _refreshUnanswered), LatencyReport.Of(Refresh),
            Interlocked.Read(ref _refreshKept)),
        new TaiXiuChatReport(
            Interlocked.Read(ref _chatSent), Interlocked.Read(ref _chatSkipped), Interlocked.Read(ref _chatReceived), Interlocked.Read(ref _chatRefused)));
}

/// <param name="SkippedPending">Of <paramref name="Skipped"/>: picks whose bettor had its limit of bets unanswered.</param>
/// <param name="Resnapshots">Of <paramref name="Snapshots"/>: those a socket was sent after its first — it had fallen behind.</param>
internal sealed record TaiXiuPhaseReport(
    [property: JsonPropertyName("rounds")] long Rounds,
    [property: JsonPropertyName("sent")] long Sent,
    [property: JsonPropertyName("taken")] long Taken,
    [property: JsonPropertyName("staked")] long Staked,
    [property: JsonPropertyName("refused")] IReadOnlyDictionary<string, long> Refused,
    [property: JsonPropertyName("skipped")] long Skipped,
    [property: JsonPropertyName("skippedPending")] long SkippedPending,
    [property: JsonPropertyName("lost")] long Lost,
    [property: JsonPropertyName("notices")] long Notices,
    [property: JsonPropertyName("overdueAtEnd")] long OverdueAtEnd,
    [property: JsonPropertyName("pendingAtEnd")] long PendingAtEnd,
    [property: JsonPropertyName("snapshots")] long Snapshots,
    [property: JsonPropertyName("resnapshots")] long Resnapshots,
    [property: JsonPropertyName("confirm")] LatencyReport Confirm,
    [property: JsonPropertyName("newRoundSpread")] LatencyReport NewRoundSpread,
    [property: JsonPropertyName("resultSpread")] LatencyReport ResultSpread,
    [property: JsonPropertyName("refresh")] TaiXiuRefreshReport Refresh,
    [property: JsonPropertyName("chat")] TaiXiuChatReport Chat);

/// <summary>The lobbies' balance refreshes (cmd 310) a phase sent around Tài Xỉu's rounds, as the client does.</summary>
/// <param name="Answered">Refreshes a cmd 310 came back for; refreshes sent close together share one.</param>
/// <param name="Unanswered">Refreshes on a lobby still open that no cmd 310 answered within the patience.</param>
/// <param name="Latency">From the oldest refresh waiting to the cmd 310.</param>
/// <param name="Kept">
/// cmd 310 frames of lobbies that do not bet that showed the gold of the lobby's first login. One that shows another
/// gold, or none, is a problem of the run (<c>refresh.balance.changed</c>, <c>refresh.balance.missing</c>): a refresh
/// answered in time with a number that is not the player's passed for answered (review B-3).
/// </param>
internal sealed record TaiXiuRefreshReport(
    [property: JsonPropertyName("sent")] long Sent,
    [property: JsonPropertyName("answered")] long Answered,
    [property: JsonPropertyName("unanswered")] long Unanswered,
    [property: JsonPropertyName("latency")] LatencyReport Latency,
    [property: JsonPropertyName("kept")] long Kept);

/// <summary>Tài Xỉu's chat in a phase.</summary>
/// <param name="Sent">Lines the bettors' sockets wrote.</param>
/// <param name="Skipped">Picks that wrote none: the socket had ended, or had written within the host's budget of 3 s.</param>
/// <param name="Received">1011 frames that arrived, over every socket watching.</param>
/// <param name="Refused">Lines the host refused (too fast, too long).</param>
internal sealed record TaiXiuChatReport(
    [property: JsonPropertyName("sent")] long Sent,
    [property: JsonPropertyName("skipped")] long Skipped,
    [property: JsonPropertyName("received")] long Received,
    [property: JsonPropertyName("refused")] long Refused);

/// <summary>
/// The generator's own collections: it measures latency on the same machine, in a .NET process of its own, so a pause of
/// its own lands in its pong times exactly like a pause of the server's (docs/THIET-KE-P4.md §12.1). Each phase says how
/// much of that there was.
/// </summary>
internal readonly record struct GcSample(TimeSpan Pause, int Gen0, int Gen1, int Gen2, long AllocatedBytes)
{
    public static GcSample Take() => new(
        GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalAllocatedBytes(precise: false));
}

internal sealed record GeneratorGcReport(
    [property: JsonPropertyName("pauseMs")] double PauseMs,
    [property: JsonPropertyName("gen0")] int Gen0,
    [property: JsonPropertyName("gen1")] int Gen1,
    [property: JsonPropertyName("gen2")] int Gen2,
    [property: JsonPropertyName("allocatedMb")] double AllocatedMb,
    [property: JsonPropertyName("serverGc")] bool ServerGc,
    [property: JsonPropertyName("heaps")] long Heaps)
{
    public static GeneratorGcReport Between(GcSample start, GcSample end)
    {
        var variables = GC.GetConfigurationVariables();
        return new GeneratorGcReport(
            Math.Round((end.Pause - start.Pause).TotalMilliseconds, 1),
            end.Gen0 - start.Gen0,
            end.Gen1 - start.Gen1,
            end.Gen2 - start.Gen2,
            Math.Round((end.AllocatedBytes - start.AllocatedBytes) / 1048576.0, 1),
            GCSettings.IsServerGC,
            variables.TryGetValue("HeapCount", out var heaps) ? Convert.ToInt64(heaps, CultureInfo.InvariantCulture) : 0);
    }
}

internal sealed record PhaseReport(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("endedAt")] DateTimeOffset? EndedAt,
    [property: JsonPropertyName("socketsAtEnd")] long SocketsAtEnd,
    [property: JsonPropertyName("playersAtEnd")] long PlayersAtEnd,
    [property: JsonPropertyName("pong")] LatencyReport Pong,
    [property: JsonPropertyName("connect")] LatencyReport Connect,
    [property: JsonPropertyName("logIn")] LatencyReport LogIn,
    [property: JsonPropertyName("events")] IReadOnlyDictionary<string, long> Events,
    [property: JsonPropertyName("reconnectingAtEnd")] long ReconnectingAtEnd,
    [property: JsonPropertyName("reconnect")] LatencyReport Reconnect,
    [property: JsonPropertyName("recovered")] IReadOnlyDictionary<string, long> Recovered,
    [property: JsonPropertyName("balancesKept")] long BalancesKept,
    [property: JsonPropertyName("generatorGc")] GeneratorGcReport GeneratorGc,
    [property: JsonPropertyName("taiXiu")] TaiXiuPhaseReport TaiXiu,
    [property: JsonPropertyName("lobbyLogIn")] LatencyReport LobbyLogIn,
    [property: JsonPropertyName("lobbyWithRoom")] long LobbyWithRoom,
    [property: JsonPropertyName("tables")] TablesPhaseReport Tables);

/// <summary>Milliseconds; null when the phase had no sample.</summary>
internal sealed record LatencyReport(
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("p50")] double? P50,
    [property: JsonPropertyName("p90")] double? P90,
    [property: JsonPropertyName("p95")] double? P95,
    [property: JsonPropertyName("p99")] double? P99,
    [property: JsonPropertyName("p999")] double? P999,
    [property: JsonPropertyName("max")] double? Max)
{
    public static LatencyReport Of(LatencyHistogram histogram)
    {
        ArgumentNullException.ThrowIfNull(histogram);

        static double? Ms(TimeSpan? value) => value is { } v ? Math.Round(v.TotalMilliseconds, 3) : null;
        return new LatencyReport(
            histogram.Count,
            Ms(histogram.Percentile(0.5)),
            Ms(histogram.Percentile(0.9)),
            Ms(histogram.Percentile(0.95)),
            Ms(histogram.Percentile(0.99)),
            Ms(histogram.Percentile(0.999)),
            Ms(histogram.Max));
    }
}
