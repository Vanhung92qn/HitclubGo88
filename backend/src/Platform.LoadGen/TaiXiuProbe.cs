using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.LoadGen;

/// <summary>
/// The Tài Xỉu probe's schedule and patience (<see cref="TaiXiuProbe"/>). Defaults: the lead's points
/// (docs/THIET-KE-BOT-CHUNG.md §3.2, step 3: 1, 10 and 70 million at 15 s, 5 s and 2 s before the close, a few rounds each)
/// and the client's timings.
/// </summary>
internal sealed record TaiXiuProbeOptions
{
    /// <summary>Every offset with every amount: 15 s, 5 s and 2 s before the close, each with 1, 10 and 70 million.</summary>
    public static readonly IReadOnlyList<ProbePoint> DefaultPoints =
    [
        new(TimeSpan.FromSeconds(15), 1_000_000),
        new(TimeSpan.FromSeconds(15), 10_000_000),
        new(TimeSpan.FromSeconds(15), 70_000_000),
        new(TimeSpan.FromSeconds(5), 1_000_000),
        new(TimeSpan.FromSeconds(5), 10_000_000),
        new(TimeSpan.FromSeconds(5), 70_000_000),
        new(TimeSpan.FromSeconds(2), 1_000_000),
        new(TimeSpan.FromSeconds(2), 10_000_000),
        new(TimeSpan.FromSeconds(2), 70_000_000),
    ];

    public const int DefaultRoundsPerPoint = 3;

    /// <summary>The most a number on the wire may be (CLAUDE.md §3.2, rule 13: the client is JavaScript).</summary>
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    /// <summary>Each point: how long before betting closes, by the client's count, and how many coins.</summary>
    public IReadOnlyList<ProbePoint> Points { get; init; } = DefaultPoints;

    /// <summary>The rounds each point is bet in: that many passes through the points (<see cref="Schedule"/>).</summary>
    public int RoundsPerPoint { get; init; } = DefaultRoundsPerPoint;

    /// <summary>JSON text frames on the -json endpoints (?useCardGameWSJson / ?useWSJson) instead of MessagePack.</summary>
    public bool Json { get; init; }

