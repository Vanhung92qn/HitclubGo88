using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;

namespace Platform.LoadGen;

/// <summary>Tiến Lên's seated players (docs/THIET-KE-P6.md §5.18, step P6.8): none unless asked for.</summary>
internal sealed record TienLenLoadOptions
{
    /// <summary>Players of the run who sit at card tables: the first so many, by their place in the run.</summary>
    public int Players { get; init; }

    /// <summary>Every Nth of them asks for a table of four, the others for a table of two; 0: tables of two only.</summary>
    public int FourEvery { get; init; } = 5;

    /// <summary>The stake asked for: the game's first (TienLenGame's list), whose hold a signup grant covers many times.</summary>
    public long Stake { get; init; } = 100;

    /// <summary>
    /// The least think a run may ask for. A player's moves are budgeted at two a second on the host (TableCommands.MoveBudget:
    /// four at once, then one every 500 ms) and a move over it is dropped unanswered — the turn's 21 s timer then plays for
    /// the seat. At a table of two a seat's own moves come two thinks apart at least, so 250 ms never spends past it.
    /// </summary>
    public static readonly TimeSpan ThinkFloor = TimeSpan.FromMilliseconds(250);

    /// <summary>A seat thinks this long at least before it plays, says ready or starts …</summary>
    public TimeSpan ThinkLeast { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>… and this long at most: far inside the turn's 21 s, so the server never plays for it.</summary>
    public TimeSpan ThinkMost { get; init; } = TimeSpan.FromMilliseconds(1_500);

    /// <summary>
    /// At the run's end every seat leaves: a round being played is played out first — a seat dealt in may not leave — and
    /// no round is started meanwhile. This long at most; whatever is still seated then is cut off with the run.
    /// </summary>
    public TimeSpan WindDown { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The seats' first tiles, at most this many a second: the Nth seated player taps its first tile N ÷ this seconds
    /// after the first one did (its own login permitting). A ramp logs players in faster than any stream of players sits
    /// down, and the host takes a herd of joins of one pool at the pace it opens tables: a join asks three tables at most
    /// (TableRooms.MostTablesAsked), each seats its size, and the rest of the herd reads "busy" — 62 of 80 seats arriving
    /// at a ramp's 100 a second did. 20 a second is the design's own rate of seat changes at full load (§5.18).
    /// </summary>
    public double SeatsPerSecond { get; init; } = 20;

    public bool Enabled => Players > 0;

    public void Validate()
    {
        if (Players < 0 || FourEvery < 0 || Stake <= 0 || ThinkLeast < ThinkFloor || ThinkMost < ThinkLeast || WindDown <= TimeSpan.Zero
            || !(SeatsPerSecond > 0))
        {
            throw new ArgumentException(
                $"Tiến Lên: players and every-N are 0 or more, the stake positive, the think range ordered and from {ThinkFloor.TotalMilliseconds} ms (the host's move budget), the wind-down and the seats a second positive.");
        }
    }
}

/// <summary>
/// Players who sit at Tiến Lên's tables the way the web client does (docs/THIET-KE-P6.md §5.18, "Bộ sinh tải — chế độ
/// bài"): a stake's tile on the lobby's socket (cmd 313), the table server's own path from its answer
/// (<c>/ws/cardgame-s&lt;sid&gt;</c>), LogIn there, JoinRoom with the pool's number, "ready" — or, the owner, "start" once
/// every other seat is ready — and whole rounds, again and again. A seat plays LEGALLY from its own view of the round
/// and nothing more: it leads with its lowest card, follows a single with the lowest single that beats it, and passes
/// otherwise (<see cref="Choose"/>; the rules are Games.TienLen's). A seat the server stands up — a retiring slot closes
/// its table at a colour switch — goes back to the tile, and the lobby sends it to the slot that takes seats.
/// </summary>
/// <remarks>
/// What is a PROBLEM of the run (counted among its events): a legal move the server refused (the rules disagree), a
/// table socket that ended while seated without being told to leave, a tile left unanswered. What a colour switch may
/// cost is counted apart (<see cref="TablesPhaseStats"/>: stood up, joins refused, logins closed) and judged by the
/// verdict, which knows whether the run switched. A table socket is NOT one of the run's sockets: its counts and
/// reconnections are the lobby's and the minigame's alone (V9 counts those).
/// </remarks>
internal sealed class TienLenLoad(
    TienLenLoadOptions options, bool json, TimeSpan pingInterval, TimeSpan pongPatience, TimeSpan loginPatience, SocketConnector connector, RunStats stats)
{
    /// <summary>A stake's tile (QUICK_PLAY_WITH_BET): what a seated player's lobby keeps for it to read.</summary>
    internal const long TileCommand = TableWire.QuickPlayWithBet;

    /// <summary>How long a seat waits for a tile's answer or a join's: the client's overlay has no deadline, a run does.</summary>
    internal static readonly TimeSpan AnswerPatience = TimeSpan.FromSeconds(15);

    /// <summary>A seat stood up, refused, or between tables looks at the list this long before it taps a tile again.</summary>
    internal static readonly TimeSpan BackToTheList = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A "ready" whose echo has not come this long after it was sent is said again, and so is an owner's "start" that
    /// neither a deal nor words answered: the table drops one from a seat nobody is behind (TableActor.IsAlive: no ping
    /// within 12 s, a fresh socket counting as one from its opening) and says nothing (review FC2-2).
    /// </summary>
    internal static readonly TimeSpan SayAgain = TimeSpan.FromSeconds(3);

    /// <summary>
    /// A seat that sits alone this long — 4 to 8 s, drawn for each stay — leaves and taps the tile again, as a player does
    /// whom nobody joins: seats that join in the same instant may each open a table of their own (the run's ramp does
    /// that), and none of them would ever be joined.
    /// </summary>
    internal static readonly TimeSpan AloneLeast = TimeSpan.FromSeconds(4);

    private readonly ConcurrentBag<Task> _seats = [];
    private volatile bool _winding;
    private long _firstSeatAt;

    private TienLenLoadOptions Options => options;

    private RunStats Stats => stats;

    private TimeSpan PingInterval => pingInterval;

    private TimeSpan PongPatience => pongPatience;

    public bool Sits(int player) => options.Enabled && player < options.Players;

    /// <summary>The table size a seated player asks for.</summary>
    public int SeatsOf(int player) => options.FourEvery > 0 && player % options.FourEvery == options.FourEvery - 1 ? 4 : 2;

    /// <summary>The seated player <paramref name="player"/> plays from now on, its lobby read through <paramref name="lobby"/>.</summary>
    public Task Start(int player, PlayerCredentials credentials, Func<SimmsSocket?> lobby, CancellationToken stop)
    {
        var playing = PlayAsync(player, credentials, lobby, stop);
        _seats.Add(playing);
        return playing;
    }

    /// <summary>The run's end: no seat takes a table any more, every seat leaves — its round played out first.</summary>
    public async Task WindDownAsync()
    {
        _winding = true;
        try
        {
            await Task.WhenAll(_seats).WaitAsync(options.WindDown);
        }
        catch (TimeoutException)
        {
            // Still seated: cut off with the run. The database says what became of their tables.
            stats.Current.Tables.Missed("wind-down:late");
        }
    }

    /// <summary>
    /// The move a seat makes from its own view: <paramref name="hand"/> and what is on the table (null: it leads). Its lowest
    /// card when it leads; on a single, the lowest single of its hand that beats it; a pass otherwise. Legal by the rules
    /// (Combination.Beats), and never "a pass" when the seat leads.
    /// </summary>
    internal static Move Choose(CardSet hand, Combination? onTable)
    {
        if (hand.IsEmpty)
        {
            throw new ArgumentException("A seat to act holds cards.", nameof(hand));
        }

        if (onTable is null)
        {
            return Move.Play(CardSet.Of(hand.Lowest));
        }

        if (onTable.Kind == CombinationKind.SingleCard)
        {
            foreach (var card in hand)
            {
                if (Combination.Classify(CardSet.Of(card)) is { } single && single.Beats(onTable))
                {
                    return Move.Play(CardSet.Of(card));
                }
            }
        }

        return Move.Pass;
    }

    private async Task PlayAsync(int player, PlayerCredentials credentials, Func<SimmsSocket?> lobby, CancellationToken stop)
    {
        // Yield first: the player's lobby loop goes on at once.
        await Task.Yield();
        var seats = SeatsOf(player);
        try
        {
            await FirstTileAsync(player, stop);
            while (!_winding)
            {
                if (await TileAsync(lobby, seats, stop) is not var (roomId, slot))
                {
                    await PauseAsync(stop);
                    continue;
                }

                var path = $"/ws/cardgame-s{slot}{(json ? "-json" : "")}?token={credentials.WsToken}";
                await using var socket = await SitAsync(path, credentials.Signature, roomId, stop);
                if (socket is null)
                {
                    await PauseAsync(stop);
                    continue;
                }

                var table = new Table(this, socket, credentials.PlayerId, socket.TableId, stop);
                var ended = await table.PlayAsync();
                await socket.Socket.CloseAsync();
                if (ended == Ending.Left)
                {
                    return;
                }

                if (ended == Ending.Alone)
                {
                    stats.Current.Tables.Alone();
                }

                await PauseAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
        catch (Exception ex)
        {
            // Nothing ends a seat's loop unseen.
            stats.Current.Count("table.lost:" + ex.GetType().Name);
        }
    }

    /// <summary>The first tile of seated player <paramref name="player"/>: at its place in a stream of SeatsPerSecond (TienLenLoadOptions.SeatsPerSecond).</summary>
    private async Task FirstTileAsync(int player, CancellationToken stop)
    {
        Interlocked.CompareExchange(ref _firstSeatAt, Stopwatch.GetTimestamp(), 0);
        var wait = TimeSpan.FromSeconds(player / options.SeatsPerSecond) - Stopwatch.GetElapsedTime(Interlocked.Read(ref _firstSeatAt));
        if (wait > TimeSpan.Zero && !_winding)
        {
            await Task.Delay(wait, stop);
        }
    }

    /// <summary>Back at the list, a moment before the next tile: spread, as players are.</summary>
    private async Task PauseAsync(CancellationToken stop)
    {
        if (!_winding)
        {
            await Task.Delay(BackToTheList * (0.5 + Random.Shared.NextDouble()), stop);
        }
    }

    /// <summary>
    /// A stake's tile, as the client sends it (GamePlayManager.ts:161-173), on the player's lobby socket: the pool's number
    /// and the table server to join, or null — the lobby is reconnecting, the answer was words (counted), or none came.
    /// </summary>
    private async Task<(long RoomId, long Slot)?> TileAsync(Func<SimmsSocket?> lobby, int seats, CancellationToken stop)
    {
        if (lobby() is not { Ended: false } socket)
        {
            return null;
        }

        try
        {
            await socket.SendAsync(
                Frame(6, TableWire.Zone, TableWire.LobbyPlugin,
                    new JsonObject { ["cmd"] = TableWire.QuickPlayWithBet, ["gid"] = TienLenWire.GameId, ["aid"] = TableWire.Asset, ["b"] = options.Stake, ["Mu"] = seats }),
                stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            // The lobby broke under the send: its own loop reconnects it.
            return null;
        }

        var answer = await socket.WaitForAsync(frame => CmdOf(frame) == TableWire.QuickPlayWithBet, AnswerPatience, stop);
        if (answer is null)
        {
            if (!socket.Ended)
            {
                stats.Current.Count("table.tile.unanswered");
            }

            return null;
        }

        if (answer[1] is JsonObject payload && payload["ri"] is JsonObject room && Integer(room["rid"]) is { } roomId && Integer(room["sid"]) is { } slot)
        {
            return (roomId, slot);
        }

        // Words: busy, a game closed, a notice — the client shows them at the list.
        stats.Current.Tables.Missed("tile:words");
        return null;
    }

    /// <summary>The table server's path opened, the card-game zone logged in there, and the room joined; null otherwise.</summary>
    private async Task<SeatSocket?> SitAsync(string path, string signature, long roomId, CancellationToken stop)
    {
        SimmsSocket socket;
        try
        {
            socket = await SimmsSocket.OpenAsync(connector, path, json, stop, () => stats.Current.Count("frame.undecoded"));
        }
        catch (ConnectFailedException ex)
        {
            stats.Current.Tables.Missed("connect:" + ex.Kind);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            stats.Current.Tables.Missed("connect:" + ex.GetType().Name);
            return null;
        }

        var keep = false;
        try
        {
            await socket.SendAsync(Frame(1, TableWire.Zone, "", "", new JsonObject { ["info"] = "{}", ["signature"] = signature, ["pid"] = 4, ["subi"] = true }), stop);
            var loggedIn = await socket.WaitForAsync(frame => TypeOf(frame) == 1, loginPatience, stop);
            if (loggedIn is null || loggedIn.Count < 2 || loggedIn[1]?.GetValueKind() != System.Text.Json.JsonValueKind.True)
            {
                stats.Current.Tables.Missed(loggedIn is not null ? "login:refused" : socket.Ended ? "login:closed:" + CodeOf(socket) : "login:timeout");
                return null;
            }

            await socket.SendAsync(Frame(TableWire.JoinRoomRequest, TableWire.Zone, roomId, ""), stop);
            var joined = await socket.WaitForAsync(frame => TypeOf(frame) == TableWire.JoinRoomResponse, AnswerPatience, stop);
            if (joined is null || joined.Count < 4 || joined[1]?.GetValueKind() != System.Text.Json.JsonValueKind.True || Integer(joined[3]) is not { } tableId)
            {
                // Refused: with the host's words (TableWords), which say why — "busy" is not "seated elsewhere".
                stats.Current.Tables.Missed(joined is not null ? "join:refused:" + WordsOf(joined) : socket.Ended ? "join:closed:" + CodeOf(socket) : "join:timeout");
                return null;
            }

            stats.Current.Tables.Joined();
            keep = true;
            return new SeatSocket(socket, tableId);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            stats.Current.Tables.Missed("login:broken");
            return null;
        }
        finally
        {
            if (!keep)
            {
                await socket.CloseAsync();
                await socket.DisposeAsync();
            }
        }
    }

    private static JsonArray Frame(params JsonNode?[] items) => [.. items];

    private static long? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var integer) ? integer : null;

    private static long? TypeOf(JsonArray frame) => frame.Count > 0 ? Integer(frame[0]) : null;

    /// <summary>[3, false, 0, 0, words]: the words of a refused join ("none" when it carries none).</summary>
    private static string WordsOf(JsonArray refused) =>
        refused.Count > 4 && refused[4] is JsonValue value && value.TryGetValue<string>(out var words) && words.Length > 0 ? words : "none";

    /// <summary>[5,{cmd,…}]: the payload's cmd.</summary>
    internal static long? CmdOf(JsonArray frame) =>
        frame.Count > 1 && Integer(frame[0]) == TableWire.ExtensionResponse && frame[1] is JsonObject payload ? Integer(payload["cmd"]) : null;

    private static string CodeOf(SimmsSocket socket) =>
        socket.CloseStatus is { } status ? ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";

    /// <summary>How a seat's stay at a table ended.</summary>
    private enum Ending
    {
        /// <summary>It asked to leave (the run's end) and was let go.</summary>
        Left,

        /// <summary>The server stood it up: its words, then back to the list.</summary>
        StoodUp,

        /// <summary>It sat alone and left, back to the list.</summary>
        Alone,

        /// <summary>Its socket ended while it sat there, unasked.</summary>
        Lost,
    }

    /// <summary>A table server's socket logged in and seated at <see cref="TableId"/>.</summary>
    private sealed class SeatSocket(SimmsSocket socket, long tableId) : IAsyncDisposable
    {
        public SimmsSocket Socket { get; } = socket;

        public long TableId { get; } = tableId;

        public ValueTask DisposeAsync() => Socket.DisposeAsync();
    }

    /// <summary>
    /// One seat's stay at one table: every frame of its socket read in order, the seat's own model of the table and of the
    /// round kept from them (the client's: TienLenFullScreenGameView.ts), and what the seat does when its turn comes —
    /// after it thinks, so a frame is never answered in the same instant. The socket pings as the client's does.
    /// </summary>
    private sealed class Table(TienLenLoad load, SeatSocket seat, long playerId, long tableId, CancellationToken stop)
    {
        private readonly SimmsSocket _socket = seat.Socket;
        private readonly string _me = TableWire.Uid(playerId);
        private readonly SeatModel _model = new(TableWire.Uid(playerId));
        private long _dueAt;
        private long _moveSentAt;
        private long _startSentAt;
        private long _readySentAt;
        private long _lastStartAt;
        private bool _leaveSent;
        private bool _leavingAlone;
        private long _aloneSince;
        private readonly TimeSpan _alonePatience = AloneLeast * (1 + Random.Shared.NextDouble());

        private RunStats Stats => load.Stats;

        public async Task<Ending> PlayAsync()
        {
            using var pinging = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var ping = PingAsync(pinging.Token);
            try
            {
                return await ReadAsync();
            }
            finally
            {
                await pinging.CancelAsync();
                await ping;
            }
        }

        private async Task<Ending> ReadAsync()
        {
            while (true)
            {
                Schedule();
                var wait = _dueAt == 0 ? TimeSpan.FromSeconds(1) : Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), _dueAt);
                var frame = wait > TimeSpan.Zero ? await _socket.WaitForAsync(_ => true, wait, stop) : null;
                if (frame is null)
                {
                    if (_socket.Ended)
                    {
                        if (_leaveSent)
                        {
                            return Ending.Left;
                        }

                        Stats.Current.Count("table.lost:" + CodeOf(_socket));
                        return Ending.Lost;
                    }

                    if (_dueAt != 0 && Stopwatch.GetTimestamp() >= _dueAt)
                    {
                        _dueAt = 0;
                        await ActAsync();
                    }

                    continue;
                }

                if (Handle(frame) is { } ending)
                {
                    return ending;
                }
            }
        }

        /// <summary>A frame of the table, into the seat's model; an ending when the seat's stay is over.</summary>
        private Ending? Handle(JsonArray frame)
        {
            var now = Stopwatch.GetTimestamp();
            if (TypeOf(frame) == TableWire.LeaveRoomResponse)
            {
                var accepted = frame.Count > 1 && frame[1]?.GetValueKind() == System.Text.Json.JsonValueKind.True;
                if (_leaveSent)
                {
                    if (accepted && _leavingAlone)
                    {
                        return Ending.Alone;
                    }

                    if (accepted)
                    {
                        Stats.Current.Tables.Left();
                        return Ending.Left;
                    }

                    // "Bạn không thể rời phòng khi đang chơi": dealt in a round still being played — it asks again after it.
                    _leaveSent = false;
                    return null;
                }

                if (accepted)
                {
                    // Stood up by the server with its words: its table closed (a retiring slot), or the seat was removed.
                    Stats.Current.Tables.StoodUp();
                    return Ending.StoodUp;
                }

                return null;
            }

            if (frame.Count < 2 || frame[1] is not JsonObject payload || CmdOf(frame) is not { } cmd)
            {
                return null;
            }

            switch (cmd)
            {
                case TableWire.Snapshot:
                    _model.Snapshot(payload);
                    break;
                case TableWire.SeatChange:
                    _model.SeatChanged(payload);
                    break;
                case TableWire.OwnerChange:
                    _model.OwnerChanged(payload);
                    break;
                case TableWire.Ready:
                    _model.Ready(payload);
                    break;
                case TienLenWire.Deal:
                    _model.Deal(payload);
                    _readySentAt = 0;
                    if (_startSentAt != 0 && _model.Dealt)
                    {
                        Stats.Current.Tables.Deal.Record(Stopwatch.GetElapsedTime(_startSentAt, now));
                    }

                    _startSentAt = 0;
                    break;
                case TienLenWire.Move:
                    if (_model.Moved(payload) && _moveSentAt != 0)
                    {
                        Stats.Current.Tables.Move.Record(Stopwatch.GetElapsedTime(_moveSentAt, now));
                        _moveSentAt = 0;
                    }

                    break;
                case TienLenWire.Finish:
                    var (finisher, counted) = _model.Finished(payload);
                    _readySentAt = 0;
                    if (finisher && _moveSentAt != 0)
                    {
                        Stats.Current.Tables.Finish.Record(Stopwatch.GetElapsedTime(_moveSentAt, now));
                    }

                    if (counted)
                    {
                        Stats.Current.Tables.RoundEnded();
                    }

                    _moveSentAt = 0;
                    break;
                case TableWire.Error:
                    if (_moveSentAt != 0)
                    {
                        _moveSentAt = 0;
                        // After a resume the seat does not know who played what is on the table: its next move leads.
                        if (_model.Unsure)
                        {
                            _model.Lead();
                        }
                        else
                        {
                            Stats.Current.Count("table.move.refused");
                        }
                    }
                    else if (_startSentAt != 0)
                    {
                        _startSentAt = 0;
                        Stats.Current.Tables.StartRefused();
                    }

                    break;
            }

            return null;
        }

        /// <summary>What the seat would do now, and when: after it thinks — or at once, when it leaves.</summary>
        private void Schedule()
        {
            if (_dueAt != 0 || Wanted() is not { } wanted)
            {
                return;
            }

            var think = wanted == Act.Leave ? TimeSpan.Zero
                : load.Options.ThinkLeast + ((load.Options.ThinkMost - load.Options.ThinkLeast) * Random.Shared.NextDouble());
            _dueAt = Stopwatch.GetTimestamp() + (long)(think.TotalSeconds * Stopwatch.Frequency) + 1;
        }

        private Act? Wanted()
        {
            if (load._winding && !_leaveSent && !(_model.Dealt && _model.Playing))
            {
                return Act.Leave;
            }

            if (_model.Dealt && _model.Playing && _model.Turn == _me && _moveSentAt == 0)
            {
                return Act.Move;
            }

            if (load._winding || _leaveSent)
            {
                return null;
            }

            if (_model.Alone && !_model.Playing)
            {
                _aloneSince = _aloneSince == 0 ? Stopwatch.GetTimestamp() : _aloneSince;
                if (Stopwatch.GetElapsedTime(_aloneSince) >= _alonePatience)
                {
                    return Act.LeaveAlone;
                }
            }
            else
            {
                _aloneSince = 0;
            }

            if (_model.Owner != _me && !(_model.Dealt && _model.Playing) && !_model.ReadyEchoed
                && (_readySentAt == 0 || Stopwatch.GetElapsedTime(_readySentAt) >= SayAgain))
            {
                return Act.Ready;
            }

            if (_startSentAt != 0 && Stopwatch.GetElapsedTime(_startSentAt) >= SayAgain)
            {
                // Neither a deal nor words: the start was dropped.
                _startSentAt = 0;
            }

            if (_model.Owner == _me && !_model.Playing && _startSentAt == 0 && _model.OthersReady
                && Stopwatch.GetElapsedTime(_lastStartAt) >= TimeSpan.FromSeconds(2))
            {
                return Act.Start;
            }

            return null;
        }

        private async Task ActAsync()
        {
            try
            {
                switch (Wanted())
                {
                    case Act.Leave:
                    case Act.LeaveAlone:
                        _leaveSent = true;
                        _leavingAlone = !load._winding;
                        await _socket.SendAsync(Frame(TableWire.LeaveRoomRequest, TableWire.Zone, tableId), stop);
                        break;
                    case Act.Move:
                        var move = Choose(_model.Hand, _model.OnTable);
                        _moveSentAt = Stopwatch.GetTimestamp();
                        Stats.Current.Tables.MoveSent();
                        await _socket.SendAsync(
                            move.IsPass
                                ? Room(TienLenWire.Pass, [])
                                : Room(TienLenWire.Play, new JsonObject { ["cs"] = new JsonArray([.. move.Cards.Select(card => (JsonNode)card.Code)]) }),
                            stop);
                        break;
                    case Act.Ready:
                        _readySentAt = Stopwatch.GetTimestamp();
                        await _socket.SendAsync(Room(TableWire.Ready, []), stop);
                        break;
                    case Act.Start:
                        _startSentAt = _lastStartAt = Stopwatch.GetTimestamp();
                        await _socket.SendAsync(Room(TableWire.Ready, []), stop);
                        break;
                }
            }
            catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
            {
                // The socket broke under the send: its end is read next.
            }
        }

        private JsonArray Room(long command, JsonObject body)
        {
            body["cmd"] = command;
            return Frame(TableWire.RoomPluginRequest, TableWire.Zone, tableId, body);
        }

        /// <summary>The client's ping loop on its table socket: what keeps a seat "somebody is behind it" (TablePolicy.AliveWithin).</summary>
        private async Task PingAsync(CancellationToken cancellationToken)
        {
            long id = 1;
            try
            {
                while (!_socket.Ended)
                {
                    // The first at once, as the client's loop starts with its socket.
                    if (id > 1)
                    {
                        await Task.Delay(load.PingInterval, cancellationToken);
                    }

                    await _socket.SendPingAsync(++id, cancellationToken);
                    if (!await _socket.WaitForPongAsync(id, load.PongPatience, cancellationToken) && !_socket.Ended)
                    {
                        Stats.Current.Count("table.ping.timeout");
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || LoadRun.BrokeUnder(ex, cancellationToken))
            {
                // The stay is over, or the socket broke: the reader sees its end.
            }
        }

        private enum Act
        {
            Leave,
            LeaveAlone,
            Move,
            Ready,
            Start,
        }
    }
}

/// <summary>
/// One seat's model of its table and of the round, from the frames alone, as the client keeps it: who sits and who owns
/// the table (202, 200, 203), whose "ready" it has read (5), its own hand (250), what is on the table and whose turn it is
/// (251) — a trick is over when the turn comes back to the seat that played last: everybody else passed. A resume (202
/// with <c>re: 1</c>) gives the hand and the turn but not who played what is on the table: the model is then
/// <see cref="Unsure"/> until the next trick.
/// </summary>
internal sealed class SeatModel(string me)
{
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);
    private string? _lastPlayer;

    public string? Owner { get; private set; }

    /// <summary>A round is being played at the table (from its deal to its 252).</summary>
    public bool Playing { get; private set; }

    /// <summary>The seat was dealt into the round being played.</summary>
    public bool Dealt { get; private set; }

    public CardSet Hand { get; private set; }

    public Combination? OnTable { get; private set; }

    public string? Turn { get; private set; }

    /// <summary>The seat's own "ready" came back to it since the last deal: the table took it.</summary>
    public bool ReadyEchoed { get; private set; }

    /// <summary>After a resume: what is on the table was played by a seat this model does not know.</summary>
    public bool Unsure { get; private set; }

    /// <summary>Nobody else sits at the table.</summary>
    public bool Alone => _others.Count == 0;

    /// <summary>Every other seat at the table said "ready" since the last deal, and there is one at least.</summary>
    public bool OthersReady => _others.Count > 0 && _others.IsSubsetOf(_ready);

    public void Snapshot(JsonObject payload)
    {
        _others.Clear();
        _ready.Clear();
        Turn = null;
        foreach (var row in (payload["ps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Text(row["uid"]) is not { } uid)
            {
                continue;
            }

            if (row["C"]?.GetValueKind() == System.Text.Json.JsonValueKind.True)
            {
                Owner = uid;
            }

            if (uid == me)
            {
                if (row["cs"] is JsonArray cards)
                {
                    Hand = Cards(cards);
                }
            }
            else
            {
                _others.Add(uid);
                if (row["r"]?.GetValueKind() == System.Text.Json.JsonValueKind.True)
                {
                    _ready.Add(uid);
                }
            }

            if (Integer(row["pS"]) == (long)TienLenSeatStatus.ToAct)
            {
                Turn = uid;
            }
        }

        Playing = Integer(payload["gS"]) == (long)TablePhase.Playing;
        if (Integer(payload["re"]) == 1 && Playing)
        {
            // A resume: the seat's hand, the play on the table (ldc), the seat to act.
            Dealt = true;
            OnTable = payload["ldc"] is JsonArray onTable && onTable.Count > 0 ? Combination.Classify(Cards(onTable)) : null;
            _lastPlayer = null;
            Unsure = OnTable is not null;
        }
        else
        {
            Dealt = false;
        }
    }

    public void SeatChanged(JsonObject payload)
    {
        if (payload["p"] is not JsonObject seat || Text(seat["uid"]) is not { } uid || uid == me)
        {
            return;
        }

        if (Integer(payload["t"]) == 2)
        {
            _others.Remove(uid);
            _ready.Remove(uid);
            return;
        }

        _others.Add(uid);
        if (seat["C"]?.GetValueKind() == System.Text.Json.JsonValueKind.True)
        {
            Owner = uid;
        }
    }

    public void OwnerChanged(JsonObject payload) => Owner = Text(payload["uid"]) ?? Owner;

    public void Ready(JsonObject payload)
    {
        if (Text(payload["uid"]) is not { } uid)
        {
            return;
        }

        if (uid == me)
        {
            ReadyEchoed = true;
        }
        else
        {
            _ready.Add(uid);
        }
    }

    public void Deal(JsonObject payload)
    {
        Playing = true;
        _ready.Clear();
        ReadyEchoed = false;
        Dealt = payload["cs"] is JsonArray cards && cards.Count > 0;
        Hand = Dealt ? Cards((JsonArray)payload["cs"]!) : CardSet.Empty;
        Turn = payload["tP"] is JsonObject first ? Text(first["uid"]) : null;
        OnTable = null;
        _lastPlayer = null;
        Unsure = false;
    }

    /// <summary>A 251; true when it is the seat's own move.</summary>
    public bool Moved(JsonObject payload)
    {
        // A seat that watches the round reads its moves and no deal: a round is on.
        Playing = true;
        var played = payload["fP"] as JsonObject;
        var uid = played is null ? null : Text(played["uid"]);
        if (played is not null && Integer(played["pS"]) == 1 && played["dCs"] is JsonArray codes)
        {
            var cards = Cards(codes);
            OnTable = Combination.Classify(cards);
            _lastPlayer = uid;
            Unsure = false;
            if (uid == me)
            {
                Hand = Hand.Except(cards);
            }
        }

        Turn = payload["tP"] is JsonObject next ? Text(next["uid"]) : null;
        if (Turn is not null && Turn == _lastPlayer)
        {
            // Everybody else passed: the trick is over, and its winner leads.
            OnTable = null;
        }

        return uid == me;
    }

    /// <summary>A 252: whether the seat went out (its own last play), and whether it counts the round — once a round, by its winner.</summary>
    public (bool Finisher, bool Counted) Finished(JsonObject payload)
    {
        Playing = false;
        Dealt = false;
        Turn = null;
        OnTable = null;
        ReadyEchoed = false;
        if (payload["fP"] is JsonObject last)
        {
            var finisher = Text(last["uid"]) == me;
            return (finisher, finisher);
        }

        // An instant win: no play, the winner's row carries whR.
        var won = (payload["ps"] as JsonArray ?? []).OfType<JsonObject>().Any(row => Text(row["uid"]) == me && row["whR"] is not null);
        return (false, won);
    }

    /// <summary>A move refused after a resume: the seat leads from now on.</summary>
    public void Lead()
    {
        OnTable = null;
        Unsure = false;
    }

    private static CardSet Cards(JsonArray codes)
    {
        var cards = CardSet.Empty;
        foreach (var code in codes)
        {
            if (Integer(code) is { } value and >= 0 and < Card.DeckSize)
            {
                cards = cards.Union(CardSet.Of(new Card((int)value)));
            }
        }

        return cards;
    }

    private static long? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var integer) ? integer : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
