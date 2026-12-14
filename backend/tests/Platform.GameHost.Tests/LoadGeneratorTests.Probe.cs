using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Platform.LoadGen;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Tài Xỉu probe (probe-taixiu) on real sockets, against the misbehaving server scripted as a round's frames: the client's
/// logins, the subscription and the balance refresh, the bets it sends — on the side the room shows heavier, its offset
/// before the close — and what it reads of their answers and of their rounds' ends, in both codecs; a bet above the balance
/// never sent; a refused login and a socket closed mid-run ending the run failed, with what it saw. And its password sign-in
/// against a stub of /id. The model alone: TaiXiuProbeTests.
/// </summary>
public sealed partial class LoadGeneratorTests
{
    private static readonly ProbePlayer ProbeFake = new("e2e000000001", "ws_" + new string('C', 22), "sg_" + new string('D', 43));

    /// <summary>One point a second before the close, as quick as a round of the misbehaving server (2 s of bets).</summary>
    private static readonly TaiXiuProbeOptions QuickProbe = new()
    {
        Points = [new ProbePoint(TimeSpan.FromSeconds(1), 2_000)],
        RoundsPerPoint = 1,
        // Below the gateway's frame budget, as Quick's.
        PingInterval = TimeSpan.FromMilliseconds(150),
        PongPatience = TimeSpan.FromSeconds(3),
        LoginPatience = TimeSpan.FromSeconds(10),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_probe_logs_in_as_the_client_and_bets_once_a_round_on_the_heavier_side_and_reads_each_refund(bool json)
    {
        var bets = new ConcurrentQueue<JsonObject>();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
        {
            switch (body["cmd"]!.GetValue<long>())
            {
                case TaiXiuClassicWire.Subscribe:
                    // Round 7 takes bets 1.5 s more, of 2 s; the room shows Xỉu heavier.
                    return [ProbeSnapshot(7, remaining: 1_500, tai: 300, xiu: 900)];
                case TaiXiuClassicWire.Bet:
                    bets.Enqueue(body);
                    var sid = body["sid"]!.GetValue<long>();
                    var amount = body["b"]!.GetValue<long>();
                    // Taken; the round closes with a quarter of the bet refunded; the next opens, Tài heavier in it.
                    return
                    [
                        TaiXiuClassicFrames.BetAccepted((int)body["eid"]!.GetValue<long>(), amount, amount, 1),
                        TaiXiuClassicFrames.SettlementForBettor(returned: amount / 4, refund: amount / 4, stake: amount, matched: 3 * amount / 4),
                        TaiXiuClassicFrames.Result(1, 2, 3),
                        TaiXiuClassicFrames.NewRound(sid + 1),
                        TaiXiuClassicFrames.Totals(new(800, 2), new(200, 1)),
                    ];
                default:
                    return [];
            }
        });

        var report = await new TaiXiuProbe(QuickProbe with { RoundsPerPoint = 2, Json = json }, ConnectorTo(server.Server), TimeProvider.System, TextWriter.Null)
            .RunAsync(ProbeFake, "test", Ct);

        Assert.True(report.Completed, report.Failure);
        Assert.Null(report.Failure);
        Assert.Equal((false, 0, 0L), (report.CutShort, report.StrayAnswers, report.UndecodedFrames));
        Assert.Equal(2, report.Bets.Count);
        Assert.Equal((7L, ProbeSide.Xiu, 300L, 900L), (report.Bets[0].Sid, report.Bets[0].Side, report.Bets[0].TaiTotal, report.Bets[0].XiuTotal));
        Assert.Equal((8L, ProbeSide.Tai, 800L, 200L), (report.Bets[1].Sid, report.Bets[1].Side, report.Bets[1].TaiTotal, report.Bets[1].XiuTotal));
        Assert.All(report.Bets, bet =>
        {
            Assert.Equal((ProbeAnswer.Taken, ProbeEnd.Settled), (bet.Answer, bet.End!.Value));
            Assert.Equal((500L, 2_000L, 0.75), (bet.Refund!.Value, bet.Stake!.Value, bet.Matched!.Value));
            // The balance the lobby was told: cmd 100, then every cmd 310.
            Assert.Equal(MisbehavingServer.Gold, bet.Balance);
            // A second before the close by the client's count — later only by this machine's timers.
            Assert.InRange(bet.BeforeCloseMs, 600, 1_000);
            Assert.True(bet.AnsweredBeforeCloseMs > 0, $"answered {bet.AnsweredBeforeCloseMs} ms before the close");
        });

        // What reached the server: the client's bet, on the side the room showed heavier, in the round it showed.
        Assert.Equal([(7L, (long)TaiXiuClassicWire.Xiu), (8L, TaiXiuClassicWire.Tai)], bets.Select(b => (b["sid"]!.GetValue<long>(), b["eid"]!.GetValue<long>())));
        Assert.All(bets, b => Assert.Equal((2_000L, TaiXiuClassicWire.Asset), (b["b"]!.GetValue<long>(), b["aid"]!.GetValue<long>())));
        var point = Assert.Single(report.Points);
        Assert.Equal((2, 2, 2, 0, 0, 0, 0), (point.Planned, point.Placed, point.Count, point.Refused, point.Voided, point.Insufficient, point.Unknown));
        Assert.Equal((0.75, 0.75, 0.75), (point.MeanMatched!.Value, point.MinMatched!.Value, point.MaxMatched!.Value));
        Assert.Equal(2_000, report.Settings.BettingMs);
        // The balance asked for at each round, as the client asks.
        Assert.True(server.Refreshes >= 2, $"{server.Refreshes} balance refreshes in two rounds");
    }

