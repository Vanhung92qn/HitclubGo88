using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The socket protocol around the identity and the ledger, with both replaced by fakes and time moved by hand: what a
/// socket does with frames, bounds, deadlines and a slow database, runnable anywhere. The real flows (real identity,
/// real balances) are SocketGatewayTests. The numbers are the contract's (docs/HOP-DONG-DANG-NHAP.md §4), written out:
/// a test that read them from the constants would follow a change of them (review round 2).
/// </summary>
public sealed partial class SocketProtocolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_first_frame_sent_after_a_pause_is_still_answered()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // The server is already waiting for the first frame when it arrives.
        await Task.Delay(300, Ct);
        await SendAsync(socket, Ping(3));

        Assert.Equal("""[6,3]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_first_frame_sent_at_once_is_answered()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, Ping(4));

        Assert.Equal("""[6,4]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_lobby_login_is_answered_then_cmd_100_and_104_follow()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await Task.Delay(100, Ct);
        await SendAsync(socket, LogIn("Simms", "sg_fake"));

        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(104, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_socket_that_never_logs_in_is_closed_with_1008_at_60_s_pings_or_not()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);

        host.Clock.Advance(TimeSpan.FromSeconds(59));
        await PingAsync(socket, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        // A real close frame, not a dropped connection (1006): the client sees why (review round 1).
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_socket_its_logout_leaves_with_no_zone_logged_in_has_60_s_to_log_in_again()
    {
        // Review P4.6 round 1: once logged in, a socket was never closed by the deadline again — after a LogOut it left the
        // registry, so one account could hold any number of them, open for good, and fill the host's socket cap.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());

        // Open at 59 s — the logout's answer still goes out (a logout sent on a closed socket waited forever on a black
        // screen, review round 1) — then closed at 60 s, as a socket that never logged in (§4.5.2). In steps: in one jump a
        // shorter deadline closes the socket while the ping is already answered (mutation d20 of P4.2).
        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(59));
        await PingAsync(socket, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_logout_answered_by_a_login_keeps_the_socket_for_good()
    {
        // The client's re-login (GamePlayManager.ts:284-287): LogOut, then its LogIn at once, on the same socket.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        await LogInAndDrainAsync(socket);

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(120));

        await PingAsync(socket, 2);
    }

    [Fact]
    public async Task A_logout_after_the_socket_logged_in_again_has_60_s_of_its_own()
    {
        // The deadline of a first logout, disarmed by the login after it, must not stand for the next logout: LogIn, LogOut,
        // LogIn, LogOut kept a socket open for good if it did.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        await LogInAndDrainAsync(socket);
        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(90));
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(59));
        await PingAsync(socket, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_login_refused_on_a_socket_that_had_logged_in_gives_it_60_s()
    {
        // A tab return re-logging a login that ended meanwhile: refused (5.2), the socket has no zone logged in left.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, LogIn("Simms", "sg_ended_replaced"));
        Assert.False((await ReceiveAsync(socket))[1]!.GetValue<bool>());

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(59));
        await PingAsync(socket, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_logout_of_one_zone_while_the_other_stays_logged_in_starts_no_deadline()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        await SendAsync(socket, Frame(2, "MiniGame"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(120));

        // The lobby is still logged in.
        await PingAsync(socket, 2);
    }

    [Fact]
    public async Task Logouts_over_and_over_keep_the_deadline_of_the_first()
    {
        // Each LogOut starting a deadline of its own, a client sending them every 30 s stayed open for good — and each
        // started a timer.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(30));
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(29));
        await PingAsync(socket, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_client_that_never_answers_a_close_is_cut_off_5_s_later()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);
        host.Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));

        // The test client never sends its own close.
        host.Clock.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(200, Ct);
        Assert.Equal(0, host.Logs.Count("Socket session ended"));
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        await host.Logs.WaitForAsync("Socket session ended");
    }

    [Fact]
    public async Task More_than_40_frames_at_once_close_the_socket_after_answering_40()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        for (var i = 1; i <= 41; i++)
        {
            await SendAsync(socket, Ping(i));
        }

        for (var i = 1; i <= 40; i++)
        {
            Assert.Equal($"[6,{i}]", (await ReceiveAsync(socket)).ToJsonString());
        }

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "too many frames"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task The_frame_budget_earns_10_frames_a_second()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 40; i++)
            {
                await PingAsync(socket, i);
            }

            host.Clock.Advance(TimeSpan.FromSeconds(4));
        }
    }

    [Fact]
    public async Task After_the_burst_100_ms_earn_exactly_one_more_frame()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        for (var i = 0; i < 40; i++)
        {
            await PingAsync(socket, i);
        }

        host.Clock.Advance(TimeSpan.FromMilliseconds(100));
        await PingAsync(socket, 40);
        await SendAsync(socket, Ping(41));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "too many frames"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task Pings_are_answered_while_a_login_waits_on_the_database()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_slow"));
        await host.Identity.SlowCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // Round 1 handled frames one by one: a pong waited behind the database, and past 5 s the client reconnected.
        await PingAsync(socket, 9);
    }

    [Fact]
    public async Task A_login_the_database_answers_late_is_answered_never_refused()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // Two attempts never answered (each given up after 5 s), the third answered.
        await SendAsync(socket, LogIn("Simms", "sg_flaky"));
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromSeconds(30));

        Assert.Equal(WebSocketMessageType.Binary, type);
        // Round 1 answered "busy" after 3 s: a LogIn failure the client takes for a logout (IS_LAST_LOGIN_SUCCEED = false).
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(3, host.Identity.Calls("sg_flaky"));
    }

    [Fact]
    public async Task A_login_retries_the_database_every_5_s_budget_after_backing_off_half_a_second_then_doubling()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_slow"));
        for (var steps = 0; host.Identity.CallTimes("sg_slow").Count < 6 && steps < 4_000; steps++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(25));
            await Task.Delay(3, Ct);
        }

        // Each attempt is cut at 5 s; the pauses between them are 0.5, 1, 2, 4 and 8 s. Compared interval by interval:
        // the server registers each timer a moment after the clock moved, and on a loaded machine that lag adds up
        // (absolute offsets drifted 0.2 s on CI).
        var times = host.Identity.CallTimes("sg_slow");
        Assert.Equal(6, times.Count);
        var intervals = times.Zip(times.Skip(1), (earlier, later) => (later - earlier).TotalSeconds).ToList();
        foreach (var (actual, expected) in intervals.Zip(ExpectedAttemptIntervals))
        {
            Assert.InRange(actual, expected - 0.25, expected + 0.25);
        }
    }

    [Fact]
    public async Task A_login_the_database_never_answers_waits_answering_pings_and_closes_1013_only_after_10_minutes()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_slow"));
        for (var i = 0; i < 120; i++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2, Ct);
        }

        // 30 s in: still waiting — round 2 answered "busy" here, which the client takes for a logout, and every recovery
        // of the client lands on a fresh socket the server cannot tell from a first login (review round 3).
        await PingAsync(socket, 30);
        var (type, _, advanced) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(11), TimeSpan.FromSeconds(1));

        Assert.Equal(WebSocketMessageType.Close, type);
        Assert.Equal((WebSocketCloseStatus)1013, socket.CloseStatus);
        // Up to one attempt and pause past the 10 minutes, plus the lag a loaded machine adds to each timer.
        Assert.InRange(TimeSpan.FromSeconds(30) + advanced, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void A_login_gives_up_past_10_minutes_of_waiting_not_before()
    {
        // The rule alone: the test above cannot tell it from "the next pause would cross 10 minutes" — on a loaded machine
        // the timers' lag carries either past 10:00 (review round 6).
        Assert.False(SocketSession.PatienceExhausted(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1)));
        Assert.True(SocketSession.PatienceExhausted(TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public async Task A_login_still_waiting_at_the_deadline_holds_it_off_and_one_refused_after_it_closes_at_once()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // The database fails for about 70 s, then answers "no such signature": the deadline passed meanwhile.
        await SendAsync(socket, LogIn("Simms", "sg_late_refused"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(3));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.SessionEnded}"]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString(Unescaped));
        Assert.True(advanced > TimeSpan.FromSeconds(60), $"Answered after {advanced}: the deadline was meant to have passed.");
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket));
    }

    [Theory]
    [InlineData("sg_bug")]               // a broken invariant (a player without a ledger account), a bug
    [InlineData("sg_undefined_table")]   // 42P01: a migration missing
    [InlineData("sg_bad_password")]      // 28P01: a password rotated
    public async Task A_login_failing_for_a_reason_other_than_the_database_closes_1011_without_retrying(string signature)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // These fail again however long one waits.
        await SendAsync(socket, LogIn("Simms", signature));

        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveCloseAsync(socket));
        Assert.Equal(1, host.Identity.Calls(signature));
    }

    [Theory]
    [InlineData("sg_refused_twice", "SocketException")]   // the connection refused: the database restarting
    [InlineData("sg_starting_twice", "57P03")]            // the database starting up
    public async Task A_login_waits_out_a_database_that_refuses_connections_or_is_starting_up(string signature, string named)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // Taken for "not transient", these closed with 1011 at once and the client reconnected into the same wall.
        await SendAsync(socket, LogIn("Simms", signature));
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromSeconds(30));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(3, host.Identity.Calls(signature));
        // One line saying what failed, no stack trace: during an outage every waiting LogIn writes one (review round 5).
        Assert.Contains(host.Logs.AtLevel(LogLevel.Warning), line => line.StartsWith("A LogIn's database work failed (", StringComparison.Ordinal)
            && line.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_login_on_a_database_failing_at_once_pauses_half_a_second_then_doubling_up_to_8_s()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // No budget to wait out here: the pauses alone set the pace, and without them the LogIn would hammer a database
        // that refuses every connection.
        await SendAsync(socket, LogIn("Simms", "sg_refused_forever"));
        // Fine steps: a pause is short, and each step the server lags behind the clock adds to the interval measured.
        for (var steps = 0; host.Identity.CallTimes("sg_refused_forever").Count < 7 && steps < 6_000; steps++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(10));
            await Task.Delay(2, Ct);
        }

        var times = host.Identity.CallTimes("sg_refused_forever");
        Assert.Equal(7, times.Count);
        var intervals = times.Zip(times.Skip(1), (earlier, later) => (later - earlier).TotalSeconds).ToList();
        foreach (var (actual, expected) in intervals.Zip(ExpectedPauses))
        {
            Assert.InRange(actual, expected - 0.2, expected + 0.2);
        }
    }

    [Fact]
    public async Task A_lobby_login_on_a_database_answering_each_query_in_3_s_is_answered_at_the_first_attempt()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // The signature, then the balances, 3 s each. One 5 s budget over both cut every attempt at the second read: the
        // LogIn never ended although the database answered every query (review round 4).
        await SendAsync(socket, LogIn("Simms", "sg_each_3s"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(1));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(1, host.Identity.Calls("sg_each_3s"));
        // No upper bound: on a loaded machine the server registers each 3 s timer late on the moving clock.
        Assert.True(advanced >= TimeSpan.FromSeconds(6), $"Answered after {advanced}: two queries of 3 s each cannot.");
    }

    [Fact]
    public async Task A_balance_read_that_never_answers_is_cut_at_5_s_and_the_login_tried_again()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // Each query has its own budget — the balance read too: unbounded, one that hung held the LogIn for good. The read
        // that never answers is every statement the first attempt's ask goes in — one a read's budget, since a statement
        // that hangs is left behind and its ask read again (review B2-1) — not only the first of them.
        await SendAsync(socket, LogIn("Simms", "sg_balance_stuck_an_attempt"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(1));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(2, host.Identity.Calls("sg_balance_stuck_an_attempt"));
        Assert.True(advanced >= TimeSpan.FromSeconds(5.5), $"Answered after {advanced}: the first attempt waits out its 5 s budget.");
    }

    /// <summary>
    /// Review B2-1, as a player meets it: ONE balance read that never answers — a connection dead without a reset — cost
    /// its LogIn the whole 5 s budget and a second attempt. Its statement is left behind at a read's budget and the ask
    /// read again: the LogIn is answered at its FIRST attempt, a read's budget later.
    /// </summary>
    [Fact]
    public async Task A_balance_read_that_hangs_once_costs_the_login_a_reads_budget_and_no_second_attempt()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_balance_stuck_once"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(1));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(1, host.Identity.Calls("sg_balance_stuck_once"));
        // The statement that hangs, and the one that answered. Not "exactly two", and no upper bound on the clock: this
        // clock moves by itself while the host works, and on a loaded machine a lane that is slow to be scheduled may
        // leave its second statement too — what is held is ONE attempt, and no answer before the first was left.
        Assert.True(host.Ledger.Reads >= 2, $"{host.Ledger.Reads} balance read(s): the one that hangs was never left behind.");
        Assert.True(advanced >= CoalescedRead.Budget, $"Answered after {advanced}: before the read that hangs was left behind.");
    }

    [Fact]
    public async Task A_client_that_drops_its_socket_while_a_login_waits_on_the_database_ends_the_session_at_once()
    {
        await using var host = new FakeHost();
        var socket = await host.ConnectAsync();
        await SendAsync(socket, LogIn("Simms", "sg_slow"));
        await host.Identity.SlowCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // The clock stands still: only the session's end may stop the query — a budget alone would hold it 5 s more.
        socket.Abort();
        socket.Dispose();

        await host.Logs.WaitForAsync("Socket session ended");
    }

    [Fact]
    public async Task Seven_unserved_requests_and_a_refresh_behind_a_waiting_login_all_keep_their_place()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await SendAsync(socket, LogIn("Simms", "sg_late_ok"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_late_ok") > 0);

        // Eight zone requests may wait: none of these is dropped, so the refresh is answered once the login is.
        for (var i = 0; i < 7; i++)
        {
            await SendAsync(socket, UnservedRequest());
        }

        await SendAsync(socket, RefreshMoney());
        await PingAsync(socket, 1);
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(8));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task Minigame_logins_repeated_behind_one_waiting_on_the_database_fold_into_it_and_never_close_the_socket()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_late_ok"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_late_ok") > 0);

        // The minigame logs in again at every tab return, answered or not (CCMiniGameRoot.ts:57-60): queued one by one,
        // the 17th behind a LogIn waiting out the database closed the socket "too many requests" (review round 5).
        for (var i = 0; i < 30; i++)
        {
            await SendAsync(socket, LogIn("MiniGame", "sg_late_ok"));
        }

        await PingAsync(socket, 1);
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(8));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        // One answer for them all.
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
    }

    [Fact]
    public async Task A_balance_refresh_on_a_database_that_stopped_answering_logs_one_warning_not_an_error()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Ledger.Unanswering = true;
        var readsBefore = host.Ledger.Reads;

        await SendAsync(socket, RefreshMoney());
        // The budget's timer starts with the read: the clock moves only once it has.
        await WaitUntilAsync(() => host.Ledger.Reads > readsBefore);
        for (var step = 0; step < 30; step++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2, Ct);
        }

        // Unanswered — the label keeps its value — and an Error with a stack trace for each refresh of every socket buried
        // the real errors during an outage (review round 5). Told twice, a Warning each, however many statements and
        // asks: no statement FAILED — each was left behind at a read's budget and the ask read again (review B2-1), so
        // the first line is of the reads left behind (those after the first are held back for the next line); and the
        // ask ended at its own budget with no failed read to say so — the second (B2-4). After the ask had its end, so
        // the lines may follow the sentinel's reply.
        const string LeftBehind = "Balances: 1 read(s) of 1 key(s) did not come back within 1000 ms since the last line like this one: "
            + "each is left behind with its place at the database door, and its asks go in the next read";
        const string Unanswered = "Balances: 1 ask(s) went unanswered since the last line like this one: each waited out the database budget before a read answered it";
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
        // The second line comes when the lane passes the ask that ended: at the budget of the statement then in flight —
        // armed when the lane sent it, which on a loaded machine may be later on this moving clock than its ask's end.
        // Up to two seconds more of it; no statement is sent any more (the lane holds no ask), so no line either.
        for (var step = 0; step < 8 && !host.Logs.AtLevel(LogLevel.Warning).Contains(Unanswered); step++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(20, Ct);
        }

        await host.Logs.WaitForAsync(Unanswered);
        Assert.Empty(host.Logs.Errors());
        Assert.Equal([LeftBehind, Unanswered], host.Logs.AtLevel(LogLevel.Warning));
    }

    [Fact]
    public async Task A_balance_refresh_failing_for_another_reason_stays_an_error()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Ledger.Broken = true;

        // A missing table is no slow database: among a storm's warnings it would go unseen.
        await SendAsync(socket, RefreshMoney());

        const string Failed = "Balances of 1 key(s) not read, for a reason other than the database being unavailable; their asks go unanswered";
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
        await host.Logs.WaitForAsync(Failed);
        Assert.Equal([Failed], host.Logs.Errors());
    }

    [Fact]
    public async Task A_minigame_login_after_a_logout_is_answered_although_one_before_the_logout_still_waits()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_late_ok"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_late_ok") > 0);

        // A LogOut between two LogIns of one signature: the second is a new login, not the waiting one again — folded into
        // it, it went unanswered and the zone stayed logged out (review round 6).
        await SendAsync(socket, Frame(2, "MiniGame"));
        await SendAsync(socket, LogIn("MiniGame", "sg_late_ok"));
        await PingAsync(socket, 1);
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(8));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_balance_refresh_dropped_behind_a_waiting_login_leaves_the_next_one_answered()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await SendAsync(socket, LogIn("Simms", "sg_late_ok"));
        // Out of the queue first: a LogIn still waiting there counts among the eight (review round 5: a flaky test).
        await WaitUntilAsync(() => host.Identity.Calls("sg_late_ok") > 0);
        for (var i = 0; i < 8; i++)
        {
            await SendAsync(socket, UnservedRequest());
        }

        // The ninth zone request finds no place and is dropped: a refresh never queued must not be counted as waiting,
        // or every later one would be folded into it and never answered.
        await SendAsync(socket, RefreshMoney());
        await PingAsync(socket, 1);
        // Answered at about 92 s; far more is allowed: on a loaded machine the retries' timers fall behind the clock.
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(8));
        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        // The queued requests handled (and ignored) before the next refresh comes.
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);

        await SendAsync(socket, RefreshMoney());

        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task Polls_behind_a_login_waiting_out_the_database_never_close_the_socket_and_a_logout_still_finds_a_place()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // The database fails for 90 s. A client polls every 5 s meanwhile, as an open table list did until P4.4 answered it
        // (TableListView.ts:256-265): the 17th poll filled the queue behind the waiting LogIn and closed the socket "too many
        // requests" (review round 4).
        await SendAsync(socket, LogIn("Simms", "sg_late_ok"));
        for (var poll = 0; poll < 17; poll++)
        {
            await SendAsync(socket, UnservedRequest());
            for (var step = 0; step < 20; step++)
            {
                host.Clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(2, Ct);
            }

            await PingAsync(socket, poll);
        }

        // A recovery's LogOut — a tab return re-logs in with LogOut first (GamePlayManager.ts:284-287) — still gets in.
        await SendAsync(socket, Frame(2, "Simms"));
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(7));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(104, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_minigame_relogin_with_the_signature_it_holds_is_answered_without_the_database()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());

        // Re-sent at every lobby (re)login and every tab return (MiniGameNodeController.ts:831, CCMiniGameRoot.ts:57-60).
        for (var i = 0; i < 20; i++)
        {
            await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        }

        Assert.Equal(1, host.Identity.Calls("sg_fake"));
    }

    [Fact]
    public async Task Logins_that_read_the_database_get_10_at_once_then_one_every_5_s()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        for (var i = 0; i < 10; i++)
        {
            await LogInAndDrainAsync(socket);
        }

        host.Clock.Advance(TimeSpan.FromSeconds(5));
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, LogIn("Simms", "sg_fake"));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "too many requests"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task Balance_refreshes_get_10_then_one_a_second_and_one_over_budget_is_dropped_never_closing()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        for (var i = 0; i < 10; i++)
        {
            await SendAsync(socket, RefreshMoney());
            Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
        }

        // The 11th within the second: no answer — the label keeps its value — and never a close (review round 2: the
        // client sends one after every mini-slot spin and Tài Xỉu bet).
        await SendAsync(socket, RefreshMoney());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await SendAsync(socket, RefreshMoney());

        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_burst_of_balance_refreshes_is_folded_into_one_waiting_and_the_socket_stays_open()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);

        // Thirty at once: queued one by one they would overflow the 16 frames that may wait for the database.
        for (var i = 0; i < 30; i++)
        {
            await SendAsync(socket, RefreshMoney());
        }

        await Task.Delay(300, Ct);
        await SendAsync(socket, Ping(77));
        var refreshes = 0;
        while (true)
        {
            var frame = await ReceiveAsync(socket);
            if (frame.ToJsonString() == "[6,77]")
            {
                break;
            }

            Assert.Equal(RefreshReply, frame.ToJsonString());
            refreshes++;
        }

        Assert.InRange(refreshes, 1, 10);
    }

    [Fact]
    public async Task A_lobbys_login_and_its_refresh_are_both_asks_of_the_balance_reader_and_show_in_the_hosts_numbers()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, RefreshMoney());
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());

        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.balance.asks|answered") >= 2);

        // Two asks, each alone here: two reads of one player — what a line shows of every read when the asks that wait
        // together are NOT read together (docs/VAN-HANH.md).
        Assert.Equal(2, metrics.Total("realtime.balance.asks|answered"));
        Assert.Equal(2, metrics.Sizes("realtime.balance.read.players"));
        Assert.Equal(1, metrics.LargestSize("realtime.balance.read.players"));
        Assert.Equal(2, host.Ledger.Reads);
    }

    /// <summary>
    /// The host carries the reader of the players' own positions (review P-4, P-5), started: an ask is answered — here by
    /// a store that has no round, with "no bet". Not started, nothing would ever read the ask.
    /// </summary>
    [Fact]
    public async Task The_host_starts_the_reader_of_the_players_own_positions()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        var positions = host.Services.GetRequiredService<Platform.GameHost.Games.TaiXiu.TaiXiuPositionReader>();

        Assert.Null(await positions.AskAsync((1, 42), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    /// <summary>
    /// A cmd 310 is timed where its socket has the answer (review B-4): from its frame read off the socket to its answer
    /// queued for sending — its wait for the work loop's turn and the reader's wait both inside. The reader's own number
    /// stops when an answer is SET: at 30 ms it said nothing of a host whose pool held the answer back. One left
    /// unanswered is not timed.
    /// </summary>
    [Fact]
    public async Task A_balance_refresh_is_timed_from_its_frame_read_to_its_answer_queued_and_not_when_it_goes_unanswered()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Ledger.ReadGate = gate;

        // One refresh, its read held; and a second behind it in the socket's work queue — not folded into the first, whose
        // turn has come. 300 ms pass on the host's clock; then the database answers.
        await SendAsync(socket, RefreshMoney());
        await host.Ledger.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await SendAsync(socket, RefreshMoney());
        // The pong is the read loop's: the frame before it has been read, and waits for its turn.
        await PingAsync(socket, 1);
        host.Clock.Advance(TimeSpan.FromMilliseconds(300));
        host.Ledger.ReadGate = null;
        gate.SetResult();
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());

        // And one that goes unanswered: the label keeps its value, nothing is timed.
        host.Ledger.Broken = true;
        await SendAsync(socket, RefreshMoney());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);

        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.balance.asks|failed") >= 1 && m.Samples("realtime.refresh.duration") >= 2);
        // Both waited 300 ms from their frame: the first in the reader, the second for its turn — which its own ask,
        // read at once, does not show.
        Assert.Equal(2, metrics.Samples("realtime.refresh.duration"));
        Assert.Equal((300, 300), (metrics.Median("realtime.refresh.duration"), metrics.Longest("realtime.refresh.duration")));
        Assert.InRange(metrics.Median("realtime.balance.ask.duration"), 0, 1);
    }

    [Theory]
    [InlineData("80")]                              // {}
    [InlineData("91-01")]                           // [1]: no zone
    [InlineData("92-A1-78-A5-53-69-6D-6D-73")]      // ["x", "Simms"]: the type is not a number
    [InlineData("92-01-02")]                        // [1, 2]: the zone is not text
    [InlineData("82-A1-61-01-A1-61-02")]            // a key twice
    public async Task A_frame_the_client_cannot_have_sent_closes_the_socket_with_1007(string hex)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await socket.SendAsync(Convert.FromHexString(hex.Replace("-", "", StringComparison.Ordinal)), WebSocketMessageType.Binary, true, Ct);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, (await ReceiveCloseAsync(socket)).Status);
    }

    [Theory]
    [InlineData("""[1,"Simms","","",{"signature":"sg_fake","signature":"sg_fake"}]""")] // a key twice (review round 1)
    [InlineData("""[7,"\uD800",1,0]""")]                                                 // a lone surrogate (review round 2)
    [InlineData("""[7,"Simms",1,{"\uDC00":1}]""")]
    public async Task A_json_frame_the_client_cannot_have_sent_closes_the_socket_with_1007(string frame)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // Read with a plain indexer, these threw out of the endpoint, their text in the host's error log.
        await socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, Ct);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, (await ReceiveCloseAsync(socket)).Status);
    }

    [Fact]
    public async Task A_frame_of_8192_bytes_is_handled_and_one_byte_more_closes_the_socket_with_1009()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await socket.SendAsync(PaddedPing(8192), WebSocketMessageType.Text, true, Ct);
        Assert.Equal("""[6,5]""", (await ReceiveTextAsync(socket)).ToJsonString());
        await socket.SendAsync(PaddedPing(8193), WebSocketMessageType.Text, true, Ct);

        Assert.Equal(WebSocketCloseStatus.MessageTooBig, (await ReceiveCloseAsync(socket)).Status);
    }

    [Fact]
    public async Task A_login_reply_the_server_cannot_encode_closes_the_socket_with_1011_and_sends_none_of_it()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // Player 43's balance is beyond what the client can hold — the database forbids it, the fake does not.
        await SendAsync(socket, LogIn("Simms", "sg_huge"));

        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveCloseAsync(socket));
    }

    [Fact]
    public async Task A_refresh_reply_the_server_cannot_encode_closes_the_socket_with_1011()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        // An entry since the LogIn left main beyond what the client can hold.
        host.Ledger.Hold(new PlayerBalances(42, Gold: FakeLedger.BeyondJavaScript, GoldSeq: 2, Safe: 0, SafeSeq: 0));

        // Round 1 logged it as a failed read and answered nothing: a server fault is a 1011, whatever frame met it.
        await SendAsync(socket, RefreshMoney());

        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveCloseAsync(socket));
        // The only trace of a handler's bug: its Error line, once, after the close was asked for (review P4.6 round 8).
        await host.Logs.WaitForAsync("Socket closed: handling a frame failed");
        Assert.Single(host.Logs.AtLevel(LogLevel.Error), line => line == "Socket closed: handling a frame failed");
    }

    [Fact]
    public async Task The_17th_logged_in_session_of_one_login_closes_the_oldest()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 17; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await LogInAndDrainAsync(sockets[i]);
            }

            // The oldest goes, not the newest: a player's dead sockets after a network switch must not lock them out.
            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), await ReceiveCloseAsync(sockets[0]));
            await PingAsync(sockets[1], 1);
            await PingAsync(sockets[16], 2);
            // Told by the evicted socket itself, once its close went out (review P4.6 round 8).
            await host.Logs.WaitForAsync("Socket closed: a newer session of the same login took its place");
            Assert.Equal(1, host.Logs.Count("Socket closed: a newer session of the same login took its place"));
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task Sockets_logging_in_and_out_over_and_over_keep_their_places_so_the_17th_closes_the_oldest()
    {
        // Review P4.6 round 2: counted by the zones logged in, a socket that logged in and straight out again held a place
        // only between the two frames — the cap never fired, each logout gave it 60 s more (A1), and one account kept any
        // number of sockets open: the host's cap filled, 503 for everyone else.
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 17; i++)
            {
                sockets.Add(await host.ConnectAsync("/ws/minigame"));
                await SendAsync(sockets[i], LogIn("MiniGame", "sg_fake"));
                Assert.Equal("""[1,true]""", (await ReceiveAsync(sockets[i])).ToJsonString());
                await SendAsync(sockets[i], Frame(2, "MiniGame"));
                Assert.Equal("""[2,true,0]""", (await ReceiveAsync(sockets[i])).ToJsonString());
            }

            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), await ReceiveCloseAsync(sockets[0]));
            await PingAsync(sockets[1], 1);
            await PingAsync(sockets[16], 2);
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_socket_that_logs_into_another_login_gives_up_its_place_under_the_first()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 16; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await LogInAndDrainAsync(sockets[i]);
            }

            // One of the sixteen moves to login 3: login 1 holds fifteen places, and a new socket of it closes nobody.
            await SendAsync(sockets[5], Frame(2, "Simms"));
            Assert.Equal("""[2,true,0]""", (await ReceiveAsync(sockets[5])).ToJsonString());
            await LogInAndDrainAsync(sockets[5], json: false, signature: "sg_other");
            sockets.Add(await host.ConnectAsync());
            await LogInAndDrainAsync(sockets[16]);

            for (var i = 0; i < sockets.Count; i++)
            {
                await PingAsync(sockets[i], i);
            }
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_socket_that_ends_gives_up_its_place()
    {
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        var sockets = new List<WebSocket>();
        for (var i = 0; i < 3; i++)
        {
            sockets.Add(await host.ConnectAsync());
            await LogInAndDrainAsync(sockets[i]);
        }

        Assert.Equal(3, registry.PlacesOf(1));
        foreach (var socket in sockets)
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        }

        await WaitUntilAsync(() => registry.PlacesOf(1) == 0);
        DisposeAll(sockets);
    }

    [Fact]
    public async Task Sockets_that_never_log_in_never_close_a_logged_in_one_of_the_same_handle()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            using var player = await host.ConnectAsync();
            await LogInAndDrainAsync(player);

            // A handle is no secret (HOP-DONG §2): keyed by it, these evicted the player's sockets (review round 3).
            for (var i = 0; i < 20; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await PingAsync(sockets[i], i);
            }

            await PingAsync(player, 99);
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_socket_counts_under_the_login_it_logged_into_not_the_handle_it_was_admitted_with()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            // Admitted with the same handle as the others, logged in as another login (the client reuses an open
            // minigame socket for the next account, MGNH:41, 68).
            using var other = await host.ConnectAsync();
            await SendAsync(other, LogIn("MiniGame", "sg_other"));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(other)).ToJsonString());

            for (var i = 0; i < 17; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await LogInAndDrainAsync(sockets[i]);
            }

            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), await ReceiveCloseAsync(sockets[0]));
            await PingAsync(other, 7);
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_minigame_relogin_at_the_cap_with_another_signature_of_the_login_evicts_neither_a_neighbour_nor_itself()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 15; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await LogInAndDrainAsync(sockets[i]);
            }

            using var minigame = await host.ConnectAsync("/ws/minigame");
            await SendAsync(minigame, LogIn("MiniGame", "sg_fake"));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());

            // 16 sessions of login 1: the cap. After a tab return the minigame logs in again with what the login now
            // answers: registered before its old place was given up, it counted twice and evicted the oldest (round 4).
            await SendAsync(minigame, LogIn("MiniGame", "sg_fake_rotated"));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());

            await PingAsync(minigame, 1);
            await PingAsync(sockets[0], 2);
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Theory]
    [InlineData("ws_down", "SocketException", false)]                          // the connection refused
    [InlineData("ws_slow", "no answer within the admission budget", false)]   // no answer within 5 s
    [InlineData("ws_slow", "no answer within the admission budget", true)]    // ... reaching the host late, as in a loaded run
    public async Task An_opening_whose_admission_query_fails_is_refused_503_logged_in_one_line_and_nothing_escapes_to_the_host(
        string handle,
        string named,
        bool late)
    {
        // Late: the opening reaches the host's pipeline once the clock has moved past twice the budget, or after 2 s of
        // real time — what a loaded run does to a request, which the server serves on its own threads.
        await using var host = new FakeHost(arrival: late
            ? clock => Task.WhenAny(Task.Delay(TimeSpan.FromSeconds(10), clock, Ct), Task.Delay(TimeSpan.FromSeconds(2), Ct))
            : null);

        var opening = host.ConnectAsync(token: handle);

        // The budget (5 s of the host's clock) starts where the admission starts, once the opening has reached the host: the
        // clock moves after that. Moved before — the test's forty steps were over in a fraction of a second, before a
        // loaded run's request came in — the budget began past the moves and never ran out: the opening hung, the wait
        // below gave up, and the test failed in full runs only.
        await WaitUntilAsync(() => host.Identity.HandleChecks > 0 || opening.IsCompleted);
        for (var i = 0; i < 40 && !opening.IsCompleted; i++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }

        // Bounded: an admission without its budget would leave the opening hanging (the mutation run hung on it once).
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => opening.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Contains("503", refused.Message, StringComparison.Ordinal);
        Assert.Empty(host.Logs.Errors());
        // What failed, in the line: to the browser a 503 looks like any refused opening (review round 4).
        Assert.Contains(host.Logs.AtLevel(LogLevel.Warning), line => line.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_opening_whose_admission_query_fails_for_another_reason_is_refused_503_and_logged_as_an_error()
    {
        await using var host = new FakeHost();

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_broken"));

        Assert.Contains("503", refused.Message, StringComparison.Ordinal);
        // A missing migration is no slow database: one Warning among a storm's would hide it.
        Assert.Equal(
            ["Socket opening refused with 503: the admission query failed for a reason other than the database being unavailable"],
            host.Logs.Errors());
    }

    [Fact]
    public async Task A_client_that_drops_its_socket_ends_the_session_without_an_error_in_the_host()
    {
        await using var host = new FakeHost();
        var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);

        socket.Abort();
        socket.Dispose();
        await host.Logs.WaitForAsync("Socket session ended");

        // ~150 "unhandled exception" lines per run once hid that kind of escape in the noise (review round 3).
        Assert.Empty(host.Logs.Errors());
    }

    [Fact]
    public async Task Openings_from_one_address_past_its_bucket_are_refused_429_before_any_query_and_others_still_get_in()
    {
        // A bucket of 5 refilled by 1 a minute (the settings the staging stack raises for its load generator, whose every
        // socket comes from one address): the 5 at once get in, the 6th does not.
        await using var host = new FakeHost(new Dictionary<string, string?>
        {
            [RealtimeOptions.OpeningsBurstKey] = "5",
            [RealtimeOptions.OpeningsPerMinuteKey] = "1",
        });
        for (var i = 0; i < 5; i++)
        {
            using var socket = await host.ConnectAsync(forwardedFor: "203.0.113.1");
            socket.Abort();
        }

        var queriesBefore = host.Identity.HandleChecks;
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(forwardedFor: "203.0.113.1"));
        // Through UsePlatformForwardedHeaders, as behind Caddy: without it every player would share Caddy's address.
        using var other = await host.ConnectAsync(forwardedFor: "203.0.113.2");

        Assert.Contains("429", refused.Message, StringComparison.Ordinal);
        Assert.Equal(queriesBefore + 1, host.Identity.HandleChecks);
    }

    [Fact]
    public async Task A_reconnection_wave_of_150_players_behind_one_address_gets_back_in_at_once()
    {
        // Review P4.6 round 5 (A5-1): a gamehost deploy closes every socket within 10 s and each comes back within 2.5 s
        // more — on a fixed 120 a minute, the players of one address past the 60th waited a minute and more.
        await using var host = new FakeHost();
        for (var i = 0; i < 300; i++)
        {
            using var socket = await host.ConnectAsync(forwardedFor: "203.0.113.1");
            socket.Abort();
        }
    }

    [Fact]
    public async Task Balance_refreshes_sent_while_the_work_loop_waits_are_folded_into_one_answered_after_it()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);

        // The work loop held by a minigame LogIn on a database that answers its third call only.
        await SendAsync(socket, LogIn("MiniGame", "sg_flaky"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_flaky") > 0);
        for (var i = 0; i < 5; i++)
        {
            await SendAsync(socket, RefreshMoney());
        }

        // Frames are read in order: the pong says the five went through the read loop.
        await PingAsync(socket, 1);
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(2));
        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());

        // Five sent while one waited, one answer. Five fit in the eight places of the queue and in the budget: only the
        // fold keeps each from costing a read (the burst of thirty cannot show it — the places and the budget cap it too).
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
    }

    [Fact]
    public async Task The_database_gate_lets_24_queries_run_at_once_and_the_others_wait_their_turn_with_pings_answered()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            // All opened first: an opening's admission query goes through the gate too.
            for (var i = 0; i < 30; i++)
            {
                sockets.Add(await host.ConnectAsync());
            }

            foreach (var socket in sockets)
            {
                await SendAsync(socket, LogIn("Simms", "sg_hold"));
            }

            await WaitUntilAsync(() => host.Identity.Calls("sg_hold") >= 24);
            // Time for more to slip through, were the gate wider.
            await Task.Delay(300, Ct);
            Assert.Equal(24, host.Identity.Calls("sg_hold"));
            foreach (var socket in sockets)
            {
                await PingAsync(socket, 1);
            }

            host.Identity.Hold.SetResult();
            // The six that waited get in as permits come back.
            await WaitUntilAsync(() => host.Identity.Calls("sg_hold") == 30);
        }
        finally
        {
            host.Identity.Hold.TrySetResult();
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_login_waiting_at_a_full_database_gate_fails_at_its_5_s_budget_like_a_slow_database_and_gets_in_later()
    {
        const string Waiting = "A LogIn's database work failed (no answer within the database budget); it waits and tries again until the database answers";
        await using var host = new FakeHost();
        var holders = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 24; i++)
            {
                holders.Add(await host.ConnectAsync());
            }

            using var socket = await host.ConnectAsync();
            foreach (var holder in holders)
            {
                await SendAsync(holder, LogIn("Simms", "sg_hold"));
            }

            await WaitUntilAsync(() => host.Identity.Calls("sg_hold") == 24);
            await SendAsync(socket, LogIn("Simms", "sg_fake"));
            for (var step = 0; step < 80 && host.Logs.Count(Waiting) == 0; step++)
            {
                host.Clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(5, Ct);
            }

            // The wait for a permit is part of the query's budget: past it the LogIn fails as on a database that did not
            // answer — the same line, the same retries — instead of waiting at the gate for good.
            Assert.Equal(1, host.Logs.Count(Waiting));
            Assert.Equal(0, host.Identity.Calls("sg_fake"));

            host.Identity.Hold.SetResult();
            var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromSeconds(30));
            Assert.Equal(WebSocketMessageType.Binary, type);
            Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        }
        finally
        {
            host.Identity.Hold.TrySetResult();
            DisposeAll(holders);
        }
    }

    [Fact]
    public async Task An_opening_waiting_at_a_full_database_gate_is_refused_503_at_its_5_s_budget_without_querying()
    {
        await using var host = new FakeHost();
        var holders = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 24; i++)
            {
                holders.Add(await host.ConnectAsync());
            }

            foreach (var holder in holders)
            {
                await SendAsync(holder, LogIn("Simms", "sg_hold"));
            }

            await WaitUntilAsync(() => host.Identity.Calls("sg_hold") == 24);
            var checks = host.Identity.HandleChecks;

            var opening = host.ConnectAsync();
            for (var step = 0; step < 80 && !opening.IsCompleted; step++)
            {
                host.Clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(5, Ct);
            }

            var refused = await Assert.ThrowsAnyAsync<Exception>(() => opening.WaitAsync(TimeSpan.FromSeconds(10), Ct));
            Assert.Contains("503", refused.Message, StringComparison.Ordinal);
            Assert.Equal(checks, host.Identity.HandleChecks);
            Assert.Contains(host.Logs.AtLevel(LogLevel.Warning), line => line.Contains("no answer within the admission budget", StringComparison.Ordinal));
        }
        finally
        {
            host.Identity.Hold.TrySetResult();
            DisposeAll(holders);
        }
    }

    [Fact]
    public async Task Openings_refused_for_an_unavailable_database_log_one_line_per_10_s_and_the_next_one_counts_the_others()
    {
        const string Refused = "Socket opening refused with 503: the database is unavailable (";
        await using var host = new FakeHost();
        for (var i = 0; i < 5; i++)
        {
            var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_down"));
            Assert.Contains("503", refused.Message, StringComparison.Ordinal);
        }

        // A reconnect storm on a restarting database: one line, not one per opening (P4 entry condition 6).
        Assert.Single(host.Logs.AtLevel(LogLevel.Warning), line => line.StartsWith(Refused, StringComparison.Ordinal));

        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_down"));

        var lines = host.Logs.AtLevel(LogLevel.Warning).Where(line => line.StartsWith(Refused, StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.EndsWith("); 4 more refused for it since the last line", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Openings_refused_for_another_failure_log_one_error_per_10_s_and_the_next_one_counts_the_others()
    {
        const string Failed = "Socket opening refused with 503: the admission query failed for a reason other than the database being unavailable";
        await using var host = new FakeHost();
        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_broken"));
        }

        Assert.Equal([Failed], host.Logs.Errors());

        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_broken"));

        Assert.Equal([Failed, Failed + "; 2 more refused for it since the last line"], host.Logs.Errors());
    }

    [Fact]
    public async Task Each_pause_between_login_attempts_is_drawn_anew_between_half_and_one_and_a_half_of_its_nominal_length()
    {
        // Draws of 0 and 0.9 in turn: 0.5 and 1.4 times the nominal pauses of 0.5, 1, 2, 4, 8 and 8 s.
        var draws = 0;
        await using var host = new FakeHost(jitter: new RetryJitter(() => Interlocked.Increment(ref draws) % 2 == 1 ? 0.0 : 0.9));
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_refused_forever"));
        for (var steps = 0; host.Identity.CallTimes("sg_refused_forever").Count < 7 && steps < 6_000; steps++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(10));
            await Task.Delay(2, Ct);
        }

        var times = host.Identity.CallTimes("sg_refused_forever");
        Assert.Equal(7, times.Count);
        var intervals = times.Zip(times.Skip(1), (earlier, later) => (later - earlier).TotalSeconds).ToList();
        foreach (var (actual, expected) in intervals.Zip(JitteredPauses))
        {
            Assert.InRange(actual, expected - 0.2, expected + 0.2);
        }
    }

    [Fact]
    public async Task The_metrics_line_counts_the_frames_logins_and_pongs_of_its_interval_and_the_sockets_and_sessions_open()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var lobby = await host.ConnectAsync();
        using var minigame = await host.ConnectAsync("/ws/minigame");
        await LogInAndDrainAsync(lobby);
        await SendAsync(minigame, LogIn("MiniGame", "sg_other"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());
        for (var i = 0; i < 3; i++)
        {
            await PingAsync(lobby, i);
        }

        var first = await MetricsUntilAsync(host, 0, m =>
            m.Total("realtime.frames.sent|login") >= 2
            && m.Total("realtime.frames.sent|zone") >= 2
            && m.Total("realtime.frames.sent|pong") >= 3
            && m.Samples("realtime.pong.duration") >= 3
            && m.Samples("realtime.login.duration|Simms succeeded") >= 1
            && m.Samples("realtime.login.duration|MiniGame succeeded") >= 1
            && m.Samples("realtime.db.gate.wait") >= 5);
        Assert.Equal(2, first.Total("realtime.admissions|accepted"));
        Assert.Equal(1, first.Now("realtime.sockets|cardgame"));
        Assert.Equal(1, first.Now("realtime.sockets|minigame"));
        Assert.Equal(1, first.Now("realtime.sessions|Simms"));
        Assert.Equal(1, first.Now("realtime.sessions|MiniGame"));
        Assert.Equal(2, first.Total("realtime.frames.received|login"));
        Assert.Equal(3, first.Total("realtime.frames.received|ping"));
        // The lobby's LogIn answer, its user info and news (zone responses), three pongs; the minigame's LogIn answer.
        Assert.Equal(2, first.Total("realtime.frames.sent|login"));
        Assert.Equal(2, first.Total("realtime.frames.sent|zone"));
        Assert.Equal(3, first.Total("realtime.frames.sent|pong"));
        // Five replies queued — the lobby's LogIn answer of three frames, three pongs, the minigame's answer — none deeper
        // than the three frames of the LogIn answer.
        Assert.Equal(5, first.Sizes("realtime.send.depth"));
        Assert.InRange(first.LargestSize("realtime.send.depth"), 1, 3);
        Assert.Equal(3, first.Samples("realtime.pong.duration"));
        Assert.Equal(1, first.Samples("realtime.login.duration|Simms succeeded"));
        Assert.Equal(1, first.Samples("realtime.login.duration|MiniGame succeeded"));
        // Through the gate: the two admissions, the lobby's LogIn and its balances (one read), the minigame's LogIn.
        Assert.Equal(5, first.Samples("realtime.db.gate.wait"));

        // The lobby logs out; the minigame's socket drops while logged in.
        var seen = host.Logs.MetricsLines().Count;
        await SendAsync(lobby, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(lobby)).ToJsonString());
        minigame.Abort();
        await host.Logs.WaitForAsync("Socket session ended");

        var second = await MetricsUntilAsync(host, seen, m =>
            m.Total("realtime.frames.received|logout") >= 1
            && m.Total("realtime.bytes.sent") >= 4
            && m.Now("realtime.sockets|minigame") == 0
            && m.Now("realtime.sessions|MiniGame") == 0);
        Assert.Equal(1, second.Total("realtime.frames.received|logout"));
        // The one frame of the interval: [2,true,0], four bytes of MessagePack.
        Assert.Equal(1, second.Total("realtime.frames.sent|logout"));
        Assert.Equal(4, second.Total("realtime.bytes.sent"));
        // Counters cover their own interval: the pings were counted in the lines before.
        Assert.Equal(0, second.Total("realtime.frames.received|ping"));
        Assert.Equal(1, second.Now("realtime.sockets|cardgame"));
        Assert.Equal(0, second.Now("realtime.sockets|minigame"));
        Assert.Equal(0, second.Now("realtime.sessions|Simms"));
        Assert.Equal(0, second.Now("realtime.sessions|MiniGame"));
    }

    [Fact]
    public async Task The_metrics_line_keys_a_close_without_a_reason_by_its_status_alone()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);

        // The client closes: the server answers 1000, no reason (P4.1 keyed it "realtime.closes|1000 ", a trailing space).
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
        await host.Logs.WaitForAsync("Socket session ended");

        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.closes|1000") >= 1);
        Assert.Equal(1, metrics.Total("realtime.closes|1000"));
        Assert.Equal(0, metrics.Total("realtime.closes|1000 "));
    }

    [Fact]
    public async Task The_metrics_line_counts_logins_by_how_they_ended()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });

        using var spender = await host.ConnectAsync();
        for (var i = 0; i < 10; i++)
        {
            await SendAsync(spender, LogIn("Simms", "sg_nobody"));
            Assert.Equal($"""[1,false,0,"","","{IdentityMessages.SessionEnded}"]""", (await ReceiveAsync(spender)).ToJsonString(Unescaped));
        }

        await SendAsync(spender, LogIn("Simms", "sg_nobody"));
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, (await ReceiveCloseAsync(spender)).Status);

        using var minigame = await host.ConnectAsync("/ws/minigame");
        for (var i = 0; i < 2; i++)
        {
            await SendAsync(minigame, LogIn("MiniGame", "sg_other"));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());
        }

        // A bug behind the LogIn, and a reply that cannot be encoded: both close 1011.
        foreach (var signature in new[] { "sg_bug", "sg_huge" })
        {
            using var failing = await host.ConnectAsync();
            await SendAsync(failing, LogIn("Simms", signature));
            Assert.Equal(WebSocketCloseStatus.InternalServerError, (await ReceiveCloseAsync(failing)).Status);
        }

        using var dropped = await host.ConnectAsync();
        await SendAsync(dropped, LogIn("Simms", "sg_slow"));
        await host.Identity.SlowCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        dropped.Abort();

        var metrics = await MetricsUntilAsync(host, 0, m => m.Samples("realtime.login.duration|Simms ended") >= 1);
        Assert.Equal(10, metrics.Samples("realtime.login.duration|Simms refused"));
        Assert.Equal(1, metrics.Samples("realtime.login.duration|Simms over-budget"));
        Assert.Equal(1, metrics.Samples("realtime.login.duration|MiniGame succeeded"));
        Assert.Equal(1, metrics.Samples("realtime.login.duration|MiniGame remembered"));
        Assert.Equal(2, metrics.Samples("realtime.login.duration|Simms failed"));
        Assert.Equal(1, metrics.Samples("realtime.login.duration|Simms ended"));
    }

    [Fact]
    public async Task A_metrics_line_covers_what_was_measured_from_the_host_s_start_and_the_time_that_really_passed()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        // Started: listening and the line's clock must already run — since .NET 10 a BackgroundService's ExecuteAsync
        // starts later, on the thread pool, so what is set up there misses the first measurements and clock moves.
        _ = host.Server;
        host.Services.GetRequiredService<RealtimeMetrics>().Admission(AdmissionOutcome.Accepted);

        // A tick a busy host delivers late: one line for the three seconds — rates over one second would be tripled.
        host.Clock.Advance(TimeSpan.FromSeconds(3));
        await WaitUntilAsync(() => host.Logs.MetricsLines().Count > 0);

        var line = host.Logs.MetricsLines()[0];
        Assert.Equal(3.0, line["seconds"]!.GetValue<double>());
        Assert.Equal(1, line["counts"]!["realtime.admissions|accepted"]!.GetValue<long>());
    }

    [Fact]
    public async Task The_metrics_line_counts_openings_by_outcome()
    {
        await using var host = new FakeHost(new Dictionary<string, string?>
        {
            [RealtimeOptions.MetricsLogSecondsKey] = "1",
            [RealtimeOptions.OpeningsBurstKey] = "6",
            [RealtimeOptions.OpeningsPerMinuteKey] = "1",
        });

        using (var socket = await host.ConnectAsync())
        {
            socket.Abort();
        }

        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_nobody"));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_down"));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_broken"));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync("/ws/tlmn"));
        using (var http = host.CreateClient())
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync(new Uri("/ws/cardgame?token=ws_fake", UriKind.Relative), Ct)).StatusCode);
        }

        // The seventh: the bucket of six is spent.
        var limited = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync());
        Assert.Contains("429", limited.Message, StringComparison.Ordinal);

        string[] outcomes = ["accepted", "no-login", "unavailable", "failed", "not-served", "not-websocket", "rate-limited"];
        var metrics = await MetricsUntilAsync(host, 0, m => outcomes.All(outcome => m.Total("realtime.admissions|" + outcome) >= 1));
        foreach (var outcome in outcomes)
        {
            Assert.Equal(1, metrics.Total("realtime.admissions|" + outcome));
        }
    }

    [Fact]
    public async Task Past_the_hosts_cap_an_opening_is_refused_with_503_before_any_query_until_a_socket_ends()
    {
        await using var host = new FakeHost(new Dictionary<string, string?>
        {
            [RealtimeOptions.MaxSocketsKey] = "2",
            [RealtimeOptions.MetricsLogSecondsKey] = "1",
        });

        // Openings refused for another reason give their place back at once.
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_nobody"));
        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(token: "ws_down"));
        var lobby = await host.ConnectAsync();
        using var minigame = await host.ConnectAsync("/ws/minigame");
        var checks = host.Identity.HandleChecks;

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync());
        Assert.Contains("503", refused.Message, StringComparison.Ordinal);
        // Nothing spent on it: not even the admission query.
        Assert.Equal(checks, host.Identity.HandleChecks);

        // A socket that ends gives its place back.
        lobby.Abort();
        lobby.Dispose();
        using var again = await ConnectWithinAsync(host, TimeSpan.FromSeconds(10));
        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.admissions|full") >= 1);
        Assert.True(metrics.Total("realtime.admissions|full") >= 1);
        Assert.Equal(3, metrics.Total("realtime.admissions|accepted"));
    }

    // The owner's wording (D3, docs/THIET-KE-P4.md §4.5.2), written out: a test reading the constants would follow a change.
    [Theory]
    [InlineData("sg_ended_replaced", "Tài khoản đã đăng nhập trên thiết bị khác.")]
    [InlineData("sg_ended_signed_out", "Bạn đã đăng xuất. Vui lòng đăng nhập lại.")]
    [InlineData("sg_ended_replayed", "Phiên đăng nhập đã bị thu hồi để bảo vệ tài khoản. Vui lòng đăng nhập lại.")]
    [InlineData("sg_ended_locked", "Tài khoản đã bị khoá.")]
    [InlineData("sg_ended_expired", "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]
    [InlineData("sg_ended_idle", "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]
    [InlineData("sg_nobody", "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]
    public async Task A_refused_login_tells_the_player_why_its_login_ended(string signature, string message)
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        using var minigame = await host.ConnectAsync("/ws/minigame");

        await SendAsync(lobby, LogIn("Simms", signature));
        await SendAsync(minigame, LogIn("MiniGame", signature));

        // At index 5, the text the client shows (GPM:563-569), on both sockets.
        Assert.Equal($"""[1,false,0,"","","{message}"]""", (await ReceiveAsync(lobby)).ToJsonString(Unescaped));
        Assert.Equal($"""[1,false,0,"","","{message}"]""", (await ReceiveAsync(minigame)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_login_ended_elsewhere_kicks_the_lobby_with_reason_4_and_the_minigame_forgets_its_signature()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        using var minigame = await host.ConnectAsync("/ws/minigame");
        await LogInAndDrainAsync(lobby);
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());

        // Another device signed in: the database says so, the bus tells it (docs/THIET-KE-P4.md §4.5.3).
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(lobby)).ToJsonString());
        // The minigame socket ignores [2,…] (C4): nothing sent, but its remembered login is gone — the same LogIn now
        // reaches the database and is refused, with the reason.
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,false,0,"","","Tài khoản đã đăng nhập trên thiết bị khác."]""", (await ReceiveAsync(minigame)).ToJsonString(Unescaped));
        await SendAsync(lobby, LogIn("Simms", "sg_fake"));
        Assert.Equal("""[1,false,0,"","","Tài khoản đã đăng nhập trên thiết bị khác."]""", (await ReceiveAsync(lobby)).ToJsonString(Unescaped));
    }

    // GPM:576-656: 4 "another device", 1 "removed from the system", 0 silent (docs/THIET-KE-P4.md §4.5.2).
    [Theory]
    [InlineData(LoginEnd.Replaced, 4)]
    [InlineData(LoginEnd.SignedOut, 0)]
    [InlineData(LoginEnd.RefreshTokenReplayed, 1)]
    [InlineData(LoginEnd.Locked, 1)]
    [InlineData(LoginEnd.Expired, 0)]
    [InlineData(LoginEnd.Idle, 0)]
    [InlineData(LoginEnd.Unknown, 0)]
    public async Task A_kicked_lobby_is_told_the_logout_reason_its_end_maps_to(LoginEnd end, int reason)
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync("/ws/cardgame-json");
        await SendTextAsync(lobby, LogIn("Simms", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(lobby)).ToJsonString());
        await ReceiveTextAsync(lobby);
        await ReceiveTextAsync(lobby);

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        // In the frame type the zone logged in with: a JSON-mode client reads no binary frame (C11).
        Assert.Equal($"[2,true,{reason}]", (await ReceiveTextAsync(lobby)).ToJsonString());
    }

    [Fact]
    public async Task A_logout_waiting_before_the_kick_is_answered_first_and_no_kick_frame_follows()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        // The work loop held: a minigame LogIn on a database that answers its third call only.
        await SendAsync(socket, LogIn("MiniGame", "sg_flaky"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_flaky") > 0);
        // The tab comes back (GPM:284-287): LogOut, queued behind; then the login ends.
        await SendAsync(socket, Frame(2, "Simms"));
        await PingAsync(socket, 1);
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(2));
        Assert.Equal(WebSocketMessageType.Binary, type);
        // The minigame LogIn read its login live before the end: answered, then kicked silently.
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        // C6: the answer the client waits for comes first, in queue order — and the lobby, logged out by it, gets no
        // [2,true,4] on top.
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
    }

    [Fact]
    public async Task A_login_read_live_before_its_end_but_registered_after_the_event_is_kicked_at_once()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        // V17: the LogIn reads its login live …
        await SendAsync(socket, LogIn("Simms", "sg_race"));
        await host.Identity.RaceRead.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // … the end commits and its event is handled while no socket of that login is registered yet — handled: checked,
        // off the bus's loop since P4.6 (round 1), so waited for …
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));
        await WaitUntilAsync(() => host.Services.GetRequiredService<SocketRegistry>().HasTombstone(1));
        // … then the LogIn answers and registers: the tombstone kicks it right away.
        host.Identity.RaceRelease.SetResult();

        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_kicked_socket_that_does_not_log_in_again_within_60_s_is_closed_and_one_that_does_stays()
    {
        await using var host = new FakeHost();
        using var lingering = await host.ConnectAsync();
        using var returning = await host.ConnectAsync();
        await LogInAndDrainAsync(lingering);
        await LogInAndDrainAsync(returning);
        host.Identity.Ended[1] = LoginEnd.SignedOut;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.SignedOut));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(lingering)).ToJsonString());
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(returning)).ToJsonString());

        // One logs in again (another login): no deadline for it any more.
        await SendAsync(returning, LogIn("Simms", "sg_other"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(returning)).ToJsonString());
        await ReceiveAsync(returning);
        await ReceiveAsync(returning);

        // The other stays logged out: 60 s after the kick, closed — as a socket that never logged in (§4.5.2).
        var (status, reason) = await ReceiveCloseAfterAdvancingAsync(host.Clock, lingering, TimeSpan.FromSeconds(75));
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, status);
        Assert.Equal("no login", reason);
        await PingAsync(returning, 1);
    }

    [Fact]
    public async Task A_kicked_socket_is_given_the_full_60_s_to_log_in_again()
    {
        await using var host = await KickedAsync();

        // As a socket that never logged in (§4.5.2): open at 59 s, closed at 60 s. In steps: in one jump, a deadline set
        // shorter closed the socket while the ping was already answered (mutation d20 survived).
        for (var step = 0; step < 59 * 4; step++)
        {
            host.Host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }

        await PingAsync(host.Socket, 1);
        host.Host.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(host.Socket));
    }

    // As for a socket that never logged in (§4.5.2): a LogIn waiting on the database at the deadline holds it off.
    [Fact]
    public async Task A_kicked_socket_whose_login_waits_on_the_database_past_60_s_stays_once_it_is_answered()
    {
        await using var host = await KickedAsync();

        // The database fails until 90 s after the start, then answers.
        await SendAsync(host.Socket, LogIn("Simms", "sg_late_ok"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Host.Clock, host.Socket, TimeSpan.FromMinutes(3));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.True(advanced > TimeSpan.FromSeconds(60), $"Answered after {advanced}: the deadline was meant to have passed.");
        await ReceiveAsync(host.Socket);
        await ReceiveAsync(host.Socket);
        host.Host.Clock.Advance(TimeSpan.FromSeconds(75));
        await PingAsync(host.Socket, 1);
    }

    [Fact]
    public async Task A_kicked_socket_whose_login_waits_past_60_s_and_is_refused_closes_at_once()
    {
        await using var host = await KickedAsync();

        // The database fails until 70 s after the start, then answers "no such signature".
        await SendAsync(host.Socket, LogIn("Simms", "sg_late_refused"));
        var (type, bytes, advanced) = await AdvanceUntilReceivedAsync(host.Host.Clock, host.Socket, TimeSpan.FromMinutes(3));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.SessionEnded}"]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString(Unescaped));
        Assert.True(advanced > TimeSpan.FromSeconds(60), $"Answered after {advanced}: the deadline was meant to have passed.");
        // Not another 60 s: the deadline passed while the LogIn waited.
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAfterAdvancingAsync(host.Host.Clock, host.Socket, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_kick_leaves_alone_a_zone_of_the_socket_logged_in_with_another_login()
    {
        await using var host = new FakeHost();
        using var lobbyEnded = await host.ConnectAsync();
        await LogInAndDrainAsync(lobbyEnded);
        await SendAsync(lobbyEnded, LogIn("MiniGame", "sg_other"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(lobbyEnded)).ToJsonString());
        using var miniGameEnded = await host.ConnectAsync();
        await SendAsync(miniGameEnded, LogIn("Simms", "sg_other"));
        await ReceiveAsync(miniGameEnded);
        await ReceiveAsync(miniGameEnded);
        await ReceiveAsync(miniGameEnded);
        await SendAsync(miniGameEnded, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(miniGameEnded)).ToJsonString());
        var otherCalls = host.Identity.Calls("sg_other");

        // Login 1 ends; login 3 lives on (§4.5.2: only the zones logged in with the ended login are logged out).
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(lobbyEnded)).ToJsonString());
        // Its minigame, logged in with login 3, still is: the LogIn of the signature it holds needs no database.
        await SendAsync(lobbyEnded, LogIn("MiniGame", "sg_other"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(lobbyEnded)).ToJsonString());
        Assert.Equal(otherCalls, host.Identity.Calls("sg_other"));
        // The other socket's lobby, logged in with login 3, is told nothing and still served.
        await SendAsync(miniGameEnded, RefreshMoney());
        Assert.Equal(RefreshReply, (await ReceiveAsync(miniGameEnded)).ToJsonString());
    }

    [Fact]
    public async Task A_player_locked_event_sweeps_at_once()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.Ended[1] = LoginEnd.Locked;

        // Which logins are the player's: the sweep reads them all — now, not in 30 s (§4.5.3).
        await host.Bus.DeliverAsync(new PlayerLocked(42));

        Assert.Equal("""[2,true,1]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task The_sweeps_forget_a_tombstone_two_sweeps_after_its_login_ended()
    {
        await using var host = new FakeHost(new Dictionary<string, string?>
        {
            [RealtimeOptions.MetricsLogSecondsKey] = "1",
            [RealtimeOptions.SweepSecondsKey] = "1",
        });
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket)).ToJsonString());

        // Kept two sweeps of 1 s, then forgotten by the next.
        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.tombstones.forgotten") >= 1);

        Assert.Equal(1, metrics.Total("realtime.tombstones.forgotten"));
    }

    [Fact]
    public async Task A_kick_that_finds_the_work_queue_full_closes_the_socket()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        // The work loop held by a LogIn the database never answers, and its queue filled with 16 LogOuts.
        await SendAsync(socket, LogIn("MiniGame", "sg_slow"));
        await host.Identity.SlowCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(socket, Frame(2, "MiniGame"));
        }

        await PingAsync(socket, 1);
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        // The login ended: closing is the right outcome (§4.5.3).
        var (status, reason) = await ReceiveCloseAsync(socket);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, status);
        Assert.Equal("login ended", reason);
        // Told by the socket itself, once its close went out (review P4.6 round 8).
        await host.Logs.WaitForAsync("Socket closed: its login ended while its work queue was full");
        Assert.Equal(1, host.Logs.Count("Socket closed: its login ended while its work queue was full"));
    }

    [Fact]
    public async Task The_sweep_finds_a_login_ended_without_an_event_and_records_the_use_of_the_live_ones()
    {
        await using var host = new FakeHost();
        using var locked = await host.ConnectAsync();
        using var playing = await host.ConnectAsync();
        await LogInAndDrainAsync(locked);
        await SendAsync(playing, LogIn("Simms", "sg_other"));
        await ReceiveAsync(playing);
        await ReceiveAsync(playing);
        await ReceiveAsync(playing);

        // Locked by an administrator's SQL: no event at all (V5).
        host.Identity.Ended[1] = LoginEnd.Locked;
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, locked, TimeSpan.FromSeconds(45));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[2,true,1]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        // The use is recorded once the round has checked every login: after the ended one was told, not before.
        await WaitUntilAsync(() => host.Identity.Touched.Any(batch => batch.Contains(3L)));
        await PingAsync(playing, 1);
    }

    [Fact]
    public async Task The_sweep_runs_on_its_own_lane_while_players_hold_every_permit_of_the_database_gate()
    {
        await using var host = new FakeHost();
        using var kicked = await host.ConnectAsync();
        await LogInAndDrainAsync(kicked);
        var holders = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 24; i++)
            {
                holders.Add(await host.ConnectAsync());
            }

            foreach (var holder in holders)
            {
                await SendAsync(holder, LogIn("Simms", "sg_hold"));
            }

            await WaitUntilAsync(() => host.Identity.Calls("sg_hold") == 24);
            host.Identity.Ended[1] = LoginEnd.Locked;

            // The 24 interactive permits taken: the sweep has two of its own (docs/THIET-KE-P4.md §4.3).
            var (_, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, kicked, TimeSpan.FromSeconds(45));
            Assert.Equal("""[2,true,1]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        }
        finally
        {
            host.Identity.Hold.TrySetResult();
            DisposeAll(holders);
        }
    }

    [Fact]
    public async Task A_sweep_on_a_failing_database_kicks_nobody_and_the_next_one_does()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.Ended[1] = LoginEnd.Locked;
        host.Identity.ChecksFail = true;

        for (var step = 0; step < 300 && host.Identity.Checks < 2; step++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }

        // Two sweeps failed, nobody kicked: only a database ANSWERING that a login ended ends its sockets.
        Assert.True(host.Identity.Checks >= 2);
        await PingAsync(socket, 1);
        host.Identity.ChecksFail = false;
        var (_, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromSeconds(45));
        Assert.Equal("""[2,true,1]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sweep_whose_database_work_fails_still_forgets_old_tombstones_and_a_failed_recording_holds_up_no_check(bool checksFail)
    {
        // Review P4.6 round 4 (A4-5): the use was recorded batch by batch between the checks, so a recording that failed left
        // every later batch unchecked — an ended login there never kicked by the sweep — and, as a check that failed, no
        // tombstone ever forgotten.
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        var sweep = host.Services.GetServices<IHostedService>().OfType<LoginSweep>().Single();
        using var stream = new MemoryStream();
        using var bare = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions());
        var session = new SocketSession(bare, host.Identity, host.Ledger, registry, host.Clock, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, SunwinSocketDialect.Instance);
        // Two batches of logins; the last, alone in the second batch, ended with every event of it lost.
        const long LastLogin = 1_000 + LoginPolicy.CheckBatch;
        var registrations = Enumerable.Range(1_000, LoginPolicy.CheckBatch + 1).Select(loginId => registry.Register(loginId, session)).ToList();
        host.Identity.Ended[LastLogin] = LoginEnd.Locked;
        host.Identity.TouchFault = new InvalidDataException("a failure other than the database being unavailable");
        host.Identity.ChecksFail = checksFail;
        // A tombstone past its lifetime.
        registry.End(7, LoginEnd.Replaced);
        await AdvanceInStepsAsync(host.Clock, registry.TombstoneLifetime + TimeSpan.FromSeconds(1));

        await sweep.SweepAsync(Ct);

        Assert.False(registry.HasTombstone(7), "the old tombstone was never forgotten");
        if (!checksFail)
        {
            // The recording failed alone: every batch was checked.
            Assert.True(registry.HasTombstone(LastLogin), "the second batch was never checked");
            await host.Logs.WaitForAsync("Login sweep failed to record the logins' use for a reason other than the database being unavailable");
        }

        registrations.ForEach(registration => registration.Dispose());
    }

    [Fact]
    public async Task An_ordered_request_is_never_dropped_for_a_queue_of_eight_and_is_answered_in_its_turn()
    {
        // Review P4.6 round 4 (A4-3): no command of P4 is Ordered, and nothing pinned that one waits where a Droppable or a
        // Foldable one is dropped (docs/THIET-KE-P4.md §4.2) — P5's game actions plug in by declaring it.
        await using var host = new FakeHost(commands: () => new ZoneCommands(
            [new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, Budget: null, RequiresLogin: true, new EchoCommand())]));
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        // The work loop held by a minigame LogIn waiting on the database; nine game actions queue behind it.
        await SendAsync(socket, LogIn("MiniGame", "sg_hold"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_hold") > 0);
        for (var n = 0; n < 9; n++)
        {
            await SendAsync(socket, Frame(6, "Simms", "testPlugin", new JsonObject { ["cmd"] = 9001, ["n"] = n }));
        }

        // Frames are read in order: the pong says the nine went through the read loop — the ninth found eight waiting.
        await PingAsync(socket, 1);
        host.Identity.Hold.TrySetResult();

        // The minigame LogIn's answer first (sg_hold reads no login: refused), then the nine, in order.
        Assert.StartsWith("[1,false", (await ReceiveAsync(socket)).ToJsonString(), StringComparison.Ordinal);
        for (var n = 0; n < 9; n++)
        {
            Assert.Equal($$"""[5,{"cmd":9001,"n":{{n}}}]""", (await ReceiveAsync(socket)).ToJsonString());
        }
    }

    /// <summary>A game action (P5) as a table would declare one: answered with the number it carries.</summary>
    private sealed class EchoCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(request.Reply(Frame(5, new JsonObject { ["cmd"] = 9001, ["n"] = request.Body["n"]?.DeepClone() })));
    }

    [Fact]
    public async Task A_resync_of_the_bus_sweeps_at_once()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.Ended[1] = LoginEnd.Locked;

        // The listener reconnected: whatever was sent meanwhile may be lost — reconcile now, not in 30 s.
        await host.Bus.ResyncAsync();

        Assert.Equal("""[2,true,1]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_login_ended_whose_check_waits_on_the_database_holds_up_no_later_event()
    {
        // Review P4.6 round 1 (A3): the check ran on the bus's one dispatch loop, so every later event — a balance push, the
        // ticker, another login.ended — waited behind it, up to the background lane's budget each.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.CheckHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = host.Identity.Checks;

        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced)).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await WaitUntilAsync(() => host.Identity.Checks > checks);
        // Its check waits on the database; the bus has moved on, and handles the next event now.
        await host.Bus.DeliverAsync(new PlayerLocked(42)).WaitAsync(TimeSpan.FromSeconds(5), Ct);

        host.Identity.Ended[1] = LoginEnd.Replaced;
        host.Identity.CheckHold.SetResult();
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_login_ended_past_a_full_queue_is_dropped_at_once_and_counted_and_the_sweep_finds_its_login()
    {
        // Review P4.6 round 2 (E3): the overflow path of round 1's queue. Waiting for room held up the bus's dispatch
        // again — what the queue removed; a drop left uncounted left no trace.
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Identity.CheckHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = host.Identity.Checks;

        // One event in its check, which waits on the database; then the queue filled with events naming a login that lives.
        await host.Bus.DeliverAsync(new LoginsEnded([99], LoginEnd.Replaced)).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await WaitUntilAsync(() => host.Identity.Checks > checks);
        for (var i = 0; i < LoginSweep.EndedQueued; i++)
        {
            await host.Bus.DeliverAsync(new LoginsEnded([99], LoginEnd.Replaced)).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        }

        // The queue full: the socket's login, ended, comes in an event that is dropped — at once.
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced)).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.bus.events|login.ended.dropped") >= 1);
        Assert.Equal(1, metrics.Total("realtime.bus.events|login.ended.dropped"));

        // The database answers again: the queued events kick nobody, and the sweep finds the dropped one's login.
        host.Identity.CheckHold.SetResult();
        var (_, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromSeconds(45));
        Assert.Equal("""[2,true,4]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
    }

    [Fact]
    public async Task A_loop_of_the_sweep_that_fails_while_the_host_runs_fails_the_sweep_at_once()
    {
        // Review P4.6 round 2 (F1): the sweep's two loops ran under Task.WhenAll, so one that failed was seen only at
        // shutdown, the other running on — here the check of login.ended events gone, every later one queued unchecked. A
        // logger that throws stands for the fault no path expects.
        await using var host = new FakeHost();
        var sweep = host.Services.GetServices<IHostedService>().OfType<LoginSweep>().Single();
        host.Logs.ThrowOn = "Checking the logins of a bus event failed; the sweep finds them";
        host.Identity.CheckFault = new InvalidDataException("a failure other than the database being unavailable");

        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        await Task.WhenAny(sweep.ExecuteTask!, Task.Delay(TimeSpan.FromSeconds(10), Ct));
        Assert.True(sweep.ExecuteTask!.IsFaulted, $"the sweep is {sweep.ExecuteTask.Status}, not failed");
    }

    [Fact]
    public async Task The_narrators_loop_ending_while_the_host_runs_stops_the_host()
    {
        // Review P5.6, N-10: the narrator's loop was started and never looked at again — a fault no path expects (here a
        // logger that throws in its catch) left the host serving sockets with no narration and no signal. It runs under the
        // supervision the sweep and the bus run under: the service fails, and the host stops.
        var rounds = new ScriptedRounds { HistoryFault = new InvalidDataException("a failure other than the database being unavailable") };
        rounds.Show(new Platform.Infrastructure.Games.TaiXiu.RoundRecord(
            10, 1, Platform.Infrastructure.Games.TaiXiu.RoundStatus.Open, new global::Games.TaiXiu.RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow + TimeSpan.FromSeconds(50), null, null, null, null, null));
        await using var host = new FakeHost(rounds: rounds);
        host.Logs.ThrowOn = "Tài Xỉu's narrator failed; 0 more such failures since the last line";

        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

        // The narrator steps at each read of the round, every 250 ms of the host's clock.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!stopping.IsCancellationRequested && !timeout.IsCancellationRequested)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(20, Ct);
        }

        Assert.True(stopping.IsCancellationRequested, "The narrator's loop ended and the host runs on.");
    }

    [Fact]
    public async Task A_session_detail_is_answered_under_the_number_of_the_session_served_not_the_one_asked_for()
    {
        // Review P5.6, C-12: asked for a refunded session, the store serves the newest settled one before it. The answer
        // names THAT session: the client's popup takes its session from the answer (TaiXiuSessionAnalyticsView.ts:270), so
        // its "<" goes on from there instead of asking for the refunded one again.
        var opened = DateTimeOffset.UtcNow.AddMinutes(-3);
        var classic = new global::Games.TaiXiu.RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
        var closed = opened + classic.Betting;
        var served = new Platform.Infrastructure.Games.TaiXiu.RoundRecord(
            400, 40, Platform.Infrastructure.Games.TaiXiu.RoundStatus.Settled, classic, opened, closed, closed, closed + TimeSpan.FromSeconds(9), null,
            new global::Games.TaiXiu.Dice(2, 5, 6), 0);
        var rounds = new ScriptedRounds { SessionDetail = new Platform.Infrastructure.Games.TaiXiu.SessionDetailRecord(served, []) };
        await using var host = new FakeHost(rounds: rounds);
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());

        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1007, ["sid"] = 41, ["aid"] = 1 }));

        var answer = await ReceiveAsync(socket);
        Assert.Equal((1007L, true, 40L), (answer[1]!["cmd"]!.GetValue<long>(), answer[1]!["ended"]!.GetValue<bool>(), answer[1]!["sid"]!.GetValue<long>()));
    }

    [Fact]
    public async Task A_chat_line_the_database_would_refuse_never_reaches_it_no_busy_answer_and_no_error_line()
    {
        // Review P5.6, N-8: a NUL in a chat line went to the database, which refuses it: the player was answered "busy" and
        // an Error with a stack trace was written per attempt — for input no client's box can send. This host's chat fails
        // every line that reaches it (it has no database): the line must not reach it.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());

        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1011, ["mgs"] = "a" + (char)0 + "b" }));

        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
        Assert.Empty(host.Logs.Errors());
    }

    [Fact]
    public async Task An_event_naming_a_login_the_database_says_lives_kicks_nobody()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);

        // A stale or forged event: the database decides, not the bus (§4.5.3).
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

        await SendAsync(socket, RefreshMoney());
        Assert.Equal(RefreshReply, (await ReceiveAsync(socket)).ToJsonString());
    }

    // ---- The lobby's commands and pushes (docs/THIET-KE-P4.md §4.6) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_table_list_is_answered_with_no_row_in_the_codec_it_came_in(bool json)
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync(json ? "/ws/cardgame-json" : "/ws/cardgame");
        await LogInAndDrainAsync(lobby, json);

        await SendAsync(lobby, TableList(), json);

        // C13: any answer stops the client asking every 5 s; rs is required, and holds no table before P6.
        Assert.Equal(TableListReply, (await ReceiveAsync(lobby, json)).ToJsonString());
    }

    [Theory]
    [InlineData(307, false)]
    [InlineData(308, false)]
    [InlineData(313, false)]
    [InlineData(307, true)]
    [InlineData(308, true)]
    [InlineData(313, true)]
    public async Task A_request_for_a_table_is_answered_without_one_so_the_client_takes_its_overlay_down(long command, bool json)
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync(json ? "/ws/cardgame-json" : "/ws/cardgame");
        await LogInAndDrainAsync(lobby, json);

        // Quick play, a new table, quick play at a bet — as GamePlayManager.ts:161-203 sends them.
        await SendAsync(lobby, Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = command, ["gid"] = 1, ["aid"] = 1, ["b"] = 100 }), json);

        // No ri: the overlay comes down and mgs shows (C14); D3-f.
        Assert.Equal(
            $$"""[5,{"cmd":{{command}},"mgs":"Chưa có bàn chơi cho game này."}]""",
            (await ReceiveAsync(lobby, json)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task The_table_list_and_the_requests_for_a_table_share_a_budget_of_ten_then_one_a_second()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        await LogInAndDrainAsync(lobby);

        // One at a time, each answered before the next (no folding): five of each, from ONE budget (§4.2).
        for (var i = 0; i < 10; i++)
        {
            await SendAsync(lobby, i % 2 == 0 ? TableList() : QuickPlay());
            Assert.Equal(i % 2 == 0 ? 300 : 307, (await ReceiveAsync(lobby))[1]!["cmd"]!.GetValue<long>());
        }

        // The eleventh: dropped unanswered, never a close.
        await SendAsync(lobby, TableList());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        await SendAsync(lobby, QuickPlay());
        Assert.Equal(307, (await ReceiveAsync(lobby))[1]!["cmd"]!.GetValue<long>());
    }

    [Fact]
    public async Task Table_list_polls_behind_a_waiting_login_fold_into_one_answered_once_the_login_is()
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await SendAsync(socket, LogIn("Simms", "sg_late_ok"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_late_ok") > 0);

        // An open table list asks every 5 s while it has no answer (TableListView.ts:256-265): one waits, the rest fold.
        for (var poll = 0; poll < 17; poll++)
        {
            await SendAsync(socket, TableList());
        }

        await PingAsync(socket, 1);
        var (type, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, socket, TimeSpan.FromMinutes(8));

        Assert.Equal(WebSocketMessageType.Binary, type);
        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(104, (await ReceiveAsync(socket))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(TableListReply, (await ReceiveAsync(socket)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
    }

    [Fact]
    public async Task A_balance_event_reaches_every_lobby_of_the_player_in_the_codec_each_logged_in_with_and_no_other()
    {
        await using var host = new FakeHost();
        using var binaryTab = await host.ConnectAsync();
        using var jsonTab = await host.ConnectAsync("/ws/cardgame-json");
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(binaryTab);
        await LogInAndDrainAsync(jsonTab, json: true);
        await LogInAndDrainAsync(other, json: false, "sg_other");

        // Two tabs of player 42 (V15): 400 moved from main to safe, one entry in each.
        await host.Bus.DeliverAsync(Balances(gold: 600, goldSeq: 2, safe: 400, safeSeq: 1));

        const string Pushed = """[5,{"cmd":310,"As":{"gold":600,"safe":400}}]""";
        Assert.Equal(Pushed, (await ReceiveAsync(binaryTab)).ToJsonString());
        // A JSON-mode tab reads no binary frame (C11).
        Assert.Equal(Pushed, (await ReceiveTextAsync(jsonTab)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(other);
    }

    [Fact]
    public async Task Balances_late_or_delivered_twice_never_move_a_lobby_back_and_a_refresh_never_shows_older_ones()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        // It shows 1,000 at the first entry of main.
        await LogInAndDrainAsync(lobby);

        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":700,"safe":300}}]""", (await ReceiveAsync(lobby)).ToJsonString());

        // V15: the event of the entry before, arriving late; the same one again; one behind in the safe. None is newer.
        await host.Bus.DeliverAsync(Balances(gold: 800, goldSeq: 2, safe: 200, safeSeq: 1));
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1));
        await host.Bus.DeliverAsync(Balances(gold: 900, goldSeq: 4, safe: 100, safeSeq: 0));
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);

        // A refresh whose read is behind what the lobby shows answers with what it shows: from whichever source, the
        // balance never moves back.
        host.Ledger.Hold(new PlayerBalances(42, Gold: 800, GoldSeq: 2, Safe: 200, SafeSeq: 1));
        await SendAsync(lobby, RefreshMoney());
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":700,"safe":300}}]""", (await ReceiveAsync(lobby)).ToJsonString());

        // Newer in one account and behind in none: shown.
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 350, safeSeq: 2));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":700,"safe":350}}]""", (await ReceiveAsync(lobby)).ToJsonString());
    }

    [Fact]
    public async Task A_balance_change_committed_while_a_lobby_logs_in_reaches_it_right_after_the_answer()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Ledger.ReadGate = gate;
        await SendAsync(lobby, LogIn("Simms", "sg_fake"));
        await host.Ledger.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // A transfer commits after the snapshot of the LogIn's read: the read has not got it, its event has. Joined to
        // the directory only after the read, the lobby missed the event and showed the old balance (§4.6).
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 2, safe: 300, safeSeq: 1));
        gate.SetResult();

        Assert.Equal("""[1,true]""", (await ReceiveAsync(lobby)).ToJsonString());
        Assert.Equal(1_000, (await ReceiveAsync(lobby))[1]!["As"]!["gold"]!.GetValue<long>());
        Assert.Equal(104, (await ReceiveAsync(lobby))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":700,"safe":300}}]""", (await ReceiveAsync(lobby)).ToJsonString());
    }

    [Fact]
    public async Task A_balance_event_after_the_lobby_logged_out_or_in_as_another_player_is_not_sent()
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        await LogInAndDrainAsync(lobby);
        await SendAsync(lobby, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(lobby)).ToJsonString());

        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1));
        await LogInAndDrainAsync(lobby, json: false, "sg_other");
        await host.Bus.DeliverAsync(Balances(gold: 600, goldSeq: 4, safe: 400, safeSeq: 1));
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);

        // Its own player's are.
        await host.Bus.DeliverAsync(Balances(gold: 5, goldSeq: 2, safe: 0, safeSeq: 0, playerId: 44));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":5,"safe":0}}]""", (await ReceiveAsync(lobby)).ToJsonString());
    }

    [Fact]
    public async Task A_balance_event_queued_behind_the_lobbys_logout_is_not_sent()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var lobby = await host.ConnectAsync();
        await LogInAndDrainAsync(lobby);
        // The work loop held by a minigame LogIn the database answers on its third call only; a LogOut queued behind it.
        await SendAsync(lobby, LogIn("MiniGame", "sg_flaky"));
        await WaitUntilAsync(() => host.Identity.Calls("sg_flaky") > 0);
        await SendAsync(lobby, Frame(2, "Simms"));
        await PingAsync(lobby, 1);

        // Offered while the lobby is still logged in: the push waits behind the LogOut.
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1));
        var (_, bytes, _) = await AdvanceUntilReceivedAsync(host.Clock, lobby, TimeSpan.FromMinutes(1));

        Assert.Equal("""[1,true]""", WireCodec.DecodeMessagePack(bytes)!.ToJsonString());
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(lobby)).ToJsonString());
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(lobby);
        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.pushes|balance gone") >= 1);
        Assert.Equal(1, metrics.Total("realtime.pushes|balance gone"));
        Assert.Equal(0, metrics.Total("realtime.pushes|balance sent"));
    }

    [Fact]
    public async Task A_lobby_leaves_the_directory_when_it_logs_out_when_its_socket_ends_and_when_its_login_fails_after_joining()
    {
        await using var host = new FakeHost();
        var directory = host.Services.GetRequiredService<LobbyDirectory>();
        using var loggedOut = await host.ConnectAsync();
        var dropped = await host.ConnectAsync();
        using var failing = await host.ConnectAsync();
        await LogInAndDrainAsync(loggedOut);
        await LogInAndDrainAsync(dropped, json: false, "sg_other");
        Assert.Equal([42L, 44L], directory.PlayerIds().Order());

        await SendAsync(loggedOut, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(loggedOut)).ToJsonString());
        dropped.Abort();
        dropped.Dispose();
        // A LogIn that joined, then failed on its read for good (a missing table): closed with 1011.
        host.Ledger.Broken = true;
        await SendAsync(failing, LogIn("Simms", "sg_fake"));
        Assert.Equal(WebSocketCloseStatus.InternalServerError, (await ReceiveCloseAsync(failing)).Status);

        // Nothing kept for lobbies that are gone: no push, no memory.
        await WaitUntilAsync(() => directory.PlayerIds().Length == 0);
    }

    [Fact]
    public async Task A_ticker_event_reaches_every_lobby_and_every_lobby_logging_in_after_it_but_no_minigame()
    {
        await using var host = new FakeHost();
        using var binaryTab = await host.ConnectAsync();
        using var jsonTab = await host.ConnectAsync("/ws/cardgame-json");
        using var minigame = await host.ConnectAsync("/ws/minigame");
        await LogInAndDrainAsync(binaryTab);
        await LogInAndDrainAsync(jsonTab, json: true, "sg_other");
        await SendAsync(minigame, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(minigame)).ToJsonString());

        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng", "Xu ảo miễn phí"]));

        // C16: each push replaces the ticker; bcm always an array of strings.
        const string Ticker = """[5,{"cmd":104,"ur":0,"bcm":["Chào mừng","Xu ảo miễn phí"],"na":0}]""";
        Assert.Equal(Ticker, (await ReceiveAsync(binaryTab)).ToJsonString(Unescaped));
        Assert.Equal(Ticker, (await ReceiveTextAsync(jsonTab)).ToJsonString(Unescaped));
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(minigame);
        using var later = await host.ConnectAsync();
        await SendAsync(later, LogIn("Simms", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(later)).ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(later))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(Ticker, (await ReceiveAsync(later)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task After_the_bus_reconnects_every_lobbys_balances_are_read_again_and_only_changed_ones_pushed()
    {
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var changed = await host.ConnectAsync();
        using var unchanged = await host.ConnectAsync();
        await LogInAndDrainAsync(changed);
        await LogInAndDrainAsync(unchanged, json: false, "sg_other");
        // A transfer whose event was sent while the listener was away: lost.
        host.Ledger.Hold(new PlayerBalances(42, Gold: 600, GoldSeq: 2, Safe: 400, SafeSeq: 1));

        await host.Bus.ResyncAsync();

        Assert.Equal("""[5,{"cmd":310,"As":{"gold":600,"safe":400}}]""", (await ReceiveAsync(changed)).ToJsonString());
        // Both lobbies decided — one sent, one not newer — and the resync measured.
        var metrics = await MetricsUntilAsync(
            host, 0, m => m.Total("realtime.pushes|balance stale") >= 1 && m.Samples("realtime.lobby.resync.duration") >= 1);
        Assert.Equal(1, metrics.Total("realtime.pushes|balance sent"));
        Assert.Equal(1, metrics.Total("realtime.pushes|balance stale"));
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(unchanged);
    }

    /// <summary>A socket logged in as login 3, kicked at the start of the clock: signed out elsewhere.</summary>
    private static async Task<KickedSocket> KickedAsync()
    {
        var host = new FakeHost();
        var socket = await host.ConnectAsync();
        await SendAsync(socket, LogIn("Simms", "sg_other"));
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        host.Identity.Ended[3] = LoginEnd.SignedOut;
        await host.Bus.DeliverAsync(new LoginsEnded([3], LoginEnd.SignedOut));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        // The kick's turn is over, its deadline armed: the frame goes out before the deadline starts, and a clock moved in
        // between would start it late.
        await AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(socket);
        return new KickedSocket(host, socket);
    }

    /// <summary>A drain participant (P5: a game actor settling its rounds) that holds the drain until released.</summary>
    private sealed class HeldParticipant : IDrainParticipant
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task DrainAsync(CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// A drain participant deaf to its token — a round settling through a call that takes none (P5) — until the test lets
    /// go: a drain that waits for it fails the test, never hangs the run.
    /// </summary>
    private sealed class DeafParticipant : IDrainParticipant
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task DrainAsync(CancellationToken cancellationToken) => Release.Task;
    }

    /// <summary>A drain participant deaf to its token that fails once the test lets go: a refund that throws late (P5).</summary>
    private sealed class LateFailingParticipant : IDrainParticipant
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task DrainAsync(CancellationToken cancellationToken)
        {
            await Release.Task;
            throw new InvalidOperationException("a refund that failed late");
        }
    }

    /// <summary>A drain participant that fails: a game actor whose rounds cannot be settled (P5).</summary>
    private sealed class FailingParticipant : IDrainParticipant
    {
        public Task DrainAsync(CancellationToken cancellationToken) =>
            Task.FromException(new InvalidOperationException("a round that cannot be settled"));
    }

    private sealed record KickedSocket(FakeHost Host, WebSocket Socket) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Socket.Dispose();
            await Host.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_stopping_host_closes_every_socket_with_1012_spread_over_its_10_s_window()
    {
        await using var host = new FakeHost();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 30; i++)
            {
                sockets.Add(await host.ConnectAsync());
                // Its pong comes from its read loop, which runs once the socket has joined the drain: an opening the
                // client sees done may not have been admitted yet, and one admitted while draining closes at once.
                await PingAsync(sockets[^1], 1);
            }

            await LogInAndDrainAsync(sockets[0]);
            var drain = host.Services.GetRequiredService<SocketDrain>();

            // SIGTERM (docs/THIET-KE-P4.md §4.7.1): what the host calls on its hosted services. Logged in or not, every socket.
            var stopping = drain.StopAsync(Ct);
            // The moments are set on this clock once the participants' turn is over, which takes real time on a loaded host.
            await drain.Listed.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            var closes = sockets.Select(socket => ReceiveMessageAsync(socket, TimeSpan.FromSeconds(60))).ToArray();
            var closedAt = new TimeSpan?[sockets.Count];
            var step = TimeSpan.FromMilliseconds(250);
            for (var advanced = TimeSpan.Zero; advanced <= TimeSpan.FromSeconds(12) && closedAt.Any(at => at is null);)
            {
                host.Clock.Advance(step);
                advanced += step;
                await Task.Delay(10, Ct);
                for (var i = 0; i < closes.Length; i++)
                {
                    if (closedAt[i] is null && closes[i].IsCompleted)
                    {
                        closedAt[i] = advanced;
                    }
                }
            }

            Assert.All(closes, close => Assert.Equal(WebSocketMessageType.Close, close.Result.Type));
            Assert.All(sockets, socket => Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), (socket.CloseStatus, socket.CloseStatusDescription)));
            // Within the window (a step of slack), and spread over it: the clients come back spread, not as one storm.
            Assert.All(closedAt, at => Assert.True(at <= SocketDrain.Window + step, $"closed at {at}"));
            Assert.True(closedAt.Max() - closedAt.Min() >= TimeSpan.FromSeconds(5), $"closes from {closedAt.Min()} to {closedAt.Max()}");
            await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }
        finally
        {
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_socket_admitted_while_the_host_drains_is_closed_at_once_with_1012_not_refused()
    {
        await using var host = new FakeHost();
        using var early = await host.ConnectAsync();
        await PingAsync(early, 1);
        var drain = host.Services.GetRequiredService<SocketDrain>();
        var stopping = drain.StopAsync(Ct);

        // Admitted before Kestrel stopped listening: V9 counts no refused opening. A client logged in reconnects on 1012 (patch
        // 5.1); one whose first LogIn this close overtakes shows its login-error popup instead — accepted, rare (docs/THIET-KE-P4.md
        // §4.7.1; review P4.6 round 4).
        using var late = await host.ConnectAsync();
        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAsync(late));

        // The drain lists its sockets after its participants' turn, and on a loaded host the games' drivers take real time
        // there: the clock moves only once the moments are set (CI, 2026-10-16: it ran its 12 s before, and the early socket's
        // close never came).
        await drain.Listed.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await ReceiveCloseAfterAdvancingAsync(host.Clock, early, TimeSpan.FromSeconds(12));

        // The late socket may have joined before that listing and be listed too, its own moment in the window on this clock.
        // Moved on until the drain is done (CI, 2026-10-16: the clock stopped at the early socket's close and the stop waited
        // out its 10 s).
        for (var advanced = TimeSpan.Zero; !stopping.IsCompleted && advanced <= SocketDrain.Window; advanced += TimeSpan.FromMilliseconds(250))
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }

        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_socket_that_ended_is_no_longer_drained()
    {
        await using var host = new FakeHost();
        using (var gone = await host.ConnectAsync())
        {
            await gone.CloseAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
            await host.Logs.WaitForAsync("Socket session ended");
        }

        await host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        await host.Logs.WaitForAsync("Draining: 0 socket(s) closed with 1012 within 10 s");
    }

    [Fact]
    public async Task A_socket_that_ends_within_the_window_is_not_waited_for()
    {
        await using var host = new FakeHost();
        var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);
        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);

        // The client goes before its moment came: the drain is done with it — the clock never moved.
        socket.Abort();
        socket.Dispose();

        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task The_drain_participants_finish_before_any_socket_is_closed()
    {
        var participant = new HeldParticipant();
        await using var host = new FakeHost(participants: [participant]);
        using var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);
        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
        try
        {
            await participant.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

            // A participant settling its rounds (P5) holds every socket open, past the window.
            for (var i = 0; i < 15 * 4; i++)
            {
                host.Clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(5, Ct);
            }

            await PingAsync(socket, 2);
        }
        finally
        {
            // Never left holding: the host's own stop, at the end of the test, runs the participants again.
            participant.Release.TrySetResult();
        }

        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_bet_whose_commit_has_no_answer_as_the_host_stops_reaches_no_socket_its_answer_comes_once_they_are_closed()
    {
        // Review P5.6 round 2, M2-S4: a bet whose batch may be applied when the host stops is answered "unknown", which a
        // socket would read as the busy wording — an invitation to bet again on a bet that may be in the round. It reaches
        // no socket because of an ORDER: the host closes its sockets while it STOPS its services (SocketDrain), and the bet
        // writer answers nothing then — only when the host disposes it, which Program does after the stop. Here the host is
        // told to stop as SIGTERM tells it: the next frame the bettor's socket gets is its 1012 — not the busy wording, which
        // an answer given while the socket was open would have put before it — and the bet is answered, as unknown, after.
        var opened = DateTimeOffset.UtcNow;
        var classic = new global::Games.TaiXiu.RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
        var scripted = new ScriptedRounds();
        scripted.Show(new Platform.Infrastructure.Games.TaiXiu.RoundRecord(
            10, 1, Platform.Infrastructure.Games.TaiXiu.RoundStatus.Open, classic, opened, opened + classic.Betting, null, null, null, null, null));
        var posts = 0;
        var rounds = new HookedRounds(scripted)
        {
            // The batch's COMMIT gets no answer, at every attempt; its round stays open, so its fate is never sealed.
            Before = (call, _) =>
            {
                if (call != StoreCall.PostBetBatch)
                {
                    return Task.CompletedTask;
                }

                Interlocked.Increment(ref posts);
                return Task.FromException(new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:bet:lost"), new TimeoutException("no answer to COMMIT")));
            },
            Refuses = call => call == StoreCall.ReadBetBatchFate,
        };
        await using var host = new FakeHost(rounds: rounds);
        using var recorder = new MeterRecorder(host.Services.GetRequiredService<Platform.GameHost.Games.TaiXiu.TaiXiuMetrics>().Meter);
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        var view = host.Services.GetRequiredService<Platform.GameHost.Games.TaiXiu.TaiXiuRoundView>();
        await WaitUntilAsync(() => view.Current is not null);
        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1000, ["b"] = 1_000, ["aid"] = 1, ["sid"] = 1, ["eid"] = 1 }));
        await WaitUntilAsync(() => Volatile.Read(ref posts) > 0);

        // Program's own run does the rest, as in production: it stops every service, then disposes them.
        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (recorder.Sum("taixiu.bets") == 0)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, timeout.Token);
        }

        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Equal(1, recorder.Sum("taixiu.bets"));
    }

    [Fact]
    public async Task A_bet_found_taken_once_its_round_has_closed_is_answered_with_the_game_as_it_stands_not_as_a_fresh_acceptance()
    {
        // Review P5.6 round 3, M3-2: the COMMIT of a bet's batch gets no answer and did land; the round closes before the
        // batch is sent again; its fate is read: taken. The client paints frame 1000 as "Đặt cược thành công!" on whatever
        // round it shows (the frame names no session) — after betting closed, after the dice, in the next round. So no 1000:
        // the zone is answered as its own 1005 would be — the round as it stands, its stake in it. And it is answered when
        // the host SEES the round close (its view's next read), not at the end of the writer's pause.
        var opened = DateTimeOffset.UtcNow;
        var classic = new global::Games.TaiXiu.RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
        var open = new Platform.Infrastructure.Games.TaiXiu.RoundRecord(
            10, 1, Platform.Infrastructure.Games.TaiXiu.RoundStatus.Open, classic, opened, opened + classic.Betting, null, null, null, null, null);
        var scripted = new ScriptedRounds();
        scripted.Show(open);
        var posts = 0;
        var closed = false;
        var rounds = new HookedRounds(scripted)
        {
            // The batch's COMMIT gets no answer — and landed: once the round is closed, its bet is in it.
            Before = (call, _) =>
            {
                if (call != StoreCall.PostBetBatch)
                {
                    return Task.CompletedTask;
                }

                Interlocked.Increment(ref posts);
                return Task.FromException(new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:bet:lost"), new TimeoutException("no answer to COMMIT")));
            },
            Fate = batch => !Volatile.Read(ref closed)
                ? null
                : new Platform.Infrastructure.Games.TaiXiu.BetBatchOutcome(
                    batch.Bets.ToDictionary(bet => bet.RequestId, bet => new Platform.Infrastructure.Games.TaiXiu.BetReceipt(bet.Amount, bet.Amount, 1)),
                    new Dictionary<Guid, global::Games.TaiXiu.BetRefusal?>()),
        };
        await using var host = new FakeHost(rounds: rounds);
        using var socket = await host.ConnectAsync("/ws/minigame");
        await SendAsync(socket, LogIn("MiniGame", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        var view = host.Services.GetRequiredService<Platform.GameHost.Games.TaiXiu.TaiXiuRoundView>();
        await WaitUntilAsync(() => view.Current is not null);
        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1000, ["b"] = 1_000, ["aid"] = 1, ["sid"] = 1, ["eid"] = 1 }));
        await WaitUntilAsync(() => Volatile.Read(ref posts) > 0);

        // The round closes, with the bet in it. One read of the host's view later — a quarter of a second, not the writer's
        // pause (half a second here, twelve at its longest) — the bet is answered.
        // As a close leaves it: the whole stake matched (nothing refunded), won at thirteen, less the rake.
        scripted.Positions(open.Id, new Platform.Infrastructure.Games.TaiXiu.PositionRecord(42, global::Games.TaiXiu.Side.Tai, 1_000, 0, 1_980, 20));
        scripted.Show(open with
        {
            Status = Platform.Infrastructure.Games.TaiXiu.RoundStatus.Closed, ClosedAt = open.ClosesAt, Dice = new global::Games.TaiXiu.Dice(2, 5, 6), Matched = 1_000,
        });
        Volatile.Write(ref closed, true);
        host.Clock.Advance(Platform.GameHost.Games.TaiXiu.TaiXiuRoundView.PollInterval);

        var own = (await ReceiveAsync(socket)).ToJsonString();
        var answer = (await ReceiveAsync(socket)).ToJsonString();

        Assert.Equal(1, Volatile.Read(ref posts));
        // The bettor's own 1004 first: its zone never took this round's close, and the client takes what it won from a 1004
        // alone (round 2, NC-2 — the rule of every snapshot a bettor did not ask for in a round closed and not settled).
        // The same whichever comes first, the narrator's first telling or the bet's answer.
        Assert.Equal(Won1980, own);
        // Then the snapshot of the round as it stands — session 1, closed, this player's 1,000 on Tài in it — never a 1000.
        Assert.StartsWith("""[5,{"cmd":1005,"sid":1,"gS":3,""", answer, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":1000}""", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_drain_participant_that_fails_neither_skips_the_next_nor_keeps_the_sockets_from_their_1012()
    {
        // Review P4.6 round 4 (A4-4): the participants were awaited with no catch — one that failed ended the drain there: the
        // ones after it never ran (P5: rounds left unsettled), and no socket was told 1012 — Kestrel cut each at the end of
        // the shutdown timeout, 1006.
        var next = new HeldParticipant();
        next.Release.SetResult();
        await using var host = new FakeHost(participants: [new FailingParticipant(), next]);
        using var socket = await host.ConnectAsync();
        await PingAsync(socket, 1);

        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);

        await next.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await host.Logs.WaitForAsync("Drain participant FailingParticipant failed; the drain goes on");
    }

    [Fact]
    public async Task A_drain_participant_deaf_to_its_token_holds_up_neither_the_next_nor_the_sockets_past_its_share_of_the_stop()
    {
        // Review P4.6 round 5 (A5-4): awaited with the stop's whole token, a participant that never ended held the ones after
        // it and every socket until Kestrel cut them at 75 s (1006).
        var deaf = new DeafParticipant();
        var next = new HeldParticipant();
        next.Release.SetResult();
        await using var host = new FakeHost(participants: [deaf, next]);
        using var socket = await host.ConnectAsync();
        // Logged in: the share of the stop runs past the 60 s a socket gets to log in.
        await LogInAndDrainAsync(socket);
        try
        {
            var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
            await AdvanceInStepsAsync(host.Clock, SocketDrain.ParticipantsShare - TimeSpan.FromSeconds(1));
            Assert.False(next.Started.Task.IsCompleted, "the next participant started before the deaf one's share was over");
            await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(2));

            await next.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
            await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await host.Logs.WaitForAsync("Drain participant DeafParticipant ran out of the participants' share of the stop; the drain goes on");
        }
        finally
        {
            // Never left holding: the host's own stop, at the end of the test, runs the participants again.
            deaf.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task A_drain_participant_that_gives_up_at_its_token_is_told_as_leaving_its_work_unsettled()
    {
        // Review P4.6 round 7 (A7-1): a participant that honours its token the usual .NET way ends Canceled — read as finished,
        // "ended after its share", though what it was settling is as unsettled as after a fault.
        var cooperative = new HeldParticipant();
        await using var host = new FakeHost(participants: [cooperative]);
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);

        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
        await AdvanceInStepsAsync(host.Clock, SocketDrain.ParticipantsShare + TimeSpan.FromSeconds(1));

        await host.Logs.WaitForAsync("Drain participant HeldParticipant ran out of the participants' share of the stop; the drain goes on");
        await host.Logs.WaitForAsync(
            "Drain participant HeldParticipant gave up at its token after its share of the stop: what it was settling may be left unsettled");
        await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_drain_participant_whose_turn_comes_after_the_share_is_told_it_was_given_none_and_a_late_one_that_finishes_is_told_finished()
    {
        // Review P4.6 round 7 (A7-1): the one after a deaf participant is called with its token already cancelled, and was
        // reported as having run out of a share it never had.
        var deaf = new DeafParticipant();
        var next = new HeldParticipant();
        await using var host = new FakeHost(participants: [deaf, next]);
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        try
        {
            var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
            await AdvanceInStepsAsync(host.Clock, SocketDrain.ParticipantsShare + TimeSpan.FromSeconds(1));

            await host.Logs.WaitForAsync("Drain participant DeafParticipant ran out of the participants' share of the stop; the drain goes on");
            await host.Logs.WaitForAsync(
                "Drain participant HeldParticipant was given none of the participants' share of the stop: it was spent before its turn; the drain goes on");
            Assert.Equal(0, host.Logs.Count("Drain participant HeldParticipant ran out of the participants' share of the stop; the drain goes on"));

            // Heard late as given none, not "after its share" (review P4.6 round 8).
            await host.Logs.WaitForAsync(
                "Drain participant HeldParticipant gave up at its token with none of the share of the stop: what it was settling may be left unsettled");
            Assert.Equal(0, host.Logs.Count(
                "Drain participant HeldParticipant gave up at its token after its share of the stop: what it was settling may be left unsettled"));

            deaf.Release.SetResult();

            await host.Logs.WaitForAsync("Drain participant DeafParticipant finished after its share of the stop");
            await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12));
            await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }
        finally
        {
            deaf.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task A_fault_no_path_expects_in_the_work_loop_still_closes_the_socket_1011_and_releases_it()
    {
        // Review P4.6 round 7 (A7-2): the handler's Error line threw before the close was requested — the work loop died, the
        // socket stayed open answering pings and nothing else, and its end skipped the release: its place, its lobby.
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        var directory = host.Services.GetRequiredService<LobbyDirectory>();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Logs.ThrowOn = "Socket closed: handling a frame failed";
        host.Ledger.Hold(new PlayerBalances(42, Gold: FakeLedger.BeyondJavaScript, GoldSeq: 2, Safe: 0, SafeSeq: 0));

        await SendAsync(socket, RefreshMoney());

        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveCloseAsync(socket));
        // The client answers the close, as a browser does: the session ends, and whatever its loops did, it is released.
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        await WaitUntilAsync(() => registry.PlacesOf(1) == 0 && directory.PlayerIds().Length == 0);
    }

    [Fact]
    public async Task A_fault_no_path_expects_at_a_login_deadline_still_closes_the_socket_1008()
    {
        // Review P4.6 round 7 (A7-2): the "no login" line threw before the close — the never-logged-in socket's supervisor and
        // the logged-out socket's deadline alike: open for good, pings answered, a LogIn never.
        await using var host = new FakeHost();
        using var never = await host.ConnectAsync();
        using var loggedOut = await host.ConnectAsync();
        await LogInAndDrainAsync(loggedOut);
        await SendAsync(loggedOut, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(loggedOut)).ToJsonString());
        host.Logs.ThrowOn = "Socket closed: no login before the deadline";

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(61));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(never));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(loggedOut));
    }

    [Fact]
    public async Task Both_login_deadlines_tell_their_no_login_line_once_after_the_close()
    {
        // Review P4.6 round 8 (A8-3): round 7 moved this line after the close and only a throwing logger pinned it — a line
        // never written passed as well.
        await using var host = new FakeHost();
        using var never = await host.ConnectAsync();
        using var loggedOut = await host.ConnectAsync();
        await LogInAndDrainAsync(loggedOut);
        await SendAsync(loggedOut, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(loggedOut)).ToJsonString());

        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(61));

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(never));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(loggedOut));
        await WaitUntilAsync(() => host.Logs.Count("Socket closed: no login before the deadline") >= 2);
        Assert.Equal(2, host.Logs.Count("Socket closed: no login before the deadline"));
    }

    [Fact]
    public async Task A_cut_off_whose_line_throws_still_aborts_the_socket_and_releases_it()
    {
        // Review P4.6 round 8 (A8-1): the cut-off wrote its line before it acted, and the teardown awaited it ahead of the
        // release — a line that threw left a close no client took alive, and the socket's place held for good.
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        host.Logs.ThrowOn = "Socket cut off: the client did not take its close within the grace";
        try
        {
            // The logout's deadline closes it (1008); the client never takes the close, and its grace runs out.
            await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(61));
            await AdvanceInStepsAsync(host.Clock, SocketConnection.CloseGrace + TimeSpan.FromSeconds(1));

            await WaitUntilAsync(() => registry.PlacesOf(1) == 0);
        }
        finally
        {
            host.Logs.ThrowOn = null;
        }
    }

    [Fact]
    public async Task A_fault_no_path_expects_in_an_eviction_s_line_neither_keeps_the_oldest_open_nor_fails_the_newest()
    {
        // Review P4.6 round 8 (A8-2): the eviction's line was written on the newer socket's LogIn, before the close was asked
        // for — a line that threw left the oldest open and out of the book, and closed the newest's LogIn with 1011.
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < 16; i++)
            {
                sockets.Add(await host.ConnectAsync());
                await LogInAndDrainAsync(sockets[i]);
            }

            host.Logs.ThrowOn = "Socket closed: a newer session of the same login took its place";
            sockets.Add(await host.ConnectAsync());
            await LogInAndDrainAsync(sockets[16]);

            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), await ReceiveCloseAsync(sockets[0]));
            await sockets[0].CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
            await WaitUntilAsync(() => registry.PlacesOf(1) == 16);
            await PingAsync(sockets[16], 1);
        }
        finally
        {
            host.Logs.ThrowOn = null;
            DisposeAll(sockets);
        }
    }

    [Fact]
    public async Task A_fault_no_path_expects_in_a_kick_s_line_still_closes_the_socket()
    {
        // Review P4.6 round 8 (A8-2): written on the bus's or the sweep's thread before the close was asked for, a line that
        // threw left the socket logged in to a login that had ended, and stopped the kicks of the login's other sockets.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, LogIn("MiniGame", "sg_slow"));
        await host.Identity.SlowCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(socket, Frame(2, "MiniGame"));
        }

        await PingAsync(socket, 1);
        host.Logs.ThrowOn = "Socket closed: its login ended while its work queue was full";
        try
        {
            host.Identity.Ended[1] = LoginEnd.Replaced;
            await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));

            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveCloseAsync(socket));
        }
        finally
        {
            host.Logs.ThrowOn = null;
        }
    }

    [Fact]
    public async Task A_drain_line_that_throws_skips_neither_the_participants_after_it_nor_a_socket_s_1012()
    {
        // Review P4.6 round 8 (A8-2): a line of the participants' turn that threw ended the drain there — the participants
        // after it never ran, no socket was told 1012, and Kestrel cut them all at 75 s with 1006.
        var deaf = new DeafParticipant();
        var first = new HeldParticipant();
        var second = new HeldParticipant();
        await using var host = new FakeHost(participants: [deaf, first, second]);
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Logs.ThrowOn =
            "Drain participant HeldParticipant was given none of the participants' share of the stop: it was spent before its turn; the drain goes on";
        try
        {
            var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
            await AdvanceInStepsAsync(host.Clock, SocketDrain.ParticipantsShare + TimeSpan.FromSeconds(1));

            await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            // Heard before the line that threw: their late end is still told.
            await WaitUntilAsync(() => host.Logs.Count(
                "Drain participant HeldParticipant gave up at its token with none of the share of the stop: what it was settling may be left unsettled") == 2);
            Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
            var fault = await Assert.ThrowsAsync<AggregateException>(() => stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct));
            Assert.Equal(2, fault.InnerExceptions.Count);
        }
        finally
        {
            host.Logs.ThrowOn = null;
            deaf.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task A_drain_whose_draining_line_throws_still_tells_every_socket_1012()
    {
        // Review P4.6 round 8 (A8-2): the line came before the 1012s, and one that threw skipped them all.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Logs.ThrowOn = "Draining: 1 socket(s) closed with 1012 within 10 s";
        try
        {
            var drain = host.Services.GetRequiredService<SocketDrain>();
            var stopping = drain.StopAsync(Ct);

            // The moment is set on this clock once the participants' turn is over (real time on a loaded host; CI 2026-10-16
            // ran the 12 s before it and waited 30 s for a close that was never due).
            await drain.Listed.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
            // The logger's own fault (the line's), not a drain that hung: any exception passed a TimeoutException too (review
            // P4.6 round 9).
            await Assert.ThrowsAsync<AggregateException>(() => stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        }
        finally
        {
            host.Logs.ThrowOn = null;
        }
    }

    [Fact]
    public async Task A_session_end_line_that_throws_still_releases_the_socket()
    {
        // Review P4.6 round 9 (A9-2): the release comes before the teardown's last line; no test held it there.
        await using var host = new FakeHost();
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        host.Logs.ThrowOn = "Socket session ended";
        try
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
            await WaitUntilAsync(() => registry.PlacesOf(1) == 0);
        }
        finally
        {
            host.Logs.ThrowOn = null;
        }
    }

    [Fact]
    public async Task A_cancellation_callback_that_throws_still_lets_the_socket_be_released()
    {
        // Review P4.6 round 9 (A9-1): the teardown's cancel rethrew a callback's fault — another thread's code, Npgsql's or a
        // P5 handler's — and skipped the loops, the writer, the cut-off and the release: the place held for good.
        var handler = new ThrowingOnCancelHandler();
        await using var host = new FakeHost(commands: () => new ZoneCommands(
            [new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, Budget: null, RequiresLogin: true, handler)]));
        var registry = host.Services.GetRequiredService<SocketRegistry>();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, Frame(6, "Simms", "testPlugin", new JsonObject { ["cmd"] = 9001 }));
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // The client goes while the handler waits on the session's token.
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        await WaitUntilAsync(() => registry.PlacesOf(1) == 0);
    }

    [Fact]
    public async Task A_push_dropped_whose_line_throws_still_comes_with_the_next_offer()
    {
        // Review P4.6 round 9 (A9-3): written on the bus's thread before the lobby's member was told the push was not queued,
        // a line that threw left the member "queued" for good — that lobby was never pushed to again.
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        await SendAsync(socket, LogIn("MiniGame", "sg_race"));
        await host.Identity.RaceRead.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(socket, Frame(2, "MiniGame"));
        }

        await PingAsync(socket, 1);
        host.Logs.ThrowOn = "A lobby push (balance) was not queued: the work queue is full or the socket closing";
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 0, safeSeq: 0)));
        }
        finally
        {
            host.Logs.ThrowOn = null;
        }

        host.Identity.RaceRelease.SetResult();
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
        }

        // A newer balance, the queue empty again: pushed ahead of the sentinel's answer.
        await host.Bus.DeliverAsync(Balances(gold: 800, goldSeq: 4, safe: 0, safeSeq: 0));
        await SendAsync(socket, Frame(2, "MiniGame"));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":800,"safe":0}}]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_balance_offer_reaches_every_lobby_of_the_player_whatever_one_of_them_threw()
    {
        // Review P4.6 round 9 (A9-3): the fan-out stopped at the first lobby whose line threw — the player's other lobbies
        // never had the offer.
        await using var host = new FakeHost();
        using var full = await host.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(full);
        await LogInAndDrainAsync(other);
        await SendAsync(full, LogIn("MiniGame", "sg_race"));
        await host.Identity.RaceRead.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(full, Frame(2, "MiniGame"));
        }

        await PingAsync(full, 1);
        host.Logs.ThrowOn = "A lobby push (balance) was not queued: the work queue is full or the socket closing";
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 0, safeSeq: 0)));

            // The other lobby of the player has it, ahead of the sentinel's answer.
            await SendAsync(other, Frame(2, "MiniGame"));
            Assert.Equal("""[5,{"cmd":310,"As":{"gold":700,"safe":0}}]""", (await ReceiveAsync(other)).ToJsonString());
        }
        finally
        {
            host.Logs.ThrowOn = null;
            host.Identity.RaceRelease.TrySetResult();
        }
    }

    [Fact]
    public async Task A_ticker_change_reaches_every_lobby_whatever_one_of_them_threw()
    {
        // Review P4.6 round 10 (A10-2): the ticker's fan-out tells every lobby too (round 9, A9-3) — no test held it.
        await using var host = new FakeHost();
        using var full = await host.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(full);
        await LogInAndDrainAsync(other, json: false, "sg_other");
        await SendAsync(full, LogIn("MiniGame", "sg_race"));
        await host.Identity.RaceRead.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(full, Frame(2, "MiniGame"));
        }

        await PingAsync(full, 1);
        host.Logs.ThrowOn = "A lobby push (ticker) was not queued: the work queue is full or the socket closing";
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => host.Bus.DeliverAsync(new LobbyTickerChanged(["a new line"])));

            await SendAsync(other, Frame(2, "MiniGame"));
            Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["a new line"],"na":0}]""", (await ReceiveAsync(other)).ToJsonString());
        }
        finally
        {
            host.Logs.ThrowOn = null;
            host.Identity.RaceRelease.TrySetResult();
        }
    }

    [Fact]
    public async Task A_resync_offers_every_player_whatever_one_lobby_threw()
    {
        // Review P4.6 round 10 (A10-1): the resync's offers shared the read's catch — one lobby whose line threw ended the
        // round, every player after it unoffered, told as balances not read, the round unmeasured.
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var full = await host.ConnectAsync();
        using var other = await host.ConnectAsync();
        await LogInAndDrainAsync(full);
        await LogInAndDrainAsync(other, json: false, "sg_other");
        await SendAsync(full, LogIn("MiniGame", "sg_race"));
        await host.Identity.RaceRead.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        for (var i = 0; i < 16; i++)
        {
            await SendAsync(full, Frame(2, "MiniGame"));
        }

        await PingAsync(full, 1);
        // Both players' balances moved while the bus was away. Read in player order (as the real read): player 42's lobby,
        // the full one, is offered first.
        host.Ledger.Hold(new PlayerBalances(42, Gold: 700, GoldSeq: 3, Safe: 0, SafeSeq: 0));
        host.Ledger.Hold(new PlayerBalances(44, Gold: 500, GoldSeq: 2, Safe: 0, SafeSeq: 0));
        host.Logs.ThrowOn = "A lobby push (balance) was not queued: the work queue is full or the socket closing";
        try
        {
            await host.Bus.ResyncAsync();
            await host.Logs.WaitForAsync(
                "Offering the lobby balances read again after the bus reconnected failed 1 time(s); the other offers went on");

            // Player 44's lobby was offered after the one that threw.
            await SendAsync(other, Frame(2, "MiniGame"));
            Assert.Equal("""[5,{"cmd":310,"As":{"gold":500,"safe":0}}]""", (await ReceiveAsync(other)).ToJsonString());
            Assert.Equal(0, host.Logs.Count("Lobby balances not read again after the bus reconnected, for a reason other than the database being unavailable"));
            var metrics = await MetricsUntilAsync(host, 0, m => m.Samples("realtime.lobby.resync.duration") >= 1);
            Assert.Equal(1, metrics.Samples("realtime.lobby.resync.duration"));
        }
        finally
        {
            host.Logs.ThrowOn = null;
            host.Identity.RaceRelease.TrySetResult();
        }
    }

    /// <summary>A zone command whose work registers a cancellation callback that throws (P5: a game handler's bug).</summary>
    private sealed class ThrowingOnCancelHandler : IZoneCommandHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            _ = cancellationToken.Register(static () => throw new InvalidOperationException("a cancellation callback that throws"));
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    [Fact]
    public async Task A_drain_participant_left_past_its_share_is_still_heard_when_it_fails()
    {
        // Review P4.6 round 6 (A6-2): abandoned at its share and never observed, a refund that threw after it left no trace.
        var late = new LateFailingParticipant();
        await using var host = new FakeHost(participants: [late]);
        using var socket = await host.ConnectAsync();
        await LogInAndDrainAsync(socket);
        try
        {
            var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
            await AdvanceInStepsAsync(host.Clock, SocketDrain.ParticipantsShare + TimeSpan.FromSeconds(1));
            await host.Logs.WaitForAsync("Drain participant LateFailingParticipant ran out of the participants' share of the stop; the drain goes on");

            late.Release.SetResult();

            await host.Logs.WaitForAsync(
                "Drain participant LateFailingParticipant failed after its share of the stop: what it was settling may be left unsettled");
            await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12));
            await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }
        finally
        {
            late.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task Pushes_queued_behind_the_first_refused_one_are_counted_dropped_when_the_session_ends()
    {
        // Review P4.6 round 5 (A5-3): the work loop ends at its first close; the pushes queued behind it were never sent, and
        // counted nowhere.
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var lobby = await host.ConnectAsync();
        await LogInAndDrainAsync(lobby);
        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, lobby, TimeSpan.FromSeconds(12)));
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1));
        await MetricsUntilAsync(host, 0, m => m.Total("realtime.pushes|balance dropped") >= 1);

        // Queued behind it: the work loop has ended, and the client never answers the close — cut off after the grace.
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));
        await host.Bus.DeliverAsync(Balances(gold: 800, goldSeq: 4, safe: 300, safeSeq: 1));

        var metrics = await MetricsUntilAsync(host, 0, m => m.Total("realtime.pushes|ticker dropped") >= 1 && m.Total("realtime.pushes|balance dropped") >= 2);
        Assert.Equal(2, metrics.Total("realtime.pushes|balance dropped"));
        Assert.Equal(1, metrics.Total("realtime.pushes|ticker dropped"));
        Assert.Equal(0, metrics.Total("realtime.pushes|balance sent") + metrics.Total("realtime.pushes|ticker sent"));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_host_whose_table_refuses_a_declaration_does_not_start()
    {
        // Review P4.6 round 5 (A5-2): the table was built at the first socket — the host started, reported healthy, and
        // answered every opening with 500.
        var bets = new RequestBudget("bets", 10, TimeSpan.FromSeconds(1));
        await using var host = new FakeHost(commands: () => new ZoneCommands(
            [new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, bets, RequiresLogin: true, new EchoCommand())]));

        var error = Assert.ThrowsAny<Exception>(() => host.Server);

        Assert.Contains("is Ordered and has a budget", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("balance")]
    [InlineData("ticker")]
    public async Task A_push_behind_a_close_already_decided_is_counted_dropped_not_sent(string kind)
    {
        // Review P4.6 round 4 (A4-2): counted sent before the send queue was asked — a push behind a close already decided (a
        // drain of every lobby, an eviction, a client too slow) was refused there, and counted sent anyway.
        await using var host = new FakeHost(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" });
        using var lobby = await host.ConnectAsync();
        await LogInAndDrainAsync(lobby);
        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);
        // Its moment came: the close frame is out, the client has not answered it, and the session still runs.
        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, lobby, TimeSpan.FromSeconds(12)));

        await host.Bus.DeliverAsync(kind == "balance" ? Balances(gold: 700, goldSeq: 3, safe: 300, safeSeq: 1) : new LobbyTickerChanged(["Chào mừng"]));

        var metrics = await MetricsUntilAsync(host, 0, m => m.Total($"realtime.pushes|{kind} dropped") >= 1);
        Assert.Equal(1, metrics.Total($"realtime.pushes|{kind} dropped"));
        Assert.Equal(0, metrics.Total($"realtime.pushes|{kind} sent"));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task The_host_drains_when_it_stops_with_its_services_stopping_together_and_75_s_to_end()
    {
        await using var host = new FakeHost();

        Assert.Contains(host.Services.GetServices<IHostedService>(), service => service is SocketDrain);
        var options = host.Services.GetRequiredService<IOptions<HostOptions>>().Value;
        // Kestrel stops listening at the start of the drain, not once the other services have stopped (§4.7.1 step 1) ...
        Assert.True(options.ServicesStopConcurrently);
        // ... and the connections have 75 s to end: below Compose's stop_grace_period of 90 s, past which Docker kills.
        Assert.Equal(TimeSpan.FromSeconds(75), options.ShutdownTimeout);
    }

    // Seconds from one attempt to the next: 5 s each, plus pauses of 0.5, 1, 2, 4 and 8 s.
    private static readonly double[] ExpectedAttemptIntervals = [5.5, 6.0, 7.0, 9.0, 13.0];

    // Seconds from one attempt to the next when each fails at once: the pauses alone, 8 s from the fifth on.
    private static readonly double[] ExpectedPauses = [0.5, 1.0, 2.0, 4.0, 8.0, 8.0];

    // The same pauses times 0.5, 1.4, 0.5, 1.4, 0.5 and 1.4.
    private static readonly double[] JitteredPauses = [0.25, 1.4, 1.0, 5.6, 4.0, 11.2];

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonArray Ping(long id) => Frame(7, "Simms", id, 0);

    /// <summary>Opens a socket, trying again while the host still refuses it (a place freed only once the server sees the end).</summary>
    private static async Task<WebSocket> ConnectWithinAsync(FakeHost host, TimeSpan patience)
    {
        var deadline = DateTime.UtcNow + patience;
        while (true)
        {
            try
            {
                return await host.ConnectAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50, Ct);
            }
        }
    }

    private static JsonArray RefreshMoney() => Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 310 });

    /// <summary>GET_TABLES as an open table list asks it (GamePlayManager.ts:513-523).</summary>
    private static JsonArray TableList() => Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 300, ["gid"] = 1, ["aid"] = 1 });

    /// <summary>QUICK_PLAY as the client sends it (GamePlayManager.ts:175-187).</summary>
    private static JsonArray QuickPlay() => Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 307, ["gid"] = 1, ["aid"] = 1 });

    /// <summary>
    /// A zone request no game host serves, so dropped once eight wait (docs/THIET-KE-P4.md §4.2) — as the table list's poll
    /// was until P4.4 answered it. 309 never will be: no path of the client sends it (C15).
    /// </summary>
    private static JsonArray UnservedRequest() => Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 309 });

    private const string RefreshReply = """[5,{"cmd":310,"As":{"gold":1000,"safe":0}}]""";

    private const string TableListReply = """[5,{"cmd":300,"rs":[]}]""";

    private static JsonArray LogIn(string zone, string signature) =>
        Frame(1, zone, "", "", new JsonObject { ["info"] = """{"username":"x"}""", ["signature"] = signature, ["pid"] = 4, ["subi"] = true });

    private static JsonArray Frame(params JsonNode?[] items)
    {
        var frame = new JsonArray();
        foreach (var item in items)
        {
            frame.Add(item);
        }

        return frame;
    }

    /// <summary>[7, "Simms", 5, "xxx…"] as JSON text of exactly <paramref name="size"/> bytes.</summary>
    private static byte[] PaddedPing(int size)
    {
        const string Head = "[7,\"Simms\",5,\"";
        const string Tail = "\"]";
        return Encoding.UTF8.GetBytes(Head + new string('x', size - Head.Length - Tail.Length) + Tail);
    }

    private static Task SendAsync(WebSocket socket, JsonArray frame) =>
        socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct);

    private static Task SendTextAsync(WebSocket socket, JsonArray frame) =>
        socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct);

    private static async Task PingAsync(WebSocket socket, long id)
    {
        await SendAsync(socket, Ping(id));
        Assert.Equal($"[6,{id}]", (await ReceiveAsync(socket)).ToJsonString());
    }

    /// <summary>
    /// "No answer" proved through the work loop: it handles frames one by one, so a reply to an earlier frame would come
    /// before the LogOut's. A ping proves nothing any more — the read loop answers it, ahead of the work loop.
    /// </summary>
    private static async Task AssertNextReplyOfTheWorkLoopIsTheSentinelAsync(WebSocket socket)
    {
        await SendAsync(socket, Frame(2, "MiniGame"));
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket)).ToJsonString());
    }

    /// <summary>Waits, in real time, for something the server does on its own threads (the clock stands still).</summary>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>
    /// Moves the clock a second at a time and reads the metrics lines that brings (one a second, in the tests that ask
    /// for them), from the <paramref name="skip"/>-th on, until <paramref name="done"/> holds of them or 10 s of REAL time
    /// passed: the server counts a frame once its send returned, a moment after the client may have read it, so a count
    /// can land in the line after the one expected. Bounded by twenty lines before, all of which could be written within a
    /// few milliseconds — before an aborted socket had the real time to end (review P4.6 round 1). Fails when
    /// <paramref name="done"/> never held: returned as they were, a caller that only waited checked nothing — the resync
    /// tests' "measured" could not fail (review P4.6 round 11).
    /// </summary>
    private static async Task<MetricsLines> MetricsUntilAsync(FakeHost host, int skip, Func<MetricsLines, bool> done)
    {
        MetricsLines Read() => new([.. host.Logs.MetricsLines().Skip(skip)]);
        var lines = Read();
        var patience = System.Diagnostics.Stopwatch.StartNew();
        while (!done(lines) && patience.Elapsed < TimeSpan.FromSeconds(10))
        {
            var written = host.Logs.MetricsLines().Count;
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => host.Logs.MetricsLines().Count > written);
            await Task.Delay(20, Ct);
            lines = Read();
        }

        Assert.True(done(lines), "the metrics lines never showed what the test waited for");
        return lines;
    }

    private static void DisposeAll(IEnumerable<WebSocket> sockets)
    {
        foreach (var socket in sockets)
        {
            socket.Abort();
            socket.Dispose();
        }
    }

    private static async Task LogInAndDrainAsync(WebSocket socket)
    {
        await SendAsync(socket, LogIn("Simms", "sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
    }

    /// <summary>A lobby LogIn in one codec — the frame type of every push to it from then on (C11) — its answer drained.</summary>
    private static async Task LogInAndDrainAsync(WebSocket socket, bool json, string signature = "sg_fake")
    {
        await SendAsync(socket, LogIn("Simms", signature), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());
        await ReceiveAsync(socket, json);
        await ReceiveAsync(socket, json);
    }

    private static Task SendAsync(WebSocket socket, JsonArray frame, bool json) => json ? SendTextAsync(socket, frame) : SendAsync(socket, frame);

    private static Task<JsonArray> ReceiveAsync(WebSocket socket, bool json) => json ? ReceiveTextAsync(socket) : ReceiveAsync(socket);

    /// <summary>A player.balance event, of player 42 unless said.</summary>
    private static PlayerBalancesChanged Balances(long gold, long goldSeq, long safe, long safeSeq, long playerId = 42) =>
        new(new PlayerBalances(playerId, gold, goldSeq, safe, safeSeq));

    /// <summary>
    /// Moves the fake clock in small steps until a message arrives (database budgets and back-offs are timers on it), and
    /// says how far it moved. Limits are generous on purpose: on a loaded machine the server registers each timer late on
    /// the moving clock, and a chain of retries then needs far more of it than the schedule says.
    /// </summary>
    private static async Task<(WebSocketMessageType Type, byte[] Bytes, TimeSpan Advanced)> AdvanceUntilReceivedAsync(
        FakeTimeProvider clock,
        WebSocket socket,
        TimeSpan limit,
        TimeSpan? stepSize = null)
    {
        var step = stepSize ?? TimeSpan.FromMilliseconds(250);
        var receive = ReceiveMessageAsync(socket, TimeSpan.FromSeconds(30));
        var advanced = TimeSpan.Zero;
        while (!receive.IsCompleted && advanced < limit)
        {
            clock.Advance(step);
            advanced += step;
            await Task.Delay(5, Ct);
        }

        var (type, bytes) = await receive;
        return (type, bytes, advanced);
    }

    /// <summary>
    /// Moves the clock on in 250 ms steps with real time between them for what each step set off: in one jump, every timer
    /// due in it fires at once, after the frames the test sends next (mutation d20 of P4.2 survived a jump).
    /// </summary>
    private static async Task AdvanceInStepsAsync(FakeTimeProvider clock, TimeSpan total)
    {
        for (var moved = TimeSpan.Zero; moved < total; moved += TimeSpan.FromMilliseconds(250))
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }
    }

    /// <summary>The close the supervisor sends on its own schedule (a poll on the fake clock): moves the clock until it comes.</summary>
    private static async Task<(WebSocketCloseStatus? Status, string? Reason)> ReceiveCloseAfterAdvancingAsync(
        FakeTimeProvider clock,
        WebSocket socket,
        TimeSpan? limit = null)
    {
        var (type, _, _) = await AdvanceUntilReceivedAsync(clock, socket, limit ?? TimeSpan.FromSeconds(10));
        Assert.Equal(WebSocketMessageType.Close, type);
        return (socket.CloseStatus, socket.CloseStatusDescription);
    }

    private static async Task<JsonArray> ReceiveAsync(WebSocket socket)
    {
        var (type, bytes) = await ReceiveMessageAsync(socket);
        Assert.True(
            type == WebSocketMessageType.Binary,
            $"Expected a binary frame, got {type} (close {socket.CloseStatus}: {socket.CloseStatusDescription}).");
        return Assert.IsType<JsonArray>(WireCodec.DecodeMessagePack(bytes));
    }

    private static async Task<JsonArray> ReceiveTextAsync(WebSocket socket)
    {
        var (type, bytes) = await ReceiveMessageAsync(socket);
        Assert.True(
            type == WebSocketMessageType.Text,
            $"Expected a text frame, got {type} (close {socket.CloseStatus}: {socket.CloseStatusDescription}).");
        return Assert.IsType<JsonArray>(WireCodec.DecodeJson(bytes));
    }

    private static async Task<(WebSocketCloseStatus? Status, string? Reason)> ReceiveCloseAsync(WebSocket socket)
    {
        var (type, _) = await ReceiveMessageAsync(socket);
        Assert.Equal(WebSocketMessageType.Close, type);
        return (socket.CloseStatus, socket.CloseStatusDescription);
    }

    private static async Task<(WebSocketMessageType Type, byte[] Bytes)> ReceiveMessageAsync(WebSocket socket, TimeSpan? patience = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience ?? TimeSpan.FromSeconds(10));
        var buffer = new byte[64 * 1024];
        var length = 0;
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
            length += result.Count;
            if (result.EndOfMessage || result.MessageType == WebSocketMessageType.Close)
            {
                return (result.MessageType, buffer[..length]);
            }
        }
    }

    private sealed class FakeHost : GameHostFactory
    {
        private readonly IReadOnlyDictionary<string, string?> _settings;
        private readonly RetryJitter _jitter;
        private readonly IReadOnlyList<IDrainParticipant> _participants;
        private readonly Func<ZoneCommands>? _commands;
        private readonly Platform.Infrastructure.Games.TaiXiu.ITaiXiuRoundStore _rounds;
        private readonly string? _portal;
        private readonly Func<TimeProvider, Task>? _arrival;

        public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

        public FakeRestrictionStore Restrictions { get; } = new();


        public FakeIdentity Identity { get; }

        /// <param name="settings">Configuration on top of the defaults, as the environment of a deployed host would set.</param>
        /// <param name="jitter">The spread of retry pauses; none by default, so the tests can pin the schedule itself.</param>
        /// <param name="commands">The zone requests served instead of the lobby's, built as the host builds its own: once, by a factory.</param>
        /// <param name="rounds">Tài Xỉu's rounds as the host reads them: none ever opened, when not given.</param>
        /// <param name="portal">The portal the host runs for (Platform:Portal), its database stamped the same; the original's when not given.</param>
        /// <param name="arrival">When every request reaches the host's pipeline, given its clock: at once, when not given.</param>
        public FakeHost(
            IReadOnlyDictionary<string, string?>? settings = null,
            RetryJitter? jitter = null,
            IReadOnlyList<IDrainParticipant>? participants = null,
            Func<ZoneCommands>? commands = null,
            Platform.Infrastructure.Games.TaiXiu.ITaiXiuRoundStore? rounds = null,
            string? portal = null,
            Func<TimeProvider, Task>? arrival = null)
        {
            _arrival = arrival;
            _settings = settings ?? new Dictionary<string, string?>();
            _jitter = jitter ?? RetryJitter.None;
            _participants = participants ?? [];
            _commands = commands;
            _rounds = rounds ?? new NoTaiXiuRounds();
            _portal = portal;
            Identity = new FakeIdentity(Clock);
            Ledger = new FakeLedger(Clock);
        }

        public FakeLedger Ledger { get; }

        /// <summary>The lobbies' bells and news marks as the host reads them after a LogIn and at a resync: none until the test sets one.</summary>
        public FakeBadges Badges { get; } = new();

        /// <summary>
        /// The host's stop drains its sockets over a window of the host's clock (SocketDrain): the clock moves while the
        /// host stops, as real time would (<see cref="GameHostFactory"/>).
        /// </summary>
        protected override FakeTimeProvider StoppingClock => Clock;

        public CapturedLogs Logs { get; } = new();

        /// <summary>The cluster bus as the game host sees it: the test delivers its events.</summary>
        public FakeBus Bus { get; } = new();

        public async Task<WebSocket> ConnectAsync(string path = "/ws/cardgame", string? forwardedFor = null, string token = "ws_fake")
        {
            var client = Server.CreateWebSocketClient();
            if (forwardedFor is not null)
            {
                client.ConfigureRequest = request => request.Headers["X-Forwarded-For"] = forwardedFor;
            }

            return await client.ConnectAsync(new Uri(Server.BaseAddress, path + "?token=" + token), Ct);
        }

        /// <summary>
        /// As the generation-B web client opens its sockets: <c>new WebSocket(url, ["jwt", handle])</c> (WSC:29-38), the URL as the
        /// profile gives it, nothing in the query.
        /// </summary>
        public async Task<WebSocket> ConnectJwtAsync(string path, string handle)
        {
            var client = Server.CreateWebSocketClient();
            client.SubProtocols.Add("jwt");
            client.SubProtocols.Add(handle);
            return await client.ConnectAsync(new Uri(Server.BaseAddress, path), Ct);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", "Host=unused.invalid;Database=unused;Username=unused");
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_portal is not null)
            {
                builder.UseSetting(Platform.Infrastructure.Hosting.Portal.ConfigurationKey, _portal);
            }

            foreach (var (key, value) in _settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(Logs);
                // Errors from everywhere (an exception escaping to the host), the session's own lines, and the admission's.
                logging.AddFilter<CapturedLogs>(null, LogLevel.Error);
                logging.AddFilter<CapturedLogs>(typeof(SocketSession).FullName, LogLevel.Debug);
                logging.AddFilter<CapturedLogs>(typeof(BalanceReader).FullName, LogLevel.Warning);
                logging.AddFilter<CapturedLogs>(typeof(RealtimeEndpoints).FullName, LogLevel.Warning);
                logging.AddFilter<CapturedLogs>(typeof(RealtimeMetricsLog).FullName, LogLevel.Information);
                logging.AddFilter<CapturedLogs>(typeof(SocketDrain).FullName, LogLevel.Information);
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<Platform.Infrastructure.Hosting.IPortalStampReader>(
                    _portal is null ? new OriginalPortalStamp() : new NamedPortalStamp(_portal));
                services.AddSingleton<IIdentityService>(Identity);
                services.AddSingleton<Platform.Infrastructure.Identity.IPlayerRestrictionStore>(Restrictions);
                services.AddSingleton<ILedgerAccounts>(Ledger);
                services.AddSingleton<Platform.Infrastructure.Lobby.ILobbyBadges>(Badges);
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(_jitter);
                services.AddSingleton<IClusterBus>(Bus);
                services.AddNoXocDia();
                services.AddSingleton(_rounds);
                services.AddSingleton<Platform.Infrastructure.Games.TaiXiu.ITaiXiuChat>(new NoTaiXiuChat());
                services.AddNoBauCua();
                foreach (var participant in _participants)
                {
                    services.AddSingleton(participant);
                }

                if (_commands is not null)
                {
                    services.AddSingleton(_ => _commands());
                }

                if (_arrival is { } arrival)
                {
                    services.AddSingleton<IStartupFilter>(new HeldArrival(() => arrival(Clock)));
                }
            });
        }

        /// <summary>Every request waits for <paramref name="arrival"/> before the host's own pipeline sees it.</summary>
        private sealed class HeldArrival(Func<Task> arrival) : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use(async (context, following) =>
                {
                    await arrival();
                    await following(context);
                });
                next(app);
            };
        }
    }

    /// <summary>The cluster bus of the game host under test: never published to by it; the test delivers the events.</summary>
    private sealed class FakeBus : IClusterBus
    {
        private readonly ConcurrentQueue<IClusterSubscriber> _subscribers = new();

        public void Publish(ClusterEvent clusterEvent) => throw new NotSupportedException("The game host tells the cluster nothing yet.");

        public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The game host tells the cluster nothing yet.");

        public IDisposable Subscribe(IClusterSubscriber handler)
        {
            _subscribers.Enqueue(handler);
            return new Unsubscribe();
        }

        /// <summary>As the bus would: to each subscriber in turn, returning once they all handled it.</summary>
        public async Task DeliverAsync(ClusterEvent clusterEvent)
        {
            foreach (var subscriber in _subscribers)
            {
                await subscriber.OnEventAsync(clusterEvent, Ct);
            }
        }

        public async Task ResyncAsync()
        {
            foreach (var subscriber in _subscribers)
            {
                await subscriber.OnResyncedAsync(Ct);
            }
        }

        private sealed class Unsubscribe : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class FakeIdentity(TimeProvider clock) : IIdentityService
    {
        private static readonly Session Player = new(PlayerId: 42, LoginId: 1, Username: "fakeuser", DisplayName: "fakeshow");
        private static readonly Session Rich = new(PlayerId: FakeLedger.UnsafePlayer, LoginId: 2, Username: "richuser", DisplayName: "richshow");
        private static readonly Session Other = new(PlayerId: 44, LoginId: 3, Username: "otheruser", DisplayName: "othershow");
        private static readonly Session Steady = new(PlayerId: FakeLedger.SlowPlayer, LoginId: 4, Username: "steadyuser", DisplayName: "steadyshow");
        private static readonly Session Stuck = new(PlayerId: FakeLedger.StuckOncePlayer, LoginId: 5, Username: "stuckuser", DisplayName: "stuckshow");
        private static readonly Session StuckLong = new(PlayerId: FakeLedger.StuckAnAttemptPlayer, LoginId: 6, Username: "stucklonguser", DisplayName: "stucklongshow");

        private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<(string Signature, DateTimeOffset At)> _callTimes = new();
        private readonly DateTimeOffset _created = clock.GetUtcNow();
        private int _handleChecks;
        private int _checks;

        public TaskCompletionSource SlowCallStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Logins the database says ended, and why: sockets presenting them are refused, the sweep finds them.</summary>
        public ConcurrentDictionary<long, LoginEnd> Ended { get; } = new();

        /// <summary>"sg_race" read its login (live or not) and now waits for this before answering.</summary>
        public TaskCompletionSource RaceRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource RaceRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The sweep's checks fail as a database refusing connections.</summary>
        public bool ChecksFail { get; set; }

        /// <summary>When set, every login check throws it: a failure other than the database being unavailable.</summary>
        public Exception? CheckFault { get; set; }

        public int Checks => Volatile.Read(ref _checks);

        /// <summary>The batches of logins whose use was recorded.</summary>
        public ConcurrentQueue<long[]> Touched { get; } = new();

        /// <summary>When set, recording the logins' use throws it: the sweep's bookkeeping failing alone.</summary>
        public Exception? TouchFault { get; set; }

        /// <summary>Lets the "sg_hold" queries go.</summary>
        public TaskCompletionSource Hold { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int HandleChecks => Volatile.Read(ref _handleChecks);

        public int Calls(string signature) => _calls.GetValueOrDefault(signature);

        public IReadOnlyList<DateTimeOffset> CallTimes(string signature) => [.. _callTimes.Where(c => c.Signature == signature).Select(c => c.At)];

        public async Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _handleChecks);
            switch (handle)
            {
                case "ws_down":
                    throw Refused();
                case "ws_broken":
                    // A migration missing: no wait makes it pass.
                    throw new PostgresException("relation \"identity.login\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);
                case "ws_slow":
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return true;
                default:
                    return handle == "ws_fake";
            }
        }

        public async Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken)
        {
            var call = _calls.AddOrUpdate(signature, 1, (_, n) => n + 1);
            _callTimes.Enqueue((signature, clock.GetUtcNow()));
            switch (signature)
            {
                case "sg_fake":
                    return Ended.ContainsKey(Player.LoginId) ? null : Player;
                case "sg_other":
                    return Ended.ContainsKey(Other.LoginId) ? null : Other;
                case "sg_race":
                {
                    // Read BEFORE the end committed: the answer stays what was read (docs/THIET-KE-P4.md §4.5.3, V17).
                    var liveWhenRead = !Ended.ContainsKey(Player.LoginId);
                    RaceRead.TrySetResult();
                    await RaceRelease.Task.WaitAsync(cancellationToken);
                    return liveWhenRead ? Player : null;
                }
                case "sg_bug":
                    throw new InvalidOperationException("Player 42 lacks a ledger account.");
                case "sg_late_refused" when clock.GetUtcNow() - _created < TimeSpan.FromSeconds(70):
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return null;
                case "sg_late_refused":
                    return null;
                case "sg_huge":
                    return Rich;
                case "sg_hold":
                    // A query the database holds until the test lets go, deaf to its cancellation: its permit of the
                    // database gate stays taken whatever the budgets say.
                    await Hold.Task;
                    return null;
                case "sg_slow":
                    // A database that never answers: only the caller's cancellation ends the wait.
                    SlowCallStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return Player;
                case "sg_flaky" when call <= 2:
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return Player;
                case "sg_flaky":
                    return Player;
                case "sg_fake_rotated":
                    // Another signature of login 1, as the login answers after loginToken (a tab return).
                    return Player;
                case "sg_each_3s":
                    // A slow database that answers: 3 s for this query, 3 s for the balances (FakeLedger.SlowPlayer).
                    await Task.Delay(TimeSpan.FromSeconds(3), clock, cancellationToken);
                    return Steady;
                case "sg_balance_stuck_once":
                    return Stuck;
                case "sg_balance_stuck_an_attempt":
                    return StuckLong;
                case "sg_late_ok" when clock.GetUtcNow() - _created < TimeSpan.FromSeconds(90):
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return Player;
                case "sg_late_ok":
                    return Player;
                case "sg_refused_twice" when call <= 2:
                case "sg_refused_forever":
                    // The database restarting: the connection is refused at once.
                    throw Refused();
                case "sg_starting_twice" when call <= 2:
                    throw new PostgresException("the database system is starting up", "FATAL", "FATAL", PostgresErrorCodes.CannotConnectNow);
                case "sg_refused_twice" or "sg_starting_twice":
                    return Player;
                case "sg_undefined_table":
                    throw new PostgresException("relation \"identity.login\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);
                case "sg_bad_password":
                    throw new PostgresException("password authentication failed for user \"platform_app\"", "FATAL", "FATAL", PostgresErrorCodes.InvalidPassword);
                default:
                    return null;
            }
        }

        private static NpgsqlException Refused() =>
            new("Failed to connect to 10.0.0.2:5432", new SocketException((int)SocketError.ConnectionRefused));

        /// <summary>
        /// Why a refused signature's login ended: "sg_ended_&lt;reason&gt;" names one (AuthenticateSocketAsync refuses those,
        /// like every signature it does not know); anything else is unknown.
        /// </summary>
        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => Task.FromResult(signature switch
        {
            "sg_fake" or "sg_race" => Ended.GetValueOrDefault(Player.LoginId, LoginEnd.None),
            "sg_other" => Ended.GetValueOrDefault(Other.LoginId, LoginEnd.None),
            "sg_ended_signed_out" => LoginEnd.SignedOut,
            "sg_ended_replayed" => LoginEnd.RefreshTokenReplayed,
            "sg_ended_replaced" => LoginEnd.Replaced,
            "sg_ended_locked" => LoginEnd.Locked,
            "sg_ended_expired" => LoginEnd.Expired,
            "sg_ended_idle" => LoginEnd.Idle,
            "sg_ended_maintenance" => LoginEnd.Maintenance,
            _ => LoginEnd.Unknown,
        });

        /// <summary>When set, every login check waits for it: a slow database.</summary>
        public TaskCompletionSource? CheckHold { get; set; }

        public async Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _checks);
            if (CheckHold is { } hold)
            {
                await hold.Task.WaitAsync(cancellationToken);
            }

            if (ChecksFail)
            {
                throw Refused();
            }

            if (CheckFault is { } fault)
            {
                throw fault;
            }

            return loginIds.Distinct().ToDictionary(id => id, id => Ended.GetValueOrDefault(id, LoginEnd.None));
        }

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken)
        {
            if (TouchFault is { } fault)
            {
                throw fault;
            }

            Touched.Enqueue([.. loginIds]);
            return Task.FromResult(loginIds.Count);
        }

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeLedger(TimeProvider clock) : ILedgerAccounts
    {
        public const long UnsafePlayer = 43;

        /// <summary>Each balance read of this player takes 3 s.</summary>
        public const long SlowPlayer = 45;

        /// <summary>The first balance read of this player never answers; the next ones do.</summary>
        public const long StuckOncePlayer = 46;

        /// <summary>
        /// The first <see cref="StatementsOfAnAttempt"/> balance reads of this player never answer; those after do: a
        /// LogIn's whole first attempt finds no answer, however many statements its ask goes in.
        /// </summary>
        public const long StuckAnAttemptPlayer = 47;

        /// <summary>
        /// The statements one ask can go in at the very most: one as it is made, one each read's budget until its own ends —
        /// and one more, begun in the very instant its budget ends. Counted, not timed: on the clock the test moves, the
        /// last of them races the ask's end.
        /// </summary>
        public static readonly int StatementsOfAnAttempt = 1 + (int)(DatabaseWork.DatabaseBudget / CoalescedRead.Budget);

        public const long BeyondJavaScript = 9_007_199_254_740_992;

        private readonly ConcurrentDictionary<long, PlayerBalances> _held = new();
        private int _stuckOnceReads;
        private int _stuckAnAttemptReads;

        /// <summary>From now on no balance read answers: a database that has stopped answering.</summary>
        public bool Unanswering { get; set; }

        /// <summary>From now on every balance read fails for good: a migration missing.</summary>
        public bool Broken { get; set; }

        /// <summary>Balance reads started so far.</summary>
        public int Reads => Volatile.Read(ref _reads);

        /// <summary>While set, every balance read waits for it, once <see cref="ReadStarted"/>: the test acts in the middle of one.</summary>
        public TaskCompletionSource? ReadGate { get; set; }

        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _reads;

        /// <summary>
        /// The balances the ledger holds for a player from now on. Until set: 1,000 coins in main after one entry (beyond what
        /// the client can hold for <see cref="UnsafePlayer"/>), the safe empty.
        /// </summary>
        public void Hold(PlayerBalances balances) => _held[balances.PlayerId] = balances;

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The game host reads both balances at once, with their positions.");

        public async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            if (Broken)
            {
                throw new PostgresException("relation \"ledger.account\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);
            }

            if (Unanswering)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            if (ReadGate is { } gate)
            {
                ReadStarted.TrySetResult();
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (playerIds.Contains(SlowPlayer))
            {
                await Task.Delay(TimeSpan.FromSeconds(3), clock, cancellationToken);
            }

            if (playerIds.Contains(StuckOncePlayer) && Interlocked.Increment(ref _stuckOnceReads) == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            if (playerIds.Contains(StuckAnAttemptPlayer) && Interlocked.Increment(ref _stuckAnAttemptReads) <= StatementsOfAnAttempt)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            // In player order, as the real read returns them.
            return [.. playerIds.Order().Select(BalancesOf)];
        }

        private PlayerBalances BalancesOf(long playerId) =>
            _held.TryGetValue(playerId, out var held)
                ? held
                : new PlayerBalances(playerId, playerId == UnsafePlayer ? BeyondJavaScript : 1_000, GoldSeq: 1, Safe: 0, SafeSeq: 0);

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The game host never reads by transaction.");

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The socket session's log lines, for what a test cannot see from the client side.</summary>
    private sealed class CapturedLogs : ILoggerProvider
    {
        private const string MetricsPrefix = "Realtime metrics ";

        private readonly ConcurrentQueue<(LogLevel Level, string Text)> _lines = new();

        /// <summary>A line with this text throws from the logger instead of being written: the fault no path expects.</summary>
        public string? ThrowOn { get; set; }

        public int Count(string message) => _lines.Count(line => line.Text == message);

        public IReadOnlyList<string> AtLevel(LogLevel level) => [.. _lines.Where(l => l.Level == level).Select(l => l.Text)];

        /// <summary>The metrics lines (RealtimeMetricsLog) written so far, their JSON parsed.</summary>
        public IReadOnlyList<JsonObject> MetricsLines() =>
            [.. _lines
                .Where(l => l.Text.StartsWith(MetricsPrefix, StringComparison.Ordinal))
                .Select(l => Assert.IsType<JsonObject>(JsonNode.Parse(l.Text[MetricsPrefix.Length..])))];

        /// <summary>Error lines, the session's own deliberate ones aside.</summary>
        public IReadOnlyList<string> Errors() =>
            [.. _lines.Where(l => l.Level >= LogLevel.Error && !l.Text.StartsWith("Socket closed", StringComparison.Ordinal)).Select(l => l.Text)];

        public async Task WaitForAsync(string message)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (Count(message) == 0)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturedLogs owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = formatter(state, exception);
                if (text == owner.ThrowOn)
                {
                    throw new InvalidOperationException("The logger failed.");
                }

                owner._lines.Enqueue((logLevel, text));
            }
        }
    }

    /// <summary>Metrics lines as an operator reads them.</summary>
    private sealed class MetricsLines(IReadOnlyList<JsonObject> lines)
    {
        /// <summary>A counter over all the lines: each counts its own interval.</summary>
        public long Total(string key) => lines.Sum(line => line["counts"]?[key]?.GetValue<long>() ?? 0);

        /// <summary>An up-down counter as the last line has it.</summary>
        public long Now(string key) => lines.Count == 0 ? 0 : lines[^1]["counts"]?[key]?.GetValue<long>() ?? 0;

        /// <summary>The samples of a duration over all the lines.</summary>
        public long Samples(string key) => lines.Sum(line => line["timings"]?[key]?["count"]?.GetValue<long>() ?? 0);

        /// <summary>The median of a duration in the one line that has samples of it, in ms.</summary>
        public double Median(string key) => lines.Single(line => (line["timings"]?[key]?["count"]?.GetValue<long>() ?? 0) > 0)["timings"]![key]!["p50"]!.GetValue<double>();

        /// <summary>The longest of a duration over all the lines, in ms.</summary>
        public double Longest(string key) => lines.Max(line => line["timings"]?[key]?["max"]?.GetValue<double>() ?? 0);

        /// <summary>The samples of a size (a queue's depth) over all the lines.</summary>
        public long Sizes(string key) => lines.Sum(line => line["sizes"]?[key]?["count"]?.GetValue<long>() ?? 0);

        /// <summary>The largest size any line saw.</summary>
        public long LargestSize(string key) => lines.Max(line => line["sizes"]?[key]?["max"]?.GetValue<long>() ?? 0);
    }
}
