using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Platform.LoadGen;

/// <summary>How a run loads the gateway. Defaults are the web client's own timings.</summary>
internal sealed record LoadRunOptions
{
    /// <summary>Players to have connected at each step, ascending; the run ramps to each, then holds it.</summary>
    public required IReadOnlyList<int> Steps { get; init; }

    /// <summary>Players started per second while ramping (each opens its lobby socket, then its minigame socket).</summary>
    public required double RampPerSecond { get; init; }

    /// <summary>How long each step but the last is held.</summary>
    public required TimeSpan StepHold { get; init; }

    /// <summary>How long the last step is held.</summary>
    public required TimeSpan FinalHold { get; init; }

    /// <summary>JSON text frames on the -json endpoints (?useCardGameWSJson / ?useWSJson) instead of MessagePack.</summary>
    public bool Json { get; init; }

    /// <summary>Whether each player also opens the minigame socket, as every logged-in page does.</summary>
    public bool MiniGame { get; init; } = true;

    /// <summary>The client pings 5 s after the last pong (GameNetworkReconnectHandler.ts:67-85).</summary>
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The client reconnects when a pong has not come 5 s after its ping.</summary>
    public TimeSpan PongPatience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a LogIn may wait for its answer before the player is counted as failed.</summary>
    public TimeSpan LoginPatience { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The ramp's openings in flight at once (TCP + TLS + upgrade): a ramp must not become one burst of handshakes. A reconnect
    /// is not held behind it: each client reconnects on its own, as 20,000 browsers do — held behind it, a switch at 20,000
    /// sockets measured this queue (all attempts begun within 13 s, the last back after 50 s), not the server (P4.5).
    /// </summary>
    public int MaxConnecting { get; init; } = 256;

    /// <summary>
    /// As the web client with patch 5.1 (docs/THIET-KE-P4.md §5): a socket that ends while logged in — closed by the
    /// server (1012 when its game host drains) or cut off — is opened again after a pause drawn from
    /// [<see cref="ReconnectPause"/>, + <see cref="ReconnectSpread"/>) and logged in; a pong overdue makes the client's ping
    /// loop reconnect at once. From that attempt on, the loop comes round every ping interval + pong patience (client patch
    /// #4 restarts it with the quick attempt): an attempt still opening or logging in then is closed — its reconnect()
    /// closes the socket first — and the next one opened (counted <c>connect.failed:abandoned</c> /
    /// <c>login.closed:abandoned</c>); one that failed sooner waits for it. Each socket brought back counts under the code
    /// it ended with, with the time from its end to its new <c>[1,true]</c>. Off: every end is a problem, and the player
    /// goes on without that socket. Not modelled: a lobby's attempt also opens the minigame socket when that one is down
    /// (MiniSocketLogin, GamePlayManager.login) — while openings fail, about one more minigame opening per lobby attempt
    /// (docs/THIET-KE-P4.md §12.2; e2e step 20c bounds the real client's).
    /// </summary>
    public bool Reconnect { get; init; }

    /// <summary>The client's pause before it reconnects a socket that ended (patch 5.1): 0.5 s …</summary>
    public TimeSpan ReconnectPause { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>… plus up to 2 s more, at random: a drained host's sockets come back spread out, not as one storm.</summary>
    public TimeSpan ReconnectSpread { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Tài Xỉu's bets (docs/THIET-KE-P5.md V16): none unless asked for.</summary>
    public TaiXiuLoadOptions TaiXiu { get; init; } = new();

    /// <summary>Tiến Lên's seated players (docs/THIET-KE-P6.md §5.18): none unless asked for.</summary>
    public TienLenLoadOptions TienLen { get; init; } = new();

    public void Validate()
    {
        TaiXiu.Validate();
        TienLen.Validate();
        if (Steps.Count > 0 && TienLen.Players > Steps[^1])
        {
            throw new ArgumentException($"{TienLen.Players} seated players: the last step has {Steps[^1]} players in all.", nameof(TienLen));
        }

        if (Steps.Count == 0 || Steps.Any(s => s < 1) || Steps.Zip(Steps.Skip(1)).Any(p => p.Second <= p.First))
        {
            throw new ArgumentException("Steps must be positive player counts in ascending order.", nameof(Steps));
        }

        if (RampPerSecond is <= 0 or > 10_000 || MaxConnecting < 1)
        {
            throw new ArgumentException("The ramp must start between 1 and 10,000 players a second, with at least one opening in flight.");
        }
    }
}

/// <summary>
/// Drives seeded players against the gateway like the web client: per player the lobby socket (zone Simms) logs in,
/// then the minigame socket (zone MiniGame) logs in and subscribes as the client does (1005, 10001); every socket then
/// pings 5 s after each pong. Failures are counted, never retried — except a socket's end with
/// <see cref="LoadRunOptions.Reconnect"/>, which the client itself repairs: a run measures what happened.
/// </summary>
internal sealed class LoadRun(LoadRunOptions options, SocketConnector connector, TimeProvider time)
{
    private readonly RunStats _stats = new(time);
    private TaiXiuLoad? _taiXiu;
    private TienLenLoad? _tienLen;

    // Players whose logins are over — in on their sockets, or failed: what a ramp waits for before its hold begins.
    private long _arrived;

    /// <summary>The phase the run is in ("ramp-3", "hold-3", "shutdown"), for a test that stops it in one.</summary>
    internal string? Phase => _stats.Phase;

    public async Task<LoadReport> RunAsync(IReadOnlyList<PlayerCredentials> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        options.Validate();
        if (players.Count < options.Steps[^1])
        {
            throw new ArgumentException($"The last step needs {options.Steps[^1]} players; only {players.Count} were seeded.", nameof(players));
        }

        var startedAt = time.GetUtcNow();
        using var connecting = new SemaphoreSlim(options.MaxConnecting);
        // What the sockets' loops stop by: the run's own, cancelled below once the last measured phase is closed and counted.
        // Linked to the caller's, a run stopped from outside (docker stop) told its sockets to stop in the same breath: some
        // had closed before the hold was counted — missing "at the end" of a hold they were in to the last (review G-1).
        using var stop = new CancellationTokenSource();
        _taiXiu = new TaiXiuLoad(options.TaiXiu, options.MiniGame, _stats, stop.Token);
        _tienLen = new TienLenLoad(options.TienLen, options.Json, options.PingInterval, options.PongPatience, options.LoginPatience, connector, _stats);
        var running = new List<Task>();
        var betting = Task.CompletedTask;
        var interval = TimeSpan.FromSeconds(1 / options.RampPerSecond);
        var cutShort = false;
        try
        {
            for (var step = 0; step < options.Steps.Count; step++)
            {
                var target = options.Steps[step];
                _stats.BeginPhase($"ramp-{target}");
                if (step == 0)
                {
                    // Bets go only to rounds taking them, on sockets logged in: started with the first phase, it waits for both.
                    // The chat lines too are written by sockets logged in.
                    betting = Task.WhenAll(_taiXiu.BetAsync(), _taiXiu.ChatAsync());
                }

                // An absolute schedule: a late timer starts the players it owes at once instead of drifting.
                var origin = Stopwatch.GetTimestamp();
                var first = running.Count;
                while (running.Count < target)
                {
                    var due = interval * (running.Count - first);
                    var wait = due - Stopwatch.GetElapsedTime(origin);
                    if (wait > TimeSpan.Zero)
                    {
                        await Task.Delay(wait, cancellationToken);
                    }

                    running.Add(RunPlayerAsync(players[running.Count], running.Count, connecting, stop.Token));
                }

                // A hold is the load held, not the last of the ramp: it begins once every player of the step is in — logged
                // in on its sockets, or failed to. Begun as the last player started, its first seconds were the last logins
                // (and, on the host, the snapshot each minigame login reads): the ramp's cost, in the hold's latencies. A
                // player still opening after the time a login may take is waited for no longer; it is missing at the end.
                var arriving = Stopwatch.GetTimestamp();
                while (Interlocked.Read(ref _arrived) < target && Stopwatch.GetElapsedTime(arriving) < options.LoginPatience)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
                }

                _stats.BeginPhase($"hold-{target}");
                await Task.Delay(step == options.Steps.Count - 1 ? options.FinalHold : options.StepHold, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopped early (docker stop, Ctrl+C): the schedule ends here, and the run still reports what it measured — cut
            // short, a problem: a final hold stopped half-way passed as held, exit 0 (review P4.6 round 2).
            cutShort = true;
        }
        finally
        {
            // The measured part's last: the bets it sent and never heard of, and the balance refreshes.
            _stats.Current.TaiXiu.OverdueAtEnd = _taiXiu.Overdue();
            _stats.Current.TaiXiu.RefreshUnanswered(_taiXiu.RefreshOverdue());
            _stats.BeginPhase("shutdown");
            // The seated players first, before any socket stops: every round being played is played out, then every seat
            // leaves — what the database must then hold is no table open, no seat, no table money (load-tables.sh).
            await _tienLen.WindDownAsync();
            await stop.CancelAsync();
            await Task.WhenAll(running);
            await betting;
            // Every socket is closed: a bet still waiting is one the host may have taken, unknown to this run.
            _stats.Current.TaiXiu.PendingAtEnd = _taiXiu.Pending();
        }

        var phases = _stats.Finish();
        return new LoadReport(
            startedAt,
            time.GetUtcNow(),
            new LoadReportSettings(
                options.Steps,
                options.RampPerSecond,
                options.StepHold,
                options.FinalHold,
                options.Json,
                options.MiniGame,
                options.PingInterval,
                options.Reconnect,
                new TaiXiuLoadSettings(
                    options.TaiXiu.BetsPerSecond,
                    options.TaiXiu.BettorEvery,
                    options.TaiXiu.Enabled && options.MiniGame ? Enumerable.Range(0, options.Steps[^1]).Count(_taiXiu.IsBettor) : 0,
                    options.TaiXiu.BettingWindow.TotalSeconds,
                    options.TaiXiu.BunchLast.TotalSeconds,
                    options.MiniGame && options.TaiXiu.RefreshMoney,
                    options.TaiXiu.ChatPerSecond,
                    options.TaiXiu.SkippedForPendingShare,
                    TaiXiuLoadOptions.MinStake,
                    TaiXiuLoadOptions.MaxStake),
                new TablesLoadSettings(
                    options.TienLen.Players,
                    Enumerable.Range(0, options.TienLen.Players).Count(_taiXiu.IsBettor),
                    Enumerable.Range(0, options.TienLen.Players).Count(player => _tienLen.SeatsOf(player) == 4),
                    options.TienLen.Stake,
                    options.TienLen.ThinkLeast.TotalMilliseconds,
                    options.TienLen.ThinkMost.TotalMilliseconds,
                    options.TienLen.SeatsPerSecond)),
            [.. phases.Select(p => p.ToReport())],
            _stats.ReconnectAttempts,
            cutShort);
    }

    /// <param name="index">The player's place in the run: every Nth bets (TaiXiuLoadOptions.BettorEvery).</param>
    private async Task RunPlayerAsync(PlayerCredentials player, int index, SemaphoreSlim connecting, CancellationToken stop)
    {
        // Yield first: the ramp loop starts the next player on schedule, whatever this one waits for.
        await Task.Yield();

        SimmsSocket? lobby = null;
        SimmsSocket? miniGame = null;
        var loggedIn = false;
        var arrived = false;
        try
        {
            var bets = options.MiniGame && _taiXiu!.IsBettor(index);
            var seated = _tienLen!.Sits(index);
            var lobbyZone = new Zone((options.Json ? "/ws/cardgame-json" : "/ws/cardgame") + "?token=" + player.WsToken, LobbyLogIn(player.Signature), miniGame: false, index, bets)
            {
                Seated = seated,
            };
            lobby = await OpenAndLogInAsync(lobbyZone, connecting, stop);
            if (lobby is null)
            {
                return;
            }

            Zone? miniGameZone = null;
            if (options.MiniGame)
            {
                miniGameZone = new Zone((options.Json ? "/ws/minigame-json" : "/ws/minigame") + "?token=" + player.WsToken, MiniGameLogIn(player.Signature), miniGame: true, index, bets);
                miniGame = await OpenAndLogInAsync(miniGameZone, connecting, stop);
                if (miniGame is null)
                {
                    return;
                }
            }

            _stats.PlayerLoggedIn();
            loggedIn = true;
            arrived = true;
            Interlocked.Increment(ref _arrived);
            // Each socket now belongs to its own loop, which closes it (or the ones it reopened) when it ends.
            var loops = new List<Task> { KeepAsync(lobbyZone, lobby, stop) };
            lobby = null;
            if (seated)
            {
                // Its tiles go on its lobby socket — whichever its loop has open by then.
                loops.Add(_tienLen.Start(index, player, () => lobbyZone.Socket, stop));
            }

            if (miniGame is not null)
            {
                loops.Add(KeepAsync(miniGameZone!, miniGame, stop));
                miniGame = null;
            }

            await Task.WhenAll(loops);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
        finally
        {
            if (!arrived)
            {
                // It failed to log in: its ramp waits for it no longer.
                Interlocked.Increment(ref _arrived);
            }

            if (loggedIn)
            {
                _stats.PlayerGone();
            }

            await CloseAsync(miniGame);
            await CloseAsync(lobby);
        }
    }

    /// <summary>
    /// A socket's life once logged in: pings until it ends. With <see cref="LoadRunOptions.Reconnect"/>, opened again
    /// after the client's pause and logged in, as often as it ends, until the run is over.
    /// </summary>
    private async Task KeepAsync(Zone zone, SimmsSocket socket, CancellationToken stop)
    {
        SimmsSocket? current = socket;
        var reconnecting = false;
        try
        {
            while (true)
            {
                var ended = await PingLoopAsync(current, stop);
                if (!options.Reconnect)
                {
                    _stats.Current.Count("closed:" + ended);
                    return;
                }

                var endedAt = Stopwatch.GetTimestamp();
                _stats.ReconnectBegan();
                reconnecting = true;
                // The browser answers a server's close by itself; a socket the client gave up on, it drops without waiting.
                // Let go of it first: a close that throws must not be tried again on the way out.
                var gone = current;
                current = null;
                if (ended == PongOverdue)
                {
                    await DropAsync(gone);
                }
                else
                {
                    await CloseAsync(gone);
                }

                // Patch 5.1 reconnects after its pause; the ping loop, giving up on a pong, at once.
                if (ended != PongOverdue)
                {
                    await Task.Delay(options.ReconnectPause + (options.ReconnectSpread * Random.Shared.NextDouble()), stop);
                }

                // The client's ping loop, restarted by this first attempt (client patch #4), comes round every ping interval +
                // pong patience: each attempt has until then. Before, an attempt had the whole login patience (30 s) and a
                // failed one waited a full round from its failure — a gentler client than the real one (review P4.6 round 1).
                var round = options.PingInterval + options.PongPatience;
                while (true)
                {
                    var roundStarted = Stopwatch.GetTimestamp();
                    _stats.ReconnectAttempted();
                    if ((current = await OpenAndLogInAsync(zone, connecting: null, stop, round)) is not null)
                    {
                        break;
                    }

                    // The attempt counted its failure, or was abandoned: the next comes with the loop's next round.
                    var left = round - Stopwatch.GetElapsedTime(roundStarted);
                    if (left > TimeSpan.Zero)
                    {
                        await Task.Delay(left, stop);
                    }
                }

                reconnecting = false;
                _stats.ReconnectEnded();
                _stats.Current.Reconnect.Record(Stopwatch.GetElapsedTime(endedAt));
                _stats.Current.Recover(ended);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over. A socket still being reconnected was counted by the phase that ended with it.
        }
        catch (Exception ex)
        {
            // Nothing ends a socket's loop unseen. P4.5: one socket of 20,000 vanished after a kill -9, counted nowhere —
            // an exception no path expected ended its loop, and the run's end swallowed it as its own cancellation.
            _stats.Current.Count("lost:" + ex.GetType().Name);
        }
        finally
        {
            if (reconnecting)
            {
                _stats.ReconnectEnded();
            }

            try
            {
                await CloseAsync(current);
            }
            catch (Exception ex)
            {
                // Counted where it happens; past the last hold it is the shutdown's, not a problem of the measured load.
                _stats.Current.Count("lost:" + ex.GetType().Name);
            }
        }
    }

    /// <summary>
    /// Opens a socket of a zone and logs it in, then does what the client does after the answer: the minigame subscribes
    /// (1005, 10001) and watches Tài Xỉu from then on (<see cref="TaiXiuLoad"/>); the lobby reads its gold from cmd 100. A
    /// player who does not bet keeps its gold, so every later login of its lobby must show the gold of its first — after a
    /// crash too (V13): <c>balance.changed</c> otherwise, and <c>balance.missing</c> without a cmd 100 (the client cannot do
    /// without it). A bettor's gold moves with its bets: never compared. Null when the opening or the login fails (counted
    /// by kind).
    /// </summary>
    private async Task<SimmsSocket?> OpenAndLogInAsync(Zone zone, SemaphoreSlim? connecting, CancellationToken stop, TimeSpan? round = null)
    {
        var socket = await OpenAndLogInAsync(zone.PathAndQuery, zone.LogIn, connecting, stop, round, lobby: !zone.MiniGame);
        if (socket is null)
        {
            return null;
        }

        var keep = false;
        try
        {
            if (zone.MiniGame)
            {
                // Watching before the subscription: none of the game's frames is left in the queue. A socket that breaks under
                // the sends is closed below, and its bettor skipped until a reconnect replaces it.
                socket.Observe(_taiXiu!.Watch(zone.Player, socket));
                // What the client sends after every minigame [1,true] (MiniGameNodeController.ts:831).
                await socket.SendAsync(Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }), stop);
                await socket.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }), stop);
            }
            else
            {
                // cmd 100 USER_INFO follows the lobby's [1,true] in the same write (ServerFrames.UserInfo).
                var info = await socket.WaitForAsync(f => TypeOf(f) == 5 && CmdOf(f) == 100, options.LoginPatience, stop);
                if (info is null && socket.Ended)
                {
                    _stats.Current.Count("login.closed:" + CodeOf(socket));
                    return null;
                }

                // On a host with card tables, a room to go back to: the player has a seat, and its LogIn read it (GW-M2).
                if (info is { Count: > 1 } && info[1] is JsonObject user && user["lr"] is JsonObject)
                {
                    _stats.Current.LobbyLogInWithRoom();
                }

                var gold = info is null ? null : GoldOf(info);
                if (gold is null)
                {
                    _stats.Current.Count("balance.missing");
                }
                else if (zone.Bets || zone.Seated)
                {
                    // Its gold moves with its bets, or with its table's holds and settlements.
                }
                else if (zone.Gold is null)
                {
                    zone.Gold = gold;
                }
                else if (zone.Gold == gold)
                {
                    _stats.Current.BalanceKept();
                }
                else
                {
                    _stats.Current.Count("balance.changed");
                }

                // Of its pushes (310, 104) only the cmd 310 is read from now on: it answers the balance refreshes the client
                // sends around Tài Xỉu's rounds (TaiXiuLoadOptions.RefreshMoney).
                // The gold of its first login, kept for a player that does not bet: what each of its refreshes must show.
                socket.Observe(_taiXiu!.WatchLobby(zone.Player, socket, zone.Gold));
                if (zone.Seated)
                {
                    // A seated player's tiles are answered here: their answers are its table player's to read.
                    socket.Keep(TienLenLoad.TileCommand);
                }
            }

            keep = true;
            zone.Socket = socket;
            return socket;
        }
        catch (Exception ex) when (BrokeUnder(ex, stop))
        {
            _stats.Current.Count("login.closed:" + await CodeAfterFailedSendAsync(socket, stop));
            return null;
        }
        finally
        {
            if (!keep)
            {
                await CloseAsync(socket);
            }
        }
    }

    /// <summary>
    /// Opens a socket and logs it in; null when either fails (counted by kind). <paramref name="connecting"/>: the ramp's
    /// limit on openings in flight (<see cref="LoadRunOptions.MaxConnecting"/>); null for a reconnect. <paramref name="round"/>:
    /// a reconnect's, how long until the client's ping loop comes round again and closes an attempt not logged in by then
    /// (<see cref="LoadRunOptions.Reconnect"/>); null for the ramp's openings, which only the login patience bounds.
    /// </summary>
    /// <param name="lobby">The lobby's LogIn: its time is also counted apart (<see cref="PhaseStats.LobbyLogIn"/>).</param>
    private async Task<SimmsSocket?> OpenAndLogInAsync(
        string pathAndQuery, JsonArray logIn, SemaphoreSlim? connecting, CancellationToken stop, TimeSpan? round = null, bool lobby = false)
    {
        var roundStarted = Stopwatch.GetTimestamp();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (round is { } length)
        {
            attempt.CancelAfter(length);
        }

        SimmsSocket socket;
        if (connecting is not null)
        {
            await connecting.WaitAsync(stop);
        }

        var opening = Stopwatch.GetTimestamp();
        try
        {
            socket = await SimmsSocket.OpenAsync(connector, pathAndQuery, options.Json, attempt.Token, Undecodable);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            // Still opening when the ping loop came round: its reconnect() closes it and opens the next.
            _stats.Current.Count("connect.failed:abandoned");
            return null;
        }
        catch (ConnectFailedException ex)
        {
            _stats.Current.Count("connect.failed:" + ex.Kind);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            // Any other failure to open is one too, counted by its type: the client's loop tries again whatever the
            // browser reported, and so does this one.
            _stats.Current.Count("connect.failed:" + ex.GetType().Name);
            return null;
        }
        finally
        {
            connecting?.Release();
        }

        _stats.Current.Connect.Record(Stopwatch.GetElapsedTime(opening));
        var keep = false;
        try
        {
            var sent = Stopwatch.GetTimestamp();
            await socket.SendAsync(logIn, stop);
            var patience = round is { } roundLength ? roundLength - Stopwatch.GetElapsedTime(roundStarted) : options.LoginPatience;
            var answer = patience > TimeSpan.Zero
                ? await socket.WaitForAsync(f => TypeOf(f) == 1, patience < options.LoginPatience ? patience : options.LoginPatience, stop)
                : null;
            if (answer is not null && answer.Count > 1 && answer[1]?.GetValueKind() == System.Text.Json.JsonValueKind.True)
            {
                _stats.Current.LogIn.Record(Stopwatch.GetElapsedTime(sent));
                if (lobby)
                {
                    _stats.Current.LobbyLogIn.Record(Stopwatch.GetElapsedTime(sent));
                }

                // The run's from here. Counted as it opened, a socket in the middle of its login when a phase ended — a
                // reconnection's attempt in flight — was not missing at the end, though not back either (review G-1).
                _stats.SocketLoggedIn();
                keep = true;
                return socket;
            }

            // Not answered when the ping loop came round: its reconnect() closes this socket and opens the next.
            _stats.Current.Count(answer is not null ? "login.refused"
                : socket.Ended ? "login.closed:" + CodeOf(socket)
                : round is null ? "login.timeout" : "login.closed:abandoned");
            return null;
        }
        catch (Exception ex) when (BrokeUnder(ex, stop))
        {
            _stats.Current.Count("login.closed:" + await CodeAfterFailedSendAsync(socket, stop));
            return null;
        }
        finally
        {
            if (!keep)
            {
                // Never logged in: never counted.
                await CloseAsync(socket, loggedIn: false);
            }
        }
    }

    /// <summary>What a reconnecting socket ended with when the client gave up on it: its pong did not come in time.</summary>
    private const string PongOverdue = "pong-overdue";

    /// <summary>
    /// The client's loop: 5 s after each pong (or after the login) a ping, whose pong must come within 5 s. Returns once the
    /// socket has ended — when it ends, as the client's onclose learns of it, not at the next ping — with its close code;
    /// or, reconnecting, with <see cref="PongOverdue"/> when a pong did not come (the client reconnects then). Not
    /// reconnecting, an overdue pong is counted and the loop goes on.
    /// </summary>
    private async Task<string> PingLoopAsync(SimmsSocket socket, CancellationToken stop)
    {
        var ended = socket.WhenEndedAsync(stop);
        long id = 1;
        while (true)
        {
            await Task.WhenAny(Task.Delay(options.PingInterval, stop), ended);
            stop.ThrowIfCancellationRequested();
            if (socket.Ended)
            {
                return CodeOf(socket);
            }

            id++;
            var sent = Stopwatch.GetTimestamp();
            try
            {
                await socket.SendPingAsync(id, stop);
            }
            catch (Exception ex) when (BrokeUnder(ex, stop))
            {
                return await CodeAfterFailedSendAsync(socket, stop);
            }

            if (await socket.WaitForPongAsync(id, options.PongPatience, stop))
            {
                _stats.Current.Pong.Record(Stopwatch.GetElapsedTime(sent));
            }
            else if (socket.Ended)
            {
                return CodeOf(socket);
            }
            else
            {
                _stats.Current.Count("ping.timeout");
                if (options.Reconnect)
                {
                    return PongOverdue;
                }
            }
        }
    }

    /// <param name="loggedIn">False for a socket that never logged in: it was never counted among the run's.</param>
    private async Task CloseAsync(SimmsSocket? socket, bool loggedIn = true)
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
            // A close that throws lets go of the socket all the same: counted open, it hid the socket missing at the end.
            await DropAsync(socket, loggedIn);
        }
    }

    /// <summary>Gone without a closing handshake.</summary>
    private async Task DropAsync(SimmsSocket socket, bool loggedIn = true)
    {
        try
        {
            await socket.DisposeAsync();
        }
        finally
        {
            if (loggedIn)
            {
                _stats.SocketGone();
            }
        }
    }

    /// <summary>
    /// The socket broke under a send or a wait: a transport error, or the cancellation .NET reports for a send the connection's
    /// abort cut off — not the run's own (P4.5: a kill -9 at 20,000 sockets lost one socket to it, counted nowhere).
    /// </summary>
    internal static bool BrokeUnder(Exception ex, CancellationToken stop) =>
        ex is WebSocketException or IOException or ObjectDisposedException || (ex is OperationCanceledException && !stop.IsCancellationRequested);

    internal static string CodeOf(SimmsSocket socket) =>
        socket.CloseStatus is { } status ? ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";

    /// <summary>
    /// The code of a socket a send just failed on: the server's close frame may still be on its way through the receive
    /// loop, which is given the pong patience to read it — read at once, a 1012 would pass for a cut-off ("none").
    /// </summary>
    private async Task<string> CodeAfterFailedSendAsync(SimmsSocket socket, CancellationToken stop)
    {
        await Task.WhenAny(socket.WhenEndedAsync(stop), Task.Delay(options.PongPatience, stop));
        return CodeOf(socket);
    }

    internal static long? TypeOf(JsonArray frame) =>
        frame.Count > 0 && frame[0] is JsonValue value && value.TryGetValue<long>(out var type) ? type : null;

    /// <summary>[5,{cmd,…}]: the payload's cmd.</summary>
    internal static long? CmdOf(JsonArray frame) =>
        frame.Count > 1 && frame[1] is JsonObject payload && payload["cmd"] is JsonValue value && value.TryGetValue<long>(out var cmd) ? cmd : null;

    /// <summary>cmd 100 and 310: <c>As.gold</c>.</summary>
    internal static long? GoldOf(JsonArray frame) =>
        frame.Count > 1 && frame[1] is JsonObject payload && payload["As"] is JsonObject balances
        && balances["gold"] is JsonValue value && value.TryGetValue<long>(out var gold) ? gold : null;

    /// <summary>
    /// A socket of a player: where it opens, the LogIn it sends, whether it is the minigame's, the player's place in the run
    /// and whether it bets — and, the lobby's, the gold its first login showed.
    /// </summary>
    private sealed class Zone(string pathAndQuery, JsonArray logIn, bool miniGame, int player, bool bets)
    {
        public string PathAndQuery { get; } = pathAndQuery;

        public JsonArray LogIn { get; } = logIn;

        public bool MiniGame { get; } = miniGame;

        public int Player { get; } = player;

        public bool Bets { get; } = bets;

        /// <summary>The player sits at card tables: its gold moves with its rounds, and its lobby answers its tiles.</summary>
        public bool Seated { get; init; }

        public long? Gold { get; set; }

        /// <summary>The socket its loop has logged in most lately; ended while the loop brings it back.</summary>
        public SimmsSocket? Socket { get; set; }
    }

    /// <summary>[1,"Simms","","",{info,signature,pid,subi}] (GameNetworkHandler.ts:104-118). Only the signature is checked.</summary>
    internal static JsonArray LobbyLogIn(string signature) =>
        Frame(1, "Simms", "", "", new JsonObject { ["info"] = "{}", ["signature"] = signature, ["pid"] = 4, ["subi"] = true });

    /// <summary>[1,"MiniGame","","",{info,signature}] (MiniGameNetworkHandler.ts:72-84).</summary>
    internal static JsonArray MiniGameLogIn(string signature) =>
        Frame(1, "MiniGame", "", "", new JsonObject { ["info"] = "{}", ["signature"] = signature });

    private static JsonArray Frame(params JsonNode?[] items) => [.. items];

    /// <summary>A frame of the server's this run could not read: counted where it happens, a problem (<c>frame.undecoded</c>).</summary>
    private void Undecodable() => _stats.Current.Count("frame.undecoded");
}

