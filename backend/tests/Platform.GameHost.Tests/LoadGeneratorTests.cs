using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.LoadGen;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator (Platform.LoadGen) against the REAL game host pipeline and a real database: players seeded through
/// the real sign-up code log in on both sockets, and every ping's pong is measured. And against servers that misbehave
/// on purpose: what goes wrong must be counted, never hidden — a load generator blind to failures would call any
/// gateway healthy.
/// </summary>
public sealed partial class LoadGeneratorTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly LoadRunOptions Quick = new()
    {
        Steps = [3],
        RampPerSecond = 100,
        StepHold = TimeSpan.FromSeconds(1),
        FinalHold = TimeSpan.FromSeconds(1.5),
        // Below the gateway's frame budget (10 a second per socket) with room to spare.
        PingInterval = TimeSpan.FromMilliseconds(150),
        PongPatience = TimeSpan.FromSeconds(3),
        LoginPatience = TimeSpan.FromSeconds(10),
    };

    /// <summary>Quick, reconnecting as the client with patch 5.1 does, its pause shortened.</summary>
    private static readonly LoadRunOptions Reconnecting = Quick with
    {
        Reconnect = true,
        FinalHold = TimeSpan.FromSeconds(2),
        ReconnectPause = TimeSpan.FromMilliseconds(400),
        ReconnectSpread = TimeSpan.FromMilliseconds(200),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Seeded_players_log_in_on_both_sockets_and_every_ping_gets_its_pong(bool json)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        await using var host = new GameHostOver(db);

        var report = await new LoadRun(Quick with { Json = json }, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        Assert.Empty(report.Problems());
        var ramp = Assert.Single(report.Phases, p => p.Name == "ramp-3");
        var hold = Assert.Single(report.Phases, p => p.Name == "hold-3");
        Assert.Equal(6, ramp.LogIn.Count + hold.LogIn.Count);
        Assert.Equal(6, hold.SocketsAtEnd);
        Assert.Equal(3, hold.PlayersAtEnd);
        // Six sockets, a ping 150 ms after each pong, for 1.5 s.
        Assert.True(hold.Pong.Count >= 6 * 5, $"only {hold.Pong.Count} pongs in the hold");
        Assert.Equal(0, Assert.Single(report.Phases, p => p.Name == "shutdown").SocketsAtEnd);
    }

    [Fact]
    public async Task Seeding_goes_through_the_real_sign_up_each_player_with_its_ledger_accounts_and_grant()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var players = await new Seeder(IdentityOver(db)).SeedAsync(4, 3, Ct);

        Assert.Equal(4, players.Select(p => p.Username).Distinct(StringComparer.Ordinal).Count());
        Assert.All(players, p => Assert.Matches("^lg[a-z0-9]{3}[0-9]{7}$", p.Username));
        await using var command = db.Admin.CreateCommand(
            """
            SELECT count(*), coalesce(sum(a.balance), 0)::bigint
              FROM identity.player AS p JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind IN (1, 2)
             WHERE p.id = ANY($1)
            """);
        command.Parameters.AddWithValue(players.Select(p => p.PlayerId).ToArray());
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(8L, reader.GetInt64(0));
        Assert.Equal(4 * Grant, reader.GetInt64(1));
        // The record never prints a credential.
        Assert.DoesNotContain(players[0].Signature, players[0].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_login_and_a_refused_opening_are_counted_as_problems()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var seeded = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        await using var host = new GameHostOver(db);
        // A signature the server never issued, and a handle that names no login (401 before the upgrade).
        var players = new[]
        {
            seeded[0],
            seeded[1] with { Signature = "sg_" + new string('A', 43) },
            seeded[2] with { WsToken = "ws_" + new string('B', 22) },
        };

        var report = await new LoadRun(Quick with { MiniGame = false }, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        // The two players that never logged in are missing at the end too (review P4.6 round 1).
        Assert.Equal(
            new Dictionary<string, long>
            {
                ["login.refused"] = 1,
                ["connect.failed:http-401"] = 1,
                ["players.missing.at.end"] = 2,
                ["sockets.missing.at.end"] = 2,
            },
            report.Problems());
        Assert.Equal(1, Assert.Single(report.Phases, p => p.Name == "hold-3").PlayersAtEnd);
    }

    [Fact]
    public async Task A_login_the_server_refuses_is_counted_and_the_player_goes_no_further()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, refuseLogins: true);

        var report = await new LoadRun(Quick, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Each player stops at its lobby socket: no minigame socket, no ping.
        Assert.Equal(3, report.Problems().GetValueOrDefault("login.refused"));
        Assert.All(report.Phases, p => Assert.Equal(0, p.Pong.Count));
        Assert.Equal(0, Assert.Single(report.Phases, p => p.Name == "hold-3").PlayersAtEnd);
        // Refused, a player is as far in as it will get: the ramp does not wait for it the 10 s a login may take.
        var ramp = report.Phases[0];
        Assert.True(ramp.EndedAt - ramp.StartedAt < TimeSpan.FromSeconds(5), $"the ramp lasted {(ramp.EndedAt - ramp.StartedAt)?.TotalSeconds:F1} s");
    }

    [Fact]
    public async Task A_run_stopped_before_its_schedule_ends_is_cut_short_and_that_is_a_problem()
    {
        // Review P4.6 round 2 (G10): docker stop in the final hold ended the run with no problem — exit 0, a V12 hold cut
        // short passed as held.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = new LoadRun(Quick with { FinalHold = TimeSpan.FromSeconds(30) }, ConnectorTo(server.Server), TimeProvider.System);
        var running = run.RunAsync(FakePlayers(3), stop.Token);

        // In its final hold: every player is in by then, and the hold is counted as it stood when the run was stopped. What a
        // full parallel run once counted missing at the end here (review P4.6 round 3) was not the machine's doing: the
        // sockets' loops were stopped by the caller's own token, and some had closed before the hold was counted (review G-1).
        await InPhaseAsync(run, "hold-3");
        await stop.CancelAsync();
        var report = await running;

        Assert.True(report.CutShort);
        Assert.Equal(new Dictionary<string, long> { ["run.cut.short"] = 1 }, report.Problems());
        var hold = Assert.Single(report.Phases, p => p.Name == "hold-3");
        Assert.Equal((3L, 6L), (hold.PlayersAtEnd, hold.SocketsAtEnd));
    }

    /// <summary>
    /// The sockets' loops ran on a token linked to the caller's: a run stopped from outside told them to stop in the same
    /// breath, before its last measured phase was closed and counted — whatever they had closed by then was missing "at the
    /// end" of a hold it had been in to the last, and what their closing counted was the hold's (review G-1). The order is
    /// what is checked, and without a race: the stop comes while the run itself is reading its clock, the ramp ending and
    /// the hold beginning — nothing of it waits anywhere — and what the sockets were told is read as the hold ends.
    /// </summary>
    [Fact]
    public async Task A_run_stopped_from_outside_counts_its_last_phase_before_its_sockets_are_told_to_stop()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var connect = ConnectorTo(server.Server);
        // What the run's sockets stop by: the token each of their sends is given, the LogIn first.
        var loops = new StrongBox<CancellationToken>();
        SocketConnector told = async (pathAndQuery, cancellationToken) =>
            new SendsToldWebSocket(await connect(pathAndQuery, cancellationToken), (_, token) => loops.Value = token);
        LoadRun? run = null;
        bool? toldBeforeTheHoldWasCounted = null;
        var clock = new ReadClock(() =>
        {
            switch (run!.Phase)
            {
                case "ramp-3":
                    // The ramp is ending, every player in: stopped from outside, here.
                    stop.Cancel();
                    break;
                case "hold-3":
                    // The hold is ending — its counts are read next.
                    toldBeforeTheHoldWasCounted ??= loops.Value.IsCancellationRequested;
                    break;
            }
        });
        run = new LoadRun(Quick with { FinalHold = TimeSpan.FromSeconds(30) }, told, clock);

        var report = await run.RunAsync(FakePlayers(3), stop.Token);

        Assert.False(toldBeforeTheHoldWasCounted);
        Assert.Equal(new Dictionary<string, long> { ["run.cut.short"] = 1 }, report.Problems());
        var hold = Assert.Single(report.Phases, p => p.Name == "hold-3");
        Assert.Equal((3L, 6L), (hold.PlayersAtEnd, hold.SocketsAtEnd));
    }

    /// <summary>
    /// A socket counted from the moment it opened: one in the middle of its login when the hold ended — a reconnection's
    /// attempt in flight — was not missing at the end, though it was not back either (review G-1: "reconnecting 6, missing
    /// 5"). A socket is the run's once it is logged in.
    /// </summary>
    [Fact]
    public async Task A_socket_in_the_middle_of_its_login_when_the_hold_ends_is_missing_at_the_end()
    {
        using var close = new CancellationTokenSource();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeFirst: 1, closeOn: close);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        var loggingIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SocketConnector reconnectionUnheard = async (pathAndQuery, cancellationToken) =>
        {
            var socket = await connect(pathAndQuery, cancellationToken);
            // Past the player's two: its lobby's reconnection — open, and its LogIn never arrives.
            return Interlocked.Increment(ref opened) > 2
                ? new SendsToldWebSocket(new SendsLostWebSocket(socket), (_, _) => loggingIn.TrySetResult())
                : socket;
        };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        // An attempt has the ping loop's round for its login: longer here than the test lasts.
        var options = Reconnecting with { Steps = [1], FinalHold = TimeSpan.FromSeconds(60), PongPatience = TimeSpan.FromSeconds(60) };
        var run = new LoadRun(options, reconnectionUnheard, TimeProvider.System);
        var running = run.RunAsync(FakePlayers(1), stop.Token);

        // In its hold, the server closes the lobby; the run stopped once the reconnection has sent its LogIn.
        await InPhaseAsync(run, "hold-1");
        await close.CancelAsync();
        await loggingIn.Task.WaitAsync(Ct);
        await stop.CancelAsync();
        var report = await running;

        Assert.Equal(
            new Dictionary<string, long> { ["run.cut.short"] = 1, ["reconnecting.at.end"] = 1, ["sockets.missing.at.end"] = 1 },
            report.Problems());
        var hold = Assert.Single(report.Phases, p => p.Name == "hold-1");
        Assert.Equal((1L, 1L, 1L), (hold.PlayersAtEnd, hold.SocketsAtEnd, hold.ReconnectingAtEnd));
    }

    [Fact]
    public async Task A_run_that_ends_on_its_schedule_is_not_cut_short()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null);

        var report = await new LoadRun(Quick, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.False(report.CutShort);
        Assert.Empty(report.Problems());
    }

    [Fact]
    public async Task Pongs_that_never_come_are_counted_as_timeouts_and_no_latency_is_made_up()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: false, closeAfter: null);

        var report = await new LoadRun(Quick with { PongPatience = TimeSpan.FromMilliseconds(200) }, ConnectorTo(server.Server), TimeProvider.System)
            .RunAsync(FakePlayers(3), Ct);

        Assert.True(report.Problems().GetValueOrDefault("ping.timeout") > 0);
        Assert.All(report.Phases, p => Assert.Equal(0, p.Pong.Count));
    }

    [Fact]
    public async Task A_socket_the_server_closes_is_counted_with_its_close_code()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300));

        var report = await new LoadRun(Quick, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Six sockets, each closed with 1012 (service restart) by the server.
        Assert.Equal(6, report.Problems().GetValueOrDefault("closed:1012"));
        Assert.Equal(0, Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lobby_that_comes_back_after_its_connection_broke_shows_its_gold_again(bool json)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(3, 2, Ct);
        await using var host = new GameHostOver(db);
        // The first six sockets, both of each player, are cut off 300 ms after they open, as a network drop does.
        var connect = ConnectorTo(host.Server);
        var opened = 0;
        SocketConnector cutting = async (pathAndQuery, cancellationToken) =>
        {
            var socket = await connect(pathAndQuery, cancellationToken);
            if (Interlocked.Increment(ref opened) <= 6)
            {
                _ = Task.Delay(300, CancellationToken.None).ContinueWith(_ => socket.Abort(), TaskScheduler.Default);
            }

            return socket;
        };

        var report = await new LoadRun(Reconnecting with { Json = json }, cutting, TimeProvider.System).RunAsync(players, Ct);

        Assert.Empty(report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["none"] = 6 }, report.Recoveries());
        // Each lobby's second cmd 100 showed the gold of its first.
        Assert.Equal(3, report.Phases.Sum(p => p.BalancesKept));
        Assert.Equal(6, Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd);
    }

    [Fact]
    public async Task A_socket_the_server_closes_comes_back_after_the_clients_pause_counted_by_the_code_it_ended_with()
    {
        // The first six sockets, both of each player, are closed with 1012 as a draining game host closes them.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6);

        var report = await new LoadRun(Reconnecting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["1012"] = 6 }, report.Recoveries());
        // One attempt each, at the second it began: what an outage's verdict reads the spread from (V8).
        Assert.Equal(6, report.ReconnectAttempts.Values.Sum());
        Assert.All(report.ReconnectAttempts.Keys, second => Assert.InRange(second, report.StartedAt.ToUnixTimeSeconds(), report.EndedAt.ToUnixTimeSeconds()));
        var hold = Assert.Single(report.Phases, p => p.Name == "hold-3");
        Assert.Equal(6, hold.Reconnect.Count);
        // From the close to the new [1,true]: the client's pause (400-600 ms here) comes first.
        Assert.True(hold.Reconnect.P50 >= 400, $"reconnect p50 {hold.Reconnect.P50} ms is shorter than the pause");
        Assert.Equal(3, hold.BalancesKept);
        Assert.Equal(6, hold.SocketsAtEnd);
        Assert.Equal(0, hold.ReconnectingAtEnd);
    }

    [Fact]
    public async Task An_opening_that_fails_in_a_way_no_path_expected_is_counted_and_tried_again()
    {
        // P4.5: after a kill -9 at 20,000 sockets one socket vanished, counted nowhere. A reconnect whose opening fails with
        // an exception the connector does not map — a cancellation that is not the run's — must count, and the client's
        // loop tries again.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        SocketConnector failingOnce = async (pathAndQuery, cancellationToken) =>
        {
            if (Interlocked.Increment(ref opened) == 7)
            {
                throw new OperationCanceledException("Not the run's cancellation.");
            }

            return await connect(pathAndQuery, cancellationToken);
        };
        var options = Reconnecting with { FinalHold = TimeSpan.FromSeconds(4), PingInterval = TimeSpan.FromMilliseconds(150), PongPatience = TimeSpan.FromMilliseconds(500) };

        var report = await new LoadRun(options, failingOnce, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Equal(new Dictionary<string, long> { ["connect.failed:OperationCanceledException"] = 1 }, report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["1012"] = 6 }, report.Recoveries());
        Assert.Equal(6, Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd);
    }

    [Fact]
    public async Task A_send_cut_off_by_the_connections_abort_ends_the_socket_and_the_client_reconnects()
    {
        // .NET reports a send the connection's abort cut off as a cancellation — not the run's (P4.5, kill -9 at 20,000
        // sockets): the socket ended, and a reconnecting client opens it again.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeFirst: 0);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        SocketConnector firstCutOff = async (pathAndQuery, cancellationToken) =>
        {
            var socket = await connect(pathAndQuery, cancellationToken);
            // Its LogIn goes through; its third send, a ping, is cut off.
            return Interlocked.Increment(ref opened) == 1 ? new SendCutOffWebSocket(socket, cutOffSend: 3) : socket;
        };

        var report = await new LoadRun(Reconnecting with { FinalHold = TimeSpan.FromSeconds(6) }, firstCutOff, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Empty(report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["none"] = 1 }, report.Recoveries());
        Assert.Equal(6, Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd);
    }

    [Fact]
    public async Task A_socket_loop_ended_by_an_exception_no_path_expected_is_counted_lost()
    {
        // The last line of defence: whatever ends a socket's loop, the run says so — and the run itself goes on. Every socket
        // breaks when let go of: the one the server closes during the hold, and the five the run's end lets go of.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 1);
        var connect = ConnectorTo(server.Server);
        SocketConnector breakingOnAbort = async (pathAndQuery, cancellationToken) =>
            new AbortThrowingWebSocket(await connect(pathAndQuery, cancellationToken));

        var report = await new LoadRun(Reconnecting, breakingOnAbort, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // The lost socket is missing at the end too (review P4.6 round 1).
        Assert.Equal(
            new Dictionary<string, long> { ["lost:InvalidOperationException"] = 1, ["sockets.missing.at.end"] = 1 },
            report.Problems());
        Assert.Equal(5, Assert.Single(report.Phases, p => p.Name == "shutdown").Events.GetValueOrDefault("lost:InvalidOperationException"));
    }

    // Review P4.6 round 1 (D4): the client's ping loop, restarted by the quick attempt (client patch #4), comes round every
    // ping interval + pong patience and closes an attempt not logged in by then; the generator gave each 30 s, and waited a
    // full round from a failure: a gentler client than the real one.
    private static readonly LoadRunOptions OneRound = Reconnecting with
    {
        Steps = [1],
        FinalHold = TimeSpan.FromSeconds(4),
        PingInterval = TimeSpan.FromMilliseconds(150),
        PongPatience = TimeSpan.FromMilliseconds(500),
    };

    [Fact]
    public async Task A_reconnect_still_opening_when_the_ping_loop_comes_round_is_abandoned_for_the_next()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 1);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        SocketConnector firstReconnectHangs = async (pathAndQuery, cancellationToken) =>
        {
            // The ramp's two, then the lobby's first reconnect: it never completes.
            if (Interlocked.Increment(ref opened) == 3)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return await connect(pathAndQuery, cancellationToken);
        };

        var report = await new LoadRun(OneRound, firstReconnectHangs, TimeProvider.System).RunAsync(FakePlayers(1), Ct);

        Assert.Equal(new Dictionary<string, long> { ["connect.failed:abandoned"] = 1 }, report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["1012"] = 1 }, report.Recoveries());
    }

    [Fact]
    public async Task A_reconnect_whose_login_is_unanswered_when_the_ping_loop_comes_round_is_closed_for_the_next()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 1);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        SocketConnector firstReconnectUnheard = async (pathAndQuery, cancellationToken) =>
        {
            var socket = await connect(pathAndQuery, cancellationToken);
            // The lobby's first reconnect: what it sends never arrives, so its LogIn is never answered.
            return Interlocked.Increment(ref opened) == 3 ? new SendsLostWebSocket(socket) : socket;
        };

        var report = await new LoadRun(OneRound, firstReconnectUnheard, TimeProvider.System).RunAsync(FakePlayers(1), Ct);

        Assert.Equal(new Dictionary<string, long> { ["login.closed:abandoned"] = 1 }, report.Problems());
        Assert.Equal(new Dictionary<string, long> { ["1012"] = 1 }, report.Recoveries());
    }

    [Fact]
    public async Task Reconnect_attempts_keep_the_ping_loops_round_whatever_ends_them_sooner()
    {
        // Two reconnects refused after 1 s each: the second begins a round (1.5 s) after the first, not a round after its
        // failure (2.5 s).
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 1);
        var connect = ConnectorTo(server.Server);
        var opened = 0;
        var started = new ConcurrentQueue<long>();
        SocketConnector reconnectsRefusedSlowly = async (pathAndQuery, cancellationToken) =>
        {
            var attempt = Interlocked.Increment(ref opened);
            if (attempt is 3 or 4)
            {
                started.Enqueue(Stopwatch.GetTimestamp());
                await Task.Delay(1000, cancellationToken);
                throw new ConnectFailedException("http-503", new HttpRequestException("refused"));
            }

            return await connect(pathAndQuery, cancellationToken);
        };
        var options = OneRound with
        {
            FinalHold = TimeSpan.FromSeconds(7),
            PingInterval = TimeSpan.FromMilliseconds(500),
            PongPatience = TimeSpan.FromMilliseconds(1000),
        };

        var report = await new LoadRun(options, reconnectsRefusedSlowly, TimeProvider.System).RunAsync(FakePlayers(1), Ct);

        Assert.Equal(new Dictionary<string, long> { ["connect.failed:http-503"] = 2 }, report.Problems());
        var times = started.ToArray();
        var gap = Stopwatch.GetElapsedTime(times[0], times[1]);
        Assert.InRange(gap, TimeSpan.FromMilliseconds(1300), TimeSpan.FromMilliseconds(2000));
    }

    [Fact]
    public async Task A_socket_whose_reading_failed_unexpectedly_is_lost_and_missing_at_the_end()
    {
        // Its read loop ended in an exception no path expected, which its close then throws: the socket must still count
        // as gone — counted open, it hid the socket missing at the end (review P4.6 round 1).
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeFirst: 0);
        var connect = ConnectorTo(server.Server);
        var lobbies = 0;
        SocketConnector firstLobbyFailsReading = async (pathAndQuery, cancellationToken) =>
        {
            var socket = await connect(pathAndQuery, cancellationToken);
            return pathAndQuery.StartsWith("/ws/cardgame", StringComparison.Ordinal) && Interlocked.Increment(ref lobbies) == 1
                ? new ReceiveFailingWebSocket(socket, failingReceive: 8)
                : socket;
        };

        var report = await new LoadRun(Quick, firstLobbyFailsReading, TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        var problems = report.Problems();
        Assert.Equal(1, problems.GetValueOrDefault("lost:InvalidOperationException"));
        Assert.Equal(1, problems.GetValueOrDefault("sockets.missing.at.end"));
    }

    [Fact]
    public async Task An_opening_still_pending_when_the_run_ends_is_a_problem()
    {
        // Review P4.6 round 1: an opening has no timeout of its own — one that never completes was counted nowhere, and a
        // verdict that reads only the problems (V10, V11, bus loss) passed a run that never had its whole load.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeFirst: 0);
        var connect = ConnectorTo(server.Server);
        var lobbies = 0;
        SocketConnector firstLobbyHangs = async (pathAndQuery, cancellationToken) =>
        {
            if (pathAndQuery.StartsWith("/ws/cardgame", StringComparison.Ordinal) && Interlocked.Increment(ref lobbies) == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return await connect(pathAndQuery, cancellationToken);
        };

        // The ramp waits for a player as long as a login may take — half a second here — then the hold begins without it.
        var report = await new LoadRun(Quick with { LoginPatience = TimeSpan.FromMilliseconds(500) }, firstLobbyHangs, TimeProvider.System)
            .RunAsync(FakePlayers(3), Ct);

        Assert.Equal(new Dictionary<string, long> { ["players.missing.at.end"] = 1, ["sockets.missing.at.end"] = 2 }, report.Problems());
        var ramp = report.Phases[0];
        Assert.InRange((ramp.EndedAt - ramp.StartedAt)!.Value, TimeSpan.FromMilliseconds(450), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task A_reconnect_is_not_held_behind_the_ramps_limit_on_openings()
    {
        // Each client reconnects on its own, as 20,000 browsers do: the limit on openings in flight paces the ramp only. Held
        // behind it, a switch at 20,000 sockets measured the generator's queue, not the server (P4.5).
        //
        // Nothing here is waited for by the clock (review T-9: on a loaded machine a pong once took longer than the patience
        // the test gave it). The server closes its twenty sockets when told to, the run in its hold; a reconnection opens
        // only once all twenty are opening at the same time — which, behind a limit of one opening in flight, they never
        // are; and the run is stopped once each has sent a ping, back and counted so.
        using var close = new CancellationTokenSource();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeFirst: 20, closeOn: close);
        var connect = ConnectorTo(server.Server);
        var (opened, opening, back) = (0, 0, 0);
        var allOpening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allBack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SocketConnector reconnectionsTogether = async (pathAndQuery, cancellationToken) =>
        {
            if (Interlocked.Increment(ref opened) <= 20)
            {
                // The ramp's.
                return await connect(pathAndQuery, cancellationToken);
            }

            if (Interlocked.Increment(ref opening) == 20)
            {
                allOpening.TrySetResult();
            }

            await allOpening.Task.WaitAsync(cancellationToken);
            var pinged = 0;
            return new SendsToldWebSocket(await connect(pathAndQuery, cancellationToken), (frame, _) =>
            {
                if (Heartbeat.TryReadPing(frame, binary: true, out long _) && Interlocked.Exchange(ref pinged, 1) == 0 && Interlocked.Increment(ref back) == 20)
                {
                    allBack.TrySetResult();
                }
            });
        };
        var options = Reconnecting with
        {
            Steps = [10],
            MaxConnecting = 1,
            // Longer than the test lasts: the hold, and the round an attempt has to open and log in (ping interval + this).
            FinalHold = TimeSpan.FromMinutes(5),
            PongPatience = TimeSpan.FromMinutes(2),
            ReconnectPause = TimeSpan.FromMilliseconds(100),
            ReconnectSpread = TimeSpan.Zero,
        };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = new LoadRun(options, reconnectionsTogether, TimeProvider.System);
        var running = run.RunAsync(FakePlayers(10), stop.Token);

        try
        {
            await InPhaseAsync(run, "hold-10");
            await close.CancelAsync();
            // Held behind the limit, one reconnection waits for nineteen that cannot begin: this is where it shows.
            await allBack.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        }
        finally
        {
            await stop.CancelAsync();
        }

        var report = await running;

        Assert.Equal(new Dictionary<string, long> { ["run.cut.short"] = 1 }, report.Problems());
        Assert.Equal(20, Assert.Single(report.Phases, p => p.Name == "hold-10").Reconnect.Count);
    }

    [Fact]
    public async Task A_pong_the_servers_close_cut_off_is_the_sockets_end_not_a_late_pong()
    {
        // The server reads the ping, never answers it, and closes the socket (1012) 300 ms after it opened. The wait for that
        // pong ends with the socket — and the socket says it ended as the wait returns: the run counts no "ping.timeout" for
        // it (CI on the VPS, 2026-10-11: one, in the reconnect test below).
        await using var server = await MisbehavingServer.StartAsync(answerPings: false, closeAfter: TimeSpan.FromMilliseconds(300));
        await using var socket = await SimmsSocket.OpenAsync(ConnectorTo(server.Server), "/ws/minigame", json: false, Ct);
        await socket.SendPingAsync(2, Ct);

        Assert.False(await socket.WaitForPongAsync(2, TimeSpan.FromSeconds(30), Ct));
        Assert.True(socket.Ended, "The wait for the pong ended with the socket, which did not say it had ended.");
        Assert.Equal((WebSocketCloseStatus)1012, socket.CloseStatus);
    }

    [Fact]
    public async Task The_clients_pause_is_spread_at_random_so_a_drained_host_gets_no_storm_of_reconnects()
    {
        // Patch 5.1's own (docs/THIET-KE-P4.md §5): 0.5 s, then up to 2 s more.
        Assert.Equal(TimeSpan.FromMilliseconds(500), Quick.ReconnectPause);
        Assert.Equal(TimeSpan.FromSeconds(2), Quick.ReconnectSpread);
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 40);
        var options = Reconnecting with
        {
            Steps = [20],
            FinalHold = TimeSpan.FromSeconds(2.5),
            ReconnectPause = TimeSpan.FromMilliseconds(200),
            ReconnectSpread = TimeSpan.FromMilliseconds(800),
        };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(20), Ct);

        Assert.Empty(report.Problems());
        var reconnects = Assert.Single(report.Phases, p => p.Name == "hold-20").Reconnect;
        Assert.Equal(40, reconnects.Count);
        Assert.True(reconnects.P50 >= 200, $"reconnect p50 {reconnects.P50} ms is shorter than the pause");
        // Forty draws from 200-1000 ms: a median near 600, a maximum near 1000.
        Assert.True(reconnects.Max >= reconnects.P50 + 150, $"reconnect p50 {reconnects.P50} ms, max {reconnects.Max} ms: not spread");
    }

    [Fact]
    public async Task A_lobby_that_comes_back_showing_other_gold_is_a_problem()
    {
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, laterGold: MisbehavingServer.Gold - 1);

        var report = await new LoadRun(Reconnecting, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        Assert.Equal(new Dictionary<string, long> { ["balance.changed"] = 3 }, report.Problems());
        Assert.Equal(0, report.Phases.Sum(p => p.BalancesKept));
    }

    [Fact]
    public async Task A_lobby_login_without_its_cmd_100_is_a_problem()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, userInfo: false);

        var report = await new LoadRun(Quick with { LoginPatience = TimeSpan.FromMilliseconds(300) }, ConnectorTo(server.Server), TimeProvider.System)
            .RunAsync(FakePlayers(3), Ct);

        // The client cannot do without it (LobbyViewController reads As at once); the socket itself is logged in.
        Assert.Equal(new Dictionary<string, long> { ["balance.missing"] = 3 }, report.Problems());
        Assert.Equal(6, Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd);
    }

    [Fact]
    public async Task A_socket_the_client_gives_up_on_for_its_pong_is_reconnected_at_once()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: false, closeAfter: null);
        var options = Reconnecting with { PongPatience = TimeSpan.FromMilliseconds(200), ReconnectPause = TimeSpan.FromSeconds(1) };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // Still a problem: a pong that never came.
        Assert.True(report.Problems().GetValueOrDefault("ping.timeout") > 0);
        Assert.Equal("pong-overdue", Assert.Single(report.Recoveries()).Key);
        // The ping loop reconnects at once, not after patch 5.1's pause (1 s here).
        Assert.All(report.Phases.Where(p => p.Reconnect.Count > 0), p => Assert.True(p.Reconnect.Max < 1000, $"{p.Name}: reconnect max {p.Reconnect.Max} ms"));
    }

    [Fact]
    public async Task A_socket_that_never_comes_back_is_a_problem()
    {
        // Every login on a socket after the first six is refused.
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, refuseLaterLogins: true);
        // An attempt every 150 ms + 300 ms after the first.
        var options = Reconnecting with { PongPatience = TimeSpan.FromMilliseconds(300), FinalHold = TimeSpan.FromSeconds(2.5) };

        var report = await new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(FakePlayers(3), Ct);

        // The one thing here the clock still decides: the six were closed by the server 0.3 s after it accepted them, and
        // the hold lasts 2.5 s.
        Assert.Equal(6, report.Problems().GetValueOrDefault("reconnecting.at.end"));
        Assert.Empty(report.Recoveries());
        // A socket open when the hold ended is an attempt's, its login not answered yet — never one that is back: none
        // ever was. What the hold's last instant catches of an attempt is not this test's to say ("0 sockets at the end"
        // said it, and failed once on a loaded machine: an attempt was open at that instant); that a socket makes one
        // attempt at a time, and no more, is.
        Assert.InRange(Assert.Single(report.Phases, p => p.Name == "hold-3").SocketsAtEnd, 0, 6);
        // And no attempt left its socket open behind it: the run over, every loop ended, not one socket is counted.
        Assert.Equal(0, Assert.Single(report.Phases, p => p.Name == "shutdown").SocketsAtEnd);
    }

    [Fact]
    public async Task The_ping_loop_keeps_trying_a_socket_that_never_comes_back()
    {
        // Every login on a socket after the first six is refused — and the server tells the test of each: by which of the
        // six sockets (its zone, and its player's signature, one a player here) it was sent.
        var refused = new ConcurrentDictionary<string, int>();
        var thrice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await MisbehavingServer.StartAsync(
            answerPings: true, closeAfter: TimeSpan.FromMilliseconds(300), closeFirst: 6, refuseLaterLogins: true,
            refused: logIn =>
            {
                refused.AddOrUpdate($"{logIn[1]}:{logIn[4]!["signature"]}", 1, static (_, count) => count + 1);
                if (refused.Count == 6 && refused.Values.All(count => count >= 3))
                {
                    thrice.TrySetResult();
                }
            });
        PlayerCredentials[] players = [.. FakePlayers(3).Select((player, i) => player with { Signature = "sg_" + new string((char)('E' + i), 43) })];
        // The run ends by what happened, not by the clock — how many attempts fit into a hold is the machine's to say (three
        // of each socket's four were asked of 2.5 s before): its hold outlasts the test, which stops the run once every one
        // of the six sockets has had THREE logins refused. A socket makes one attempt at a time: two of each socket's are
        // over by then.
        var options = Reconnecting with { PongPatience = TimeSpan.FromMilliseconds(300), FinalHold = TimeSpan.FromMinutes(10) };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = new LoadRun(options, ConnectorTo(server.Server), TimeProvider.System).RunAsync(players, stop.Token);

        LoadReport report;
        try
        {
            // No margin, this limit: it ends a wait that would never end by itself (a socket the server never saw again).
            await thrice.Task.WaitAsync(TimeSpan.FromMinutes(2), Ct);
        }
        finally
        {
            await stop.CancelAsync();
            report = await running;
        }

        // Each attempt that is over was counted as it ended: refused — or, its answer not read before the ping loop came
        // round again (0.45 s here), closed as abandoned.
        var over = report.Problems().Where(problem => problem.Key.StartsWith("login.", StringComparison.Ordinal)).Sum(problem => problem.Value);
        Assert.True(over >= 2 * 6, $"only {over} attempts were over: {string.Join(", ", report.Problems())}");
        Assert.Empty(report.Recoveries());
        Assert.Equal(0, Assert.Single(report.Phases, p => p.Name == "shutdown").SocketsAtEnd);
        // Stopped by this test (run.cut.short): how many sockets were being reconnected at that instant is not asked here —
        // a run cut short reads it while its loops are already ending.
        Assert.True(report.CutShort);
    }

    private static PlayerCredentials[] FakePlayers(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new PlayerCredentials($"fake{i:D4}", i, "ws_" + new string('C', 22), "sg_" + new string('D', 43)))];

    /// <summary>A real socket whose Nth send is cut off as .NET reports one an aborted connection cut off: a cancellation.</summary>
    private sealed class SendCutOffWebSocket(WebSocket inner, int cutOffSend) : WebSocket
    {
        private int _sends;

        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _sends) == cutOffSend
                ? Task.FromException(new OperationCanceledException("The operation was aborted."))
                : inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _sends) == cutOffSend
                ? ValueTask.FromException(new OperationCanceledException("The operation was aborted."))
                : inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);
    }

    /// <summary>Waits until the run is in the phase ("hold-3").</summary>
    private static async Task InPhaseAsync(LoadRun run, string phase)
    {
        while (run.Phase != phase)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), Ct);
        }
    }

    /// <summary>The system's clock, which says so each time the run reads the time of day: as a phase ends, and as one begins.</summary>
    private sealed class ReadClock(Action read) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            read();
            return base.GetUtcNow();
        }
    }

    /// <summary>A socket that tells of each send — its bytes, the token it was given — before it goes to <c>inner</c>.</summary>
    private sealed class SendsToldWebSocket(WebSocket inner, Action<ReadOnlyMemory<byte>, CancellationToken> sending) : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            sending(buffer, cancellationToken);
            return inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);
        }

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            sending(buffer, cancellationToken);
            return inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);
        }
    }

    /// <summary>A real socket whose Abort throws: a failure none of the generator's paths expects.</summary>
    /// <summary>A real socket whose sends never arrive: the server hears nothing from it.</summary>
    private sealed class SendsLostWebSocket(WebSocket inner) : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    /// <summary>A real socket whose Nth receive throws what no path of the generator expects.</summary>
    private sealed class ReceiveFailingWebSocket(WebSocket inner, int failingReceive) : WebSocket
    {
        private int _receives;

        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _receives) == failingReceive
                ? ValueTask.FromException<ValueWebSocketReceiveResult>(new InvalidOperationException("Reading failed."))
                : inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);
    }

    private sealed class AbortThrowingWebSocket(WebSocket inner) : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;

        public override string? CloseStatusDescription => inner.CloseStatusDescription;

        public override WebSocketState State => inner.State;

        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => throw new InvalidOperationException("Abort failed.");

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose() => inner.Dispose();

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            inner.ReceiveAsync(buffer, cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);
    }

    private static SocketConnector ConnectorTo(TestServer server) => async (pathAndQuery, cancellationToken) =>
    {
        try
        {
            return await server.CreateWebSocketClient().ConnectAsync(new Uri(server.BaseAddress, pathAndQuery), cancellationToken);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("status code", StringComparison.Ordinal))
        {
            // TestServer: "Incomplete handshake, status code: 401"; a real ClientWebSocket reports the status itself.
            throw new ConnectFailedException("http-" + ex.Message[^3..], ex);
        }
    };

    private static PostgresIdentityService IdentityOver(TestDatabase db)
    {
        var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .Build());
        // Seeding signs players up only: nothing to tell the cluster (a bus never started just queues).
        return new PostgresIdentityService(
            db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
            new PostgresClusterBus(db.App, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared), TimeProvider.System,
            NullLogger<PostgresIdentityService>.Instance);
    }

    /// <summary>The real game host on an in-memory server over the test database, with any <paramref name="settings"/>.</summary>
    private sealed class GameHostOver(TestDatabase db, IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            {
                builder.UseSetting(key, value);
            }
        }
    }

    /// <summary>
    /// A WebSocket server that answers every LogIn in the codec it came in — a lobby's as the real one does, with cmd 100
    /// after <c>[1,true]</c> — then misbehaves on purpose. Only the first <c>closeFirst</c> sockets it accepts are closed;
    /// later ones, the reconnections, can be refused or shown other gold. Tài Xỉu's requests, if <c>taiXiu</c> is given,
    /// are answered with what it returns for them (whether the socket is one of the first, the request's body), after
    /// <c>taiXiuDelay</c> if given; <see cref="Unreadable"/> among them goes out as bytes no codec reads. A lobby's
    /// balance refresh (cmd 310) is answered as the real host answers it, unless <c>answerRefresh</c> is false — or, on
    /// the first sockets, <c>answerFirstRefresh</c> is; <see cref="Refreshes"/> counts them either way. With
    /// <c>closeOnly</c>, only the sockets of the endpoints that begin so ("cardgame": the lobbies) are closed. They are
    /// closed <c>closeAfter</c> their opening, or when <c>closeOn</c> is cancelled.
    /// </summary>
    private sealed class MisbehavingServer : IAsyncDisposable
    {
        public const long Gold = 5_000;

        /// <summary>In Tài Xỉu's answers: a frame of bytes neither codec reads.</summary>
        public static readonly JsonArray Unreadable = [];

        private readonly WebApplication _app;
        private readonly StrongBox<int> _refreshes;

        private MisbehavingServer(WebApplication app, StrongBox<int> refreshes)
        {
            _app = app;
            _refreshes = refreshes;
        }

        public TestServer Server => _app.GetTestServer();

        /// <summary>Balance refreshes (cmd 310) the lobby sockets sent.</summary>
        public int Refreshes => Volatile.Read(ref _refreshes.Value);

        public static async Task<MisbehavingServer> StartAsync(
            bool answerPings, TimeSpan? closeAfter, bool refuseLogins = false, int closeFirst = int.MaxValue, bool refuseLaterLogins = false,
            long? laterGold = null, bool userInfo = true, Func<bool, JsonObject, IEnumerable<JsonArray>>? taiXiu = null,
            bool answerRefresh = true, TimeSpan? taiXiuDelay = null, bool answerFirstRefresh = true, string? closeOnly = null,
            Action<JsonArray>? refused = null, Func<JsonObject>? refreshBalances = null, CancellationTokenSource? closeOn = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            var app = builder.Build();
            app.UseWebSockets();
            var accepted = 0;
            var refreshes = new StrongBox<int>();
            app.Map("/ws/{endpoint}", async (HttpContext http) =>
            {
                using var socket = await http.WebSockets.AcceptWebSocketAsync();
                var first = Interlocked.Increment(ref accepted) <= closeFirst;
                var closes = first && (closeOnly is null || ((string)http.Request.RouteValues["endpoint"]!).StartsWith(closeOnly, StringComparison.Ordinal));
                using var closing = CancellationTokenSource.CreateLinkedTokenSource(closes && closeOn is not null ? closeOn.Token : CancellationToken.None);
                if (closeAfter is { } delay && closes)
                {
                    closing.CancelAfter(delay);
                }

                var buffer = new byte[8192];
                try
                {
                    while (true)
                    {
                        var result = await socket.ReceiveAsync(buffer, closing.Token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                            return;
                        }

                        var json = result.MessageType == WebSocketMessageType.Text;
                        var frame = (JsonArray)(json ? WireCodec.DecodeJson(buffer.AsMemory(0, result.Count)) : WireCodec.DecodeMessagePack(buffer.AsMemory(0, result.Count)))!;
                        var type = frame[0]!.GetValue<long>();
                        List<JsonArray> answers = [];
                        if (type == 1 && (refuseLogins || (refuseLaterLogins && !first)))
                        {
                            // Told of the LogIn frame it refuses, for a test that counts them.
                            refused?.Invoke(frame);
                            answers.Add([1, false, 0, "", "", "refused"]);
                        }
                        else if (type == 1)
                        {
                            answers.Add([1, true]);
                            if (userInfo && frame[1]!.GetValue<string>() == "Simms")
                            {
                                var gold = first ? Gold : laterGold ?? Gold;
                                answers.Add([5, new JsonObject { ["cmd"] = 100, ["As"] = new JsonObject { ["gold"] = gold, ["safe"] = 0 } }]);
                            }
                        }
                        else if (type == 7 && answerPings)
                        {
                            answers.Add([6, frame[2]!.GetValue<long>()]);
                        }
                        else if (type == 6 && taiXiu is not null && frame[2]!.GetValue<string>() == "taixiuPlugin")
                        {
                            answers.AddRange(taiXiu(first, (JsonObject)frame[3]!));
                            if (taiXiuDelay is { } wait)
                            {
                                await Task.Delay(wait, closing.Token);
                            }
                        }
                        else if (type == 6 && frame[2]!.GetValue<string>() == "channelPlugin" && frame[3]!["cmd"]!.GetValue<long>() == 310)
                        {
                            Interlocked.Increment(ref refreshes.Value);
                            if (answerRefresh && (answerFirstRefresh || !first))
                            {
                                answers.Add([5, new JsonObject { ["cmd"] = 310, ["As"] = refreshBalances?.Invoke() ?? new JsonObject { ["gold"] = Gold, ["safe"] = 0 } }]);
                            }
                        }

                        foreach (var answer in answers)
                        {
                            // Unreadable: a lone "]" is no JSON, and 0xC1 the one byte MessagePack never uses.
                            var bytes = ReferenceEquals(answer, Unreadable) ? json ? "]"u8.ToArray() : [0xC1]
                                : json ? WireCodec.EncodeJson(answer) : WireCodec.EncodeMessagePack(answer);
                            await socket.SendAsync(bytes, json ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, CancellationToken.None);
                        }
                    }
                }
                catch (OperationCanceledException) when (closing.IsCancellationRequested)
                {
                    await socket.CloseOutputAsync((WebSocketCloseStatus)1012, "restart", CancellationToken.None);
                }
            });
            await app.StartAsync();
            return new MisbehavingServer(app, refreshes);
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}