    /// <summary>The client pings 5 s after the last pong (GameNetworkReconnectHandler.ts:67-85) …</summary>
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>… and gives the pong 5 s.</summary>
    public TimeSpan PongPatience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a LogIn — and the lobby's cmd 100 after its [1,true] — may take.</summary>
    public TimeSpan LoginPatience { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The longest the probe waits for a newer round (one comes every 65 s in production): past it, the game is closed or the
    /// socket is told nothing, and the run stops, failed — never waits forever.
    /// </summary>
    public TimeSpan RoundPatience { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>--points, --rounds-per-point and --codec; every mistake an <see cref="ArgumentException"/> naming the argument.</summary>
    public static TaiXiuProbeOptions From(Arguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var options = new TaiXiuProbeOptions
        {
            Points = arguments.Has("points") ? ParsePoints(arguments.Text("points")) : DefaultPoints,
            RoundsPerPoint = arguments.Int("rounds-per-point", DefaultRoundsPerPoint),
            Json = arguments.Text("codec", "msgpack") switch
            {
                "msgpack" => false,
                "json" => true,
                var other => throw new ArgumentException($"--codec: '{other}' is not msgpack or json."),
            },
        };
        options.Validate();
        return options;
    }

    /// <summary>
    /// <c>OFFSET:AMOUNT,…</c>: a time before the close as every duration of the load generator is written (250ms, 15s) and a
    /// whole number of coins — <c>15s:1000000,2s:70000000</c>.
    /// </summary>
    public static IReadOnlyList<ProbePoint> ParsePoints(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var points = new List<ProbePoint>();
        foreach (var item in text.Split(','))
        {
            var parts = item.Split(':');
            var offset = TimeSpan.Zero;
            if (parts.Length == 2)
            {
                try
                {
                    offset = Arguments.Parse(["--offset", parts[0]]).Duration("offset");
                }
                catch (ArgumentException)
                {
                    // Not a duration: refused below, as the whole point.
                }
            }

            if (offset <= TimeSpan.Zero || !long.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
                || amount is < 1 or > MaxSafeInteger)
            {
                throw new ArgumentException($"--points: '{item}' is not OFFSET:AMOUNT, a time before the close and a whole number of coins (like 15s:1000000).");
            }

            points.Add(new ProbePoint(offset, amount));
        }

        return points;
    }

    public void Validate()
    {
        if (Points.Count == 0 || Points.Any(p => p.Offset <= TimeSpan.Zero || p.Amount is < 1 or > MaxSafeInteger))
        {
            throw new ArgumentException("Tài Xỉu probe: one point at least, each a positive time before the close and 1 to 2^53 - 1 coins.");
        }

        if (RoundsPerPoint < 1)
        {
            throw new ArgumentException($"--rounds-per-point: {RoundsPerPoint} is not 1 or more.");
        }

        if (PingInterval <= TimeSpan.Zero || PongPatience <= TimeSpan.Zero || LoginPatience <= TimeSpan.Zero || RoundPatience <= TimeSpan.Zero)
        {
            throw new ArgumentException("Tài Xỉu probe: positive ping interval and patience.");
        }
    }

    /// <summary>
    /// The bets in the order they are placed, one round each: a pass through the points in the order given, then the next
    /// pass — interleaved, so that every point is measured across the whole run, not in a stretch of it of its own (the room
    /// and the pools' settings change with the hour).
    /// </summary>
    public IReadOnlyList<PlannedBet> Schedule()
    {
        var plan = new List<PlannedBet>(Points.Count * RoundsPerPoint);
        for (var pass = 1; pass <= RoundsPerPoint; pass++)
        {
            for (var point = 0; point < Points.Count; point++)
            {
                plan.Add(new PlannedBet(point + 1, pass, Points[point].Offset, Points[point].Amount));
            }
        }

        return plan;
    }
}

/// <summary>The probe's player: its name, for the report, and the live credentials of its sockets, which nothing prints.</summary>
internal sealed record ProbePlayer(string Username, string WsToken, string Signature)
{
    /// <summary>The name only: <see cref="object.ToString"/> of a record would print every field.</summary>
    public override string ToString() => $"ProbePlayer {{ Username = {Username} }}";
}

/// <summary>Why the probe stopped before the end of its schedule: a login or a socket that failed, or no round.</summary>
internal sealed class ProbeFailedException(string reason) : Exception(reason);

/// <summary>
/// The Tài Xỉu pool coverage probe (docs/THIET-KE-BOT-CHUNG.md §3.2, steps 3 and 4): ONE player, as the client is — its
/// lobby socket logged in and told its balance (cmd 100, then cmd 310: one asked for at every round, as the client asks),
/// its minigame socket logged in and subscribed (1005, 10001), both pinging as the client pings — bets the schedule
/// (<see cref="TaiXiuProbeModel"/>): each planned bet its offset before the close, by the client's count, on the side the
/// room shows heavier then, never more than the balance the lobby was told; and reports each bet's answer, its round's refund
/// and the share of it the other side matched. A late bet on the heavier side is the first the balancing refunds (it refunds
/// from the last bet back): what matches it is the pools' leaning against the room (CrowdPlan.Counter), or nothing. Nothing is
/// retried: a socket that ends ends the run, failed, with what it measured so far.
/// </summary>
internal sealed class TaiXiuProbe(TaiXiuProbeOptions options, SocketConnector connector, TimeProvider time, TextWriter output)
{
    /// <summary>The loop looks at its sockets and the game's stillness at least this often while nothing arrives.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan MinWait = TimeSpan.FromMilliseconds(1);

    // The balance the lobby was told last: cmd 100 at its login, then every cmd 310 — an answer or a push.
    private long _balance;
    private long _undecoded;

    /// <param name="origin">Where the sockets go, for the report.</param>
    /// <exception cref="ArgumentException">A point's offset is not within the betting time the server tells.</exception>
    public async Task<ProbeReport> RunAsync(ProbePlayer player, string origin, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(player);
        options.Validate();
        var startedAt = time.GetUtcNow();
        var model = new TaiXiuProbeModel(options.Schedule());
        string? failure = null;
        var cutShort = false;
        SimmsSocket? lobby = null;
        SimmsSocket? miniGame = null;
        using var pinging = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var pings = new List<Task>();
        try
        {
            lobby = await LogInLobbyAsync(player, stop);
            pings.Add(PingAsync(lobby, pinging.Token));
            miniGame = await LogInMiniGameAsync(player, stop);
            pings.Add(PingAsync(miniGame, pinging.Token));
            await PlayAsync(model, lobby, miniGame, stop);
        }
        catch (ProbeFailedException ex)
        {
            failure = ex.Message;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopped (docker stop, Ctrl+C): what was measured is reported, the run cut short.
            cutShort = true;
        }
        finally
        {
            await pinging.CancelAsync();
            await Task.WhenAll(pings);
            await CloseAsync(miniGame);
            await CloseAsync(lobby);
        }

        return new ProbeReport(
            startedAt,
            time.GetUtcNow(),
            new ProbeSettings(origin, player.Username, options.Json, options.RoundsPerPoint, model.BettingMilliseconds),
            Completed: failure is null && !cutShort && model.Finished,
            failure,
            cutShort,
            model.Strays,
            Interlocked.Read(ref _undecoded),
            model.Bets,
            ProbePointSummary.Of(options.Points, options.RoundsPerPoint, model.Bets));
    }

    /// <summary>
    /// The schedule, frame by frame: every frame received is read before anything is decided on it; a bet due is placed —
    /// or skipped, above the balance — and sent; at each round the lobby is asked for the balance. Returns when every
    /// planned bet is placed or skipped and its round has ended.
    /// </summary>
    private async Task PlayAsync(TaiXiuProbeModel model, SimmsSocket lobby, SimmsSocket miniGame, CancellationToken stop)
    {
        var origin = time.GetTimestamp();
        var opened = 0;
        var weighed = false;
        while (true)
        {
            while (miniGame.TryTake(out var queued))
            {
                Tell(model.Read(queued, time.GetElapsedTime(origin)));
            }

            if (!weighed && model.BettingMilliseconds is { } betting)
            {
                // A point no round has time for would never be bet on: told now, not after waiting forever.
                weighed = true;
                var late = options.Points.FirstOrDefault(p => p.Offset >= TimeSpan.FromMilliseconds(betting));
                if (late.Offset > TimeSpan.Zero)
                {
                    throw new ArgumentException($"--points: {late.Offset.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s before the close is not within the {betting} ms a round takes bets.");
                }
            }

            if (model.RoundsOpened != opened)
            {
                // The client asks its lobby for the balance at every round (TaiXiuGameView.ts:446): the one the next bet is held to.
                opened = model.RoundsOpened;
                await RefreshAsync(lobby, stop);
            }

            if (model.Finished)
            {
                return;
            }

            if (miniGame.Ended || lobby.Ended)
            {
                // A socket queues every frame it received before it ends: those that came since the take above — an answer
                // just ahead of the close — are read before the run fails, so its report keeps them.
                while (miniGame.TryTake(out var last))
                {
                    Tell(model.Read(last, time.GetElapsedTime(origin)));
                }

                var (zone, socket) = miniGame.Ended ? ("minigame", miniGame) : ("lobby", lobby);
                throw new ProbeFailedException($"{zone}: closed:{LoadRun.CodeOf(socket)}");
            }

            var now = time.GetElapsedTime(origin);
            if (now - model.RoundSeenAt > options.RoundPatience)
            {
                throw new ProbeFailedException($"no.round: none newer than #{model.Sid} for {options.RoundPatience.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s");
            }

            if (model.DueAt is { } due && now >= due)
            {
                var bet = model.Place(now, time.GetUtcNow(), Interlocked.Read(ref _balance));
                if (bet.Answer == ProbeAnswer.Insufficient)
                {
                    Tell(bet);
                }
                else
                {
                    await SendAsync(miniGame, bet, stop);
                }

                continue;
            }

            var wait = model.DueAt is { } next ? next - now : MaxWait;
            wait = wait < MinWait ? MinWait : wait > MaxWait ? MaxWait : wait;
            if (await miniGame.WaitForAsync(static _ => true, wait, stop) is { } received)
            {
                Tell(model.Read(received, time.GetElapsedTime(origin)));
            }
        }
    }

    /// <summary>
    /// The lobby: logged in, and its balance read from the cmd 100 that follows [1,true] (ServerFrames.UserInfo); from then on
    /// every cmd 310 it is sent — the answer to a refresh, or a push when the ledger moves — is the balance.
    /// </summary>
    private async Task<SimmsSocket> LogInLobbyAsync(ProbePlayer player, CancellationToken stop)
    {
        var path = (options.Json ? "/ws/cardgame-json" : "/ws/cardgame") + "?token=" + player.WsToken;
        var socket = await OpenAsync("lobby", path, LoadRun.LobbyLogIn(player.Signature), stop);
        var keep = false;
        try
        {
            var info = await socket.WaitForAsync(f => LoadRun.TypeOf(f) == ServerFrame.ExtensionResponse && LoadRun.CmdOf(f) == 100, options.LoginPatience, stop);
            if (info is null || LoadRun.GoldOf(info) is not { } gold)
            {
                throw new ProbeFailedException(socket.Ended ? $"lobby: closed:{LoadRun.CodeOf(socket)} before its balance" : "lobby: no balance (cmd 100) after the login");
            }

            Interlocked.Exchange(ref _balance, gold);
            socket.Observe((in ServerFrame frame) =>
            {
                if (frame.Cmd == TaiXiuLoad.RefreshMoney && frame.Gold is { } told)
                {
                    Interlocked.Exchange(ref _balance, told);
                }
            });
            keep = true;
            return socket;
        }
        finally
        {
            if (!keep)
            {
                await socket.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// The minigame: logged in, then what the client sends after every minigame [1,true] (MiniGameNodeController.ts:831) — the
    /// subscription, whose snapshot tells the round shown, its betting time and its totals. Its frames are read in full, in
    /// order, by <see cref="PlayAsync"/>.
    /// </summary>
    private async Task<SimmsSocket> LogInMiniGameAsync(ProbePlayer player, CancellationToken stop)
    {
        var path = (options.Json ? "/ws/minigame-json" : "/ws/minigame") + "?token=" + player.WsToken;
        var socket = await OpenAsync("minigame", path, LoadRun.MiniGameLogIn(player.Signature), stop);
        var keep = false;
        try
        {
            await socket.SendAsync(new JsonArray(6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject { ["cmd"] = TaiXiuClassicWire.Subscribe }), stop);
            await socket.SendAsync(new JsonArray(6, TaiXiuClassicWire.Zone, "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }), stop);
            keep = true;
            return socket;
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            throw new ProbeFailedException($"minigame: closed:{LoadRun.CodeOf(socket)} after its login");
        }
        finally
        {
            if (!keep)
            {
                await socket.DisposeAsync();
            }
        }
    }

    /// <summary>A socket opened and logged in; any failure a <see cref="ProbeFailedException"/> naming the zone and the kind.</summary>
    private async Task<SimmsSocket> OpenAsync(string zone, string pathAndQuery, JsonArray logIn, CancellationToken stop)
    {
        SimmsSocket socket;
        try
        {
            socket = await SimmsSocket.OpenAsync(connector, pathAndQuery, options.Json, stop, () => Interlocked.Increment(ref _undecoded));
        }
        catch (ConnectFailedException ex)
        {
            throw new ProbeFailedException($"{zone}: connect.failed:{ex.Kind}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            throw new ProbeFailedException($"{zone}: connect.failed:{ex.GetType().Name}");
        }

        var keep = false;
        try
        {
            await socket.SendAsync(logIn, stop);
            var answer = await socket.WaitForAsync(f => LoadRun.TypeOf(f) == 1, options.LoginPatience, stop);
            if (answer is null)
            {
                throw new ProbeFailedException(socket.Ended ? $"{zone}: login.closed:{LoadRun.CodeOf(socket)}" : $"{zone}: login.timeout");
            }

            if (answer.Count < 2 || answer[1]?.GetValueKind() != JsonValueKind.True)
            {
                // [1,false,0,"","","<why>"] (docs/HOP-DONG-DANG-NHAP.md §4.2).
                var why = answer.Count > 5 && answer[5] is JsonValue reason && reason.TryGetValue<string>(out var text) ? ": " + text : "";
                throw new ProbeFailedException($"{zone}: login.refused{why}");
            }

            keep = true;
            return socket;
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            throw new ProbeFailedException($"{zone}: login.closed:{LoadRun.CodeOf(socket)}");
        }
        finally
        {
            if (!keep)
            {
                await socket.DisposeAsync();
            }
        }
    }

    /// <summary>[6,"MiniGame","taixiuPlugin",{cmd:1000,b,aid:1,sid,eid}] (TaiXiuGameView.ts:327-347).</summary>
    private static async Task SendAsync(SimmsSocket miniGame, ProbeBet bet, CancellationToken stop)
    {
        var frame = new JsonArray(6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject
        {
            ["cmd"] = TaiXiuClassicWire.Bet,
            ["b"] = bet.Amount,
            ["aid"] = TaiXiuClassicWire.Asset,
            ["sid"] = bet.Sid,
            ["eid"] = (int)bet.Side,
        });
        try
        {
            await miniGame.SendAsync(frame, stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            throw new ProbeFailedException($"minigame: closed:{LoadRun.CodeOf(miniGame)} under the bet of #{bet.Sid}");
        }
    }

    /// <summary>cmd 310 on the lobby socket (GamePlayManager.ts:465-473). A lobby that broke under it is seen ended by the loop.</summary>
    private static async Task RefreshAsync(SimmsSocket lobby, CancellationToken stop)
    {
        try
        {
            await lobby.SendAsync(new JsonArray(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = TaiXiuLoad.RefreshMoney }), stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            // The loop sees the lobby ended.
        }
    }

    /// <summary>The client's loop: a ping 5 s after each pong (or after its patience ran out), until the socket ends.</summary>
    private async Task PingAsync(SimmsSocket socket, CancellationToken stop)
    {
        long id = 1;
        try
        {
            while (!socket.Ended)
            {
                await Task.Delay(options.PingInterval, time, stop);
                id++;
                await socket.SendPingAsync(id, stop);
                await socket.WaitForPongAsync(id, options.PongPatience, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop))
        {
            // The socket broke: the loop sees it ended.
        }
    }

    private static async Task CloseAsync(SimmsSocket? socket)
    {
        if (socket is null)
        {
            return;
        }

        try
        {
            await socket.CloseAsync();
        }
        finally
        {
            await socket.DisposeAsync();
        }
    }

    /// <summary>A line for each bet once nothing more will be told of it: a run of half an hour says how it goes.</summary>
    private void Tell(ProbeBet? bet)
    {
        if (bet is not null)
        {
            output.WriteLine(Describe(bet));
        }
    }

    internal static string Describe(ProbeBet bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        var head = string.Create(CultureInfo.InvariantCulture,
            $"pass {bet.Pass} point {bet.Point} ({bet.OffsetMs / 1000.0:0.###} s, {bet.Amount}) #{bet.Sid} on {(bet.Side == ProbeSide.Tai ? "tai" : "xiu")} (tai {bet.TaiTotal} / xiu {bet.XiuTotal}): ");
        if (bet.Answer == ProbeAnswer.Insufficient)
        {
            return head + string.Create(CultureInfo.InvariantCulture, $"not sent, above the balance {bet.Balance}");
        }

        var answer = bet.Answer switch
        {
            ProbeAnswer.Refused => $"refused ({bet.Refusal})",
            ProbeAnswer.Unanswered => "unanswered",
            ProbeAnswer.Snapshot => "answered by a snapshot",
            _ => "taken",
        };
        var timing = bet.AnswerMs is { } took
            ? string.Create(CultureInfo.InvariantCulture, $" in {took:0} ms, {bet.AnsweredBeforeCloseMs / 1000.0:0.###} s before the close")
            : "";
        var end = bet.End switch
        {
            ProbeEnd.Settled => string.Create(CultureInfo.InvariantCulture, $"refund {bet.Refund}, matched {bet.Matched:0.000}"),
            ProbeEnd.Voided => "the round was refunded whole",
            ProbeEnd.None => "the round closed without its position",
            ProbeEnd.Unsettled => "nothing told of its round's end",
            _ => "its round's end not known",
        };
        return head + answer + timing + "; " + end;
    }
}

/// <param name="Completed">Every planned bet placed or skipped, and its round over; no failure, not stopped.</param>
/// <param name="Failure">Why the run stopped before the end of its schedule, when it did.</param>
/// <param name="CutShort">Stopped from outside (SIGTERM, Ctrl+C).</param>
/// <param name="StrayAnswers">A 1000 or a refusal with no bet of the probe's awaiting one: none expected.</param>
/// <param name="UndecodedFrames">Frames of the server's that could not be read: one may have been a bet's answer or its 1004.</param>
internal sealed record ProbeReport(
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("endedAt")] DateTimeOffset EndedAt,
    [property: JsonPropertyName("settings")] ProbeSettings Settings,
    [property: JsonPropertyName("completed")] bool Completed,
    [property: JsonPropertyName("failure")] string? Failure,
    [property: JsonPropertyName("cutShort")] bool CutShort,
    [property: JsonPropertyName("strayAnswers")] int StrayAnswers,
    [property: JsonPropertyName("undecodedFrames")] long UndecodedFrames,
    [property: JsonPropertyName("bets")] IReadOnlyList<ProbeBet> Bets,
    [property: JsonPropertyName("points")] IReadOnlyList<ProbePointSummary> Points);

/// <param name="BettingMs">tFB as the server told it: how long a round took bets.</param>
internal sealed record ProbeSettings(
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("player")] string Player,
    [property: JsonPropertyName("json")] bool Json,
    [property: JsonPropertyName("roundsPerPoint")] int RoundsPerPoint,
    [property: JsonPropertyName("bettingMs")] long? BettingMs);

/// <summary>A point's bets, counted.</summary>
/// <param name="Planned">The rounds it was to be bet in.</param>
/// <param name="Placed">Its bets sent.</param>
/// <param name="Count">Its bets whose refund was told: the matched shares the mean, the least and the most are of.</param>
/// <param name="Refused">Answered with a refusal.</param>
/// <param name="Voided">In a round refunded whole.</param>
/// <param name="Insufficient">Never sent: above the balance the lobby had been told.</param>
/// <param name="Unknown">Sent, neither refused nor voided, and no refund told.</param>
internal sealed record ProbePointSummary(
    [property: JsonPropertyName("point")] int Point,
    [property: JsonPropertyName("offsetMs")] long OffsetMs,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("planned")] int Planned,
    [property: JsonPropertyName("placed")] int Placed,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("meanMatched")] double? MeanMatched,
    [property: JsonPropertyName("minMatched")] double? MinMatched,
    [property: JsonPropertyName("maxMatched")] double? MaxMatched,
    [property: JsonPropertyName("refused")] int Refused,
    [property: JsonPropertyName("voided")] int Voided,
    [property: JsonPropertyName("insufficient")] int Insufficient,
    [property: JsonPropertyName("unknown")] int Unknown)
{
    /// <summary>Each point of <paramref name="points"/> (numbered from 1, as the bets name them), its bets counted.</summary>
    public static IReadOnlyList<ProbePointSummary> Of(IReadOnlyList<ProbePoint> points, int roundsPerPoint, IReadOnlyList<ProbeBet> bets)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(bets);
        var summaries = new List<ProbePointSummary>(points.Count);
        for (var index = 0; index < points.Count; index++)
        {
            var mine = bets.Where(b => b.Point == index + 1).ToList();
            var placed = mine.Where(b => b.Answer != ProbeAnswer.Insufficient).ToList();
            var matched = mine.Where(b => b.Matched is not null).Select(b => b.Matched!.Value).ToList();
            summaries.Add(new ProbePointSummary(
                index + 1,
                (long)points[index].Offset.TotalMilliseconds,
                points[index].Amount,
                roundsPerPoint,
                placed.Count,
                matched.Count,
                matched.Count > 0 ? matched.Average() : null,
                matched.Count > 0 ? matched.Min() : null,
                matched.Count > 0 ? matched.Max() : null,
                mine.Count(b => b.Answer == ProbeAnswer.Refused),
                mine.Count(b => b.End == ProbeEnd.Voided),
                mine.Count(b => b.Answer == ProbeAnswer.Insufficient),
                placed.Count(b => b.Matched is null && b.Answer != ProbeAnswer.Refused && b.End != ProbeEnd.Voided)));
        }

        return summaries;
    }
}