/// <summary>Why a socket could not be opened: an HTTP status of the refused upgrade, a TLS failure, a network error.</summary>
internal sealed class ConnectFailedException(string kind, Exception innerException)
    : Exception($"Socket opening failed: {kind}", innerException)
{
    public string Kind { get; } = kind;
}

internal sealed record LoadReport(
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("endedAt")] DateTimeOffset EndedAt,
    [property: JsonPropertyName("settings")] LoadReportSettings Settings,
    [property: JsonPropertyName("phases")] IReadOnlyList<PhaseReport> Phases,
    [property: JsonPropertyName("reconnectAttempts")] IReadOnlyDictionary<long, long> ReconnectAttempts,
    [property: JsonPropertyName("cutShort")] bool CutShort)
{
    /// <summary>
    /// Every failure, timeout and close of the run, summed over its phases (the shutdown's own closes excluded) — and, in a
    /// reconnecting run, the sockets not back yet when its last phase ended (<c>reconnecting.at.end</c>): a socket that
    /// never came back must not pass for one that was never lost. Then whatever the last step's players lacked when the
    /// measured run ended (<c>players.missing.at.end</c>, <c>sockets.missing.at.end</c>): an opening or a login still
    /// pending then — an opening has no timeout of its own — was counted nowhere, and a verdict that reads only the problems
    /// passed a run that never had its whole load (review P4.6 round 1). And a run stopped before its schedule's end
    /// (<c>run.cut.short</c>): its last phase never ran its course (review P4.6 round 2). And Tài Xỉu's bets refused for any
    /// reason but betting closed (<c>taixiu.bet.refused:REASON</c>), or still unanswered past their patience when the measured
    /// run ended (<c>taixiu.bet.unanswered</c>); picks skipped because their bettor already waited on its limit of bets, once
    /// they are more than the run's share of all picks (<c>taixiu.bet.skipped</c>, TaiXiuLoadOptions); and the lobbies'
    /// balance refreshes nothing answered (<c>lobby.refresh.unanswered</c>). A bet answered late (<c>taixiu.bet.late</c>), a
    /// chat line refused (<c>taixiu.chat.refused</c>) and a frame that could not be read (<c>frame.undecoded</c>) are
    /// counted as they happen, among the events.
    /// </summary>
    public IReadOnlyDictionary<string, long> Problems()
    {
        var problems = Phases.Where(p => p.Name != "shutdown")
            .SelectMany(p => p.Events)
            .GroupBy(e => e.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Value), StringComparer.Ordinal);
        if (CutShort)
        {
            problems["run.cut.short"] = 1;
        }

        // Tài Xỉu: a bet refused for any reason but betting closed (a bet the window let go a little late) — and, below, bets
        // never answered.
        foreach (var refused in Phases.Where(p => p.Name != "shutdown").SelectMany(p => p.TaiXiu.Refused).Where(r => r.Key != "closed"))
        {
            problems["taixiu.bet.refused:" + refused.Key] = problems.GetValueOrDefault("taixiu.bet.refused:" + refused.Key) + refused.Value;
        }

        // Picks skipped because their bettor already waited on its limit of bets: past the run's share of all picks, the
        // host answers slower than the run bets (TaiXiuLoadOptions.SkippedForPendingShare).
        var measured = Phases.Where(p => p.Name != "shutdown").Select(p => p.TaiXiu).ToList();
        var skippedPending = measured.Sum(t => t.SkippedPending);
        if (skippedPending > Settings.TaiXiu.SkippedShare * measured.Sum(t => t.Sent + t.Skipped))
        {
            problems["taixiu.bet.skipped"] = skippedPending;
        }

        if (measured.Sum(t => t.Refresh.Unanswered) is > 0 and var unanswered)
        {
            problems["lobby.refresh.unanswered"] = unanswered;
        }

        if (Phases.LastOrDefault(p => p.Name != "shutdown") is { } last)
        {
            if (last.TaiXiu.OverdueAtEnd > 0)
            {
                problems["taixiu.bet.unanswered"] = last.TaiXiu.OverdueAtEnd;
            }

            if (last.ReconnectingAtEnd > 0)
            {
                problems["reconnecting.at.end"] = last.ReconnectingAtEnd;
            }

            var players = Settings.Steps[^1];
            var sockets = players * (Settings.MiniGame ? 2L : 1L);
            if (last.PlayersAtEnd < players)
            {
                problems["players.missing.at.end"] = players - last.PlayersAtEnd;
            }

            if (last.SocketsAtEnd < sockets)
            {
                problems["sockets.missing.at.end"] = sockets - last.SocketsAtEnd;
            }
        }

        return problems;
    }

    /// <summary>In the report file, what the exit code was made of: its readers (load-verdict.py) never recompute it.</summary>
    [JsonPropertyName("problems")]
    public IReadOnlyDictionary<string, long> ProblemsOfRun => Problems();

    /// <summary>Sockets brought back, by the close code they had ended with, summed over the phases.</summary>
    public IReadOnlyDictionary<string, long> Recoveries() =>
        Phases.SelectMany(p => p.Recovered)
            .GroupBy(e => e.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Value), StringComparer.Ordinal);
}