    [Fact]
    public async Task A_bet_above_the_balance_the_lobby_was_told_last_never_reaches_the_server()
    {
        var bets = 0;
        // The lobby's login is told 5,000; the balance it asks for at the round, 1,000.
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() switch
            {
                TaiXiuClassicWire.Subscribe => [ProbeSnapshot(7, remaining: 1_500, tai: 300, xiu: 900)],
                TaiXiuClassicWire.Bet => Bet(),
                _ => [],
            },
            refreshBalances: () => new JsonObject { ["gold"] = 1_000, ["safe"] = 0 });

        IEnumerable<JsonArray> Bet()
        {
            Interlocked.Increment(ref bets);
            return [];
        }

        var report = await new TaiXiuProbe(QuickProbe, ConnectorTo(server.Server), TimeProvider.System, TextWriter.Null).RunAsync(ProbeFake, "test", Ct);

        Assert.True(report.Completed, report.Failure);
        Assert.True(server.Refreshes >= 1, "the balance was never asked for");
        var bet = Assert.Single(report.Bets);
        Assert.Equal((ProbeAnswer.Insufficient, 2_000L, 1_000L, 7L), (bet.Answer, bet.Amount, bet.Balance, bet.Sid));
        Assert.Null(bet.End);
        Assert.Equal(0, Volatile.Read(ref bets));
        var point = Assert.Single(report.Points);
        Assert.Equal((0, 1, 0), (point.Placed, point.Insufficient, point.Count));
    }

    [Fact]
    public async Task A_refused_login_fails_the_probe_and_its_report_says_why()
    {
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, refuseLogins: true);

        var report = await new TaiXiuProbe(QuickProbe, ConnectorTo(server.Server), TimeProvider.System, TextWriter.Null).RunAsync(ProbeFake, "test", Ct);

        Assert.False(report.Completed);
        Assert.Equal("lobby: login.refused: refused", report.Failure);
        Assert.Empty(report.Bets);
        Assert.Equal(0, Assert.Single(report.Points).Placed);
    }

    [Fact]
    public async Task A_socket_the_server_closes_mid_run_fails_the_probe_and_its_report_keeps_the_bets_so_far()
    {
        // The bet is taken, and the minigame socket closed (1012) right behind its answer: its round never ends. Told by the
        // bet, not by a clock — a socket closed a second after its opening beat a bet slowed down on a loaded machine.
        using var close = new CancellationTokenSource();
        await using var server = await MisbehavingServer.StartAsync(answerPings: true, closeAfter: null, closeOnly: "minigame", closeOn: close, taiXiu: (_, body) =>
            body["cmd"]!.GetValue<long>() switch
            {
                TaiXiuClassicWire.Subscribe => [ProbeSnapshot(7, remaining: 1_500, tai: 300, xiu: 900)],
                TaiXiuClassicWire.Bet => TakenThenClosed(),
                _ => [],
            });

        IEnumerable<JsonArray> TakenThenClosed()
        {
            // A frame's answers are sent before the server reads the next frame, where it sees the close.
            close.Cancel();
            return [TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Xiu, 2_000, 2_000, 1)];
        }

        var report = await new TaiXiuProbe(QuickProbe, ConnectorTo(server.Server), TimeProvider.System, TextWriter.Null).RunAsync(ProbeFake, "test", Ct);

        Assert.False(report.Completed);
        Assert.Equal("minigame: closed:1012", report.Failure);
        var bet = Assert.Single(report.Bets);
        Assert.Equal((ProbeAnswer.Taken, (ProbeEnd?)null), (bet.Answer, bet.End));
        Assert.Equal(1, Assert.Single(report.Points).Unknown);
    }

    [Fact]
    public async Task A_password_sign_in_posts_the_clients_login_to_id_and_reads_the_credentials_of_the_sockets()
    {
        var posted = new ConcurrentQueue<(string? ContentType, JsonObject Body)>();
        await using var app = await IdStubAsync(async http =>
        {
            var body = (JsonObject)(await JsonNode.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted))!;
            posted.Enqueue((http.Request.ContentType, body));
            // HTTP 200 whatever happened (docs/HOP-DONG-DANG-NHAP.md §1): the body's status says.
            return body["password"]!.GetValue<string>() == "secret123"
                ? new JsonObject
                {
                    ["status"] = 0,
                    ["data"] = new JsonObject
                    {
                        ["signature"] = "sg_live",
                        ["accessToken"] = "at_live",
                        ["refreshToken"] = "rt_live",
                        ["wsToken"] = "ws_live",
                        ["info"] = new JsonObject { ["username"] = "e2e000000001", ["displayName"] = "probe000001" },
                    },
                }
                : new JsonObject { ["status"] = 1, ["data"] = new JsonObject { ["message"] = "wrong password" } };
        });
        var server = app.GetTestServer();
        using var client = server.CreateClient();

        var player = await PasswordSignIn.SignInAsync(client, server.BaseAddress, "e2e000000001", "secret123", Ct);

        Assert.Equal(("e2e000000001", "ws_live", "sg_live"), (player.Username, player.WsToken, player.Signature));
        Assert.True(posted.TryDequeue(out var login));
        Assert.StartsWith("application/json", login.ContentType, StringComparison.Ordinal);
        Assert.Equal(
            ("login", "e2e000000001", "secret123", "loadgen-probe", 4L),
            (login.Body["command"]!.GetValue<string>(), login.Body["username"]!.GetValue<string>(), login.Body["password"]!.GetValue<string>(),
                login.Body["deviceId"]!.GetValue<string>(), login.Body["platformId"]!.GetValue<long>()));
        // The record never prints a credential.
        Assert.DoesNotContain("sg_live", player.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ws_live", player.ToString(), StringComparison.Ordinal);

        var refused = await Assert.ThrowsAsync<SignInFailedException>(() => PasswordSignIn.SignInAsync(client, server.BaseAddress, "e2e000000001", "wrong1", Ct));
        Assert.Equal("status 1: wrong password", refused.Message);
    }

    /// <summary>A 1005 of <paramref name="sid"/> taking bets, <paramref name="remaining"/> ms left of 2 s, with the totals told.</summary>
    private static JsonArray ProbeSnapshot(long sid, long remaining, long tai, long xiu) =>
        TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(
            sid, TaiXiuPhase.Betting, remaining, BettingMilliseconds: 2_000, PayingMilliseconds: 7_000, [], new(tai, 1), new(xiu, 1), Own: null, Chat: []));

    /// <summary>A server of <c>POST /id</c> alone, answering with what <paramref name="reply"/> makes of each request.</summary>
    private static async Task<WebApplication> IdStubAsync(Func<HttpContext, Task<JsonObject>> reply)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        app.MapPost("/id", async (HttpContext http) =>
        {
            var answer = await reply(http);
            http.Response.ContentType = "application/json; charset=utf-8";
            await http.Response.WriteAsync(answer.ToJsonString(), http.RequestAborted);
        });
        await app.StartAsync();
        return app;
    }
}