internal sealed record LoadReportSettings(
    [property: JsonPropertyName("steps")] IReadOnlyList<int> Steps,
    [property: JsonPropertyName("rampPerSecond")] double RampPerSecond,
    [property: JsonPropertyName("stepHold")] TimeSpan StepHold,
    [property: JsonPropertyName("finalHold")] TimeSpan FinalHold,
    [property: JsonPropertyName("json")] bool Json,
    [property: JsonPropertyName("miniGame")] bool MiniGame,
    [property: JsonPropertyName("pingInterval")] TimeSpan PingInterval,
    [property: JsonPropertyName("reconnect")] bool Reconnect,
    [property: JsonPropertyName("taiXiu")] TaiXiuLoadSettings TaiXiu,
    [property: JsonPropertyName("tables")] TablesLoadSettings? Tables = null);

/// <param name="Players">Players of the last step who sit at card tables (TienLenLoadOptions.Players).</param>
/// <param name="Bettors">Of them, those who also bet on Tài Xỉu: the same account at a table and on the dice (M4).</param>
/// <param name="AtFour">Of them, those who ask for a table of four.</param>
/// <param name="Stake">The stake they ask for.</param>
/// <param name="SeatsPerSecond">Their first tiles, at most this many a second.</param>
internal sealed record TablesLoadSettings(
    [property: JsonPropertyName("players")] int Players,
    [property: JsonPropertyName("bettors")] int Bettors,
    [property: JsonPropertyName("atFour")] int AtFour,
    [property: JsonPropertyName("stake")] long Stake,
    [property: JsonPropertyName("thinkLeastMs")] double ThinkLeastMs,
    [property: JsonPropertyName("thinkMostMs")] double ThinkMostMs,
    [property: JsonPropertyName("seatsPerSecond")] double SeatsPerSecond);

/// <param name="Bettors">Players of the last step who bet.</param>
/// <param name="BunchSeconds">0: a round's bets spread over its window; else all of them in its last stretch of this length.</param>
/// <param name="RefreshMoney">Whether every lobby asks for its balance (cmd 310) around the rounds, as the client does.</param>
/// <param name="SkippedShare">The share of picks skipped for bets still pending above which the run has a problem.</param>
/// <param name="MinStake">The least a bet stakes …</param>
/// <param name="MaxStake">… and the most.</param>
internal sealed record TaiXiuLoadSettings(
    [property: JsonPropertyName("betsPerSecond")] double BetsPerSecond,
    [property: JsonPropertyName("bettorEvery")] int BettorEvery,
    [property: JsonPropertyName("bettors")] int Bettors,
    [property: JsonPropertyName("windowSeconds")] double WindowSeconds,
    [property: JsonPropertyName("bunchSeconds")] double BunchSeconds,
    [property: JsonPropertyName("refreshMoney")] bool RefreshMoney,
    [property: JsonPropertyName("chatPerSecond")] double ChatPerSecond,
    [property: JsonPropertyName("skippedShare")] double SkippedShare,
    [property: JsonPropertyName("minStake")] long MinStake,
    [property: JsonPropertyName("maxStake")] long MaxStake);
