using System.Globalization;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sunwin's 313 page, every route of it, byte for byte (docs/cong/THIET-KE-VOLTA-DOI-B.md §8.1 question 1: the generation-B wire must leave
/// Sunwin's as it is). One match from the maintenance before its feed to the ranking after its settlement: each REST answer's status, content
/// type, <c>Location</c> and body, each socket frame the page reads, written into one transcript and compared with the one Sunwin's host gave
/// before the generation-B wire came (step V1). What a run cannot repeat — the player's id, the match's moments, the round, the ticket — stands
/// as a mark in the expected text, filled from what the run made; everything else is the bytes.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The stake the desk below answers "its fate unknown" to (<see cref="UnsureOfOneStake"/>).</summary>
    private const long UnsureStake = 7_777;

    /// <summary>The request id of that answer: its ticket is the round's and this.</summary>
    private static readonly Guid UnsureRequest = Guid.Parse("00000000-0000-0000-0000-000000007777");

    [Fact]
    public async Task Sunwins_volta_page_is_answered_on_every_route_byte_for_byte_as_before_the_generation_b_wire()
    {
        await using var host = await HostAsync(services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<LiveBetDesk>();
            services.AddSingleton<ILiveBetDesk>(provider => new UnsureOfOneStake(provider.GetRequiredService<LiveBetDesk>()));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Volta, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("voltawire1", "voltawireshow1");
        var ticket = await TicketOfAsync(host, player);
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();
        using var anonymous = host.Server.CreateClient();
        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", ticket);
        var said = new VoltaTranscript();

        // Before its feed: the game is in maintenance; a ticket that stands for nobody, or none, is refused everywhere.
        await said.GetAsync(anonymous, "/volta/setting?agentId=32");
        await said.GetAsync(anonymous, "/volta/user/getUserByToken?token=junk");
        await said.GetAsync(anonymous, "/volta/user/getBalanceUser");
        await said.GetAsync(anonymous, "/volta/volta/statistics/player?eventId=1");
        await said.GetAsync(anonymous, "/volta/volta/bet/groupReporting?check-total=true&index=0&size=50");
        await said.PostAsync(anonymous, "/volta/volta/place-bet", new { selectionId = "1a", stake = 1000 });
        await said.GetAsync(anonymous, "/volta/bet/getStatusByTicketId?ticketId=1-00000000000000000000000000000001");
        var refused = await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, "/ws/volta?token=junk"), Ct));
        said.Line("WS /ws/volta?token=junk → " + refused.Message);

        // The feed's writes (the worker's): its frame, the match, the mirror's round closing at the match's start — 20 s from now.
        var store = new VoltaMatchStore(host.Db.App);
        var mirror = new LiveRoundStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '20 seconds')"), TimeSpan.Zero);
        const long match = 9_000_000_000_313_777;
        await store.RecordFrameAsync(Volta, "https://player.example", Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, null, "https://logo.example/h.png",
            "https://logo.example/a.png", null, "6ad3c6baccc2cd9c4bdf6206cd7c918c", null, null)!, Ct);
        await mirror.OpenAsync(Volta, match, DateTimeOffset.UtcNow, start, null, false, "Portugal – England", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });
        var round = desk.TableOf(Volta)!.Table.Round!;
        await EventuallyAsync(async () => (await http.GetStringAsync("/volta/volta", Ct)).Contains(match.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        await EventuallyAsync(async () => (await anonymous.GetAsync("/volta/setting?agentId=32", Ct)).IsSuccessStatusCode);

        // The open match: what the page reads before it bets.
        await said.GetAsync(http, "/volta/setting?agentId=32");
        await said.GetAsync(http, "/volta/sbconfig");
        await said.GetAsync(http, "/volta/user/getUserByToken");
        await said.GetAsync(http, "/volta/user/getBalanceUser");
        await said.GetAsync(http, "/volta/volta?agentId=32&days=1&isLive=true");
        await said.GetAsync(http, "/volta/volta/statistics");
        await said.GetAsync(http, $"/volta/volta/statistics/2008/{match}");
        await said.GetAsync(http, $"/volta/volta/statistics/player?eventId={match}");
        await said.GetAsync(http, "/volta/volta/history?fromDate=x&timezoneOffset=-420&matchType=4&size=20");
        await said.GetAsync(http, "/volta/volta/bet/groupReporting?check-total=true&index=0&size=50&status=Settled&status=Active");
        await said.GetAsync(http, $"/volta/streaming/get-live-link/{match}/?brand=sun");
        await said.GetAsync(http, "/volta/ranking?size=10");
        await said.GetAsync(anonymous, "/volta/player/?link=x&sound=on&skip=3");

        // Its bets: taken; refused (the other side, another match, nothing, a stake written as text); its fate unknown (the desk unsure).
        var taken = JsonDocument.Parse(await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match}a", 50_000)));
        var takenTicket = taken.RootElement.GetProperty("ticketId").GetString()!;
        Assert.Matches(new Regex($"^{round.Id}-[0-9a-f]{{32}}$"), takenTicket);
        await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match}h", 1_000));
        await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match + 1}a", 1_000));
        await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match}a", 0));
        await said.PostAsync(http, "/volta/volta/place-bet", new { displayOdds = "1.98", selectionId = $"{match}a", stake = "1000" });
        await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match}a", UnsureStake));
        await said.GetAsync(http, $"/volta/bet/getStatusByTicketId?ticketId={takenTicket}");
        await said.GetAsync(http, $"/volta/bet/getStatusByTicketId?ticketId={round.Id}-{UnsureRequest:N}");
        await said.GetAsync(http, "/volta/bet/getStatusByTicketId?ticketId=not-a-ticket");
        await said.GetAsync(http, $"/volta/volta/statistics/player?eventId={match}");
        await said.GetAsync(http, "/volta/user/getBalanceUser");

        // The match socket: the match with our money on Away; a ping answered, ping_0 not (the page's first: it is answered from ping_1).
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={ticket}"), Ct);
        said.Line("WS ← " + await ReceiveVoltaCurrentAsync(page, shown => shown.GetProperty("24").GetProperty("1").GetInt64() == 50_000));
        await page.SendAsync(Encoding.UTF8.GetBytes("ping_0"), WebSocketMessageType.Text, true, Ct);
        await page.SendAsync(Encoding.UTF8.GetBytes("ping_1"), WebSocketMessageType.Text, true, Ct);
        said.Line("WS ← " + await ReceiveVoltaRawAsync(page, text => text.StartsWith("{\"pong\"", StringComparison.Ordinal)));

        // The match starts: the round closes, a bet now is refused; the feed writes the result, the finish and the code; the core settles.
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Closed, SessionId: match }, seconds: 30);
        await said.PostAsync(http, "/volta/volta/place-bet", Bet($"{match}a", 1_000));
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, start.AddSeconds(40), null, null,
            "https://clip.example/1.m3u8", null, "Iq_{0,1}_zq", null)!, Ct);
        await mirror.SettleAsync(Volta, match, "Portugal\tEngland\t0\t1", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Settled, SessionId: match }, seconds: 30);

        // The page told the result once the match has started and the board has read its finish: the frame those two moments make, whatever
        // the order they came in.
        await EventuallyAsync(() => DateTimeOffset.UtcNow > start.AddSeconds(2), seconds: 30);
        said.Line("WS ← " + await ReceiveVoltaCurrentAsync(page, shown =>
            shown.TryGetProperty("25", out _) && shown.GetProperty("1").GetBoolean()
            && shown.GetProperty("28").GetString() == VoltaClassicFrames.Iso(start.AddSeconds(40))));
        await EventuallyAsync(async () => (await http.GetStringAsync($"/volta/streaming/get-live-link/{match}/?brand=sun", Ct)).Contains("clip", StringComparison.Ordinal));

        // After it: what every view says.
        await said.GetAsync(http, "/volta/user/getBalanceUser");
        await said.GetAsync(http, "/volta/volta/statistics");
        await said.GetAsync(http, $"/volta/volta/statistics/2008/{match}");
        await said.GetAsync(http, "/volta/volta/history?fromDate=x&timezoneOffset=-420&matchType=4&size=20");
        await said.GetAsync(http, "/volta/volta/bet/groupReporting?check-total=true&index=0&size=50&status=Settled&status=Active");
        await said.GetAsync(http, $"/volta/streaming/get-live-link/{match}/?brand=sun");
        await said.GetAsync(http, "/volta/ranking?size=10");

        var firstBet = await host.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.live_bet_player WHERE player_id = {player.PlayerId}");
        var vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var expected = SunwinVoltaGolden
            .Replace("<player>", player.PlayerId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("<round>", round.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("<ticket>", takenTicket, StringComparison.Ordinal)
            .Replace("<shown>", VoltaClassicFrames.Iso(round.ClosesAt - VoltaSocket.Every + VoltaClassicRoutes.ClientLock), StringComparison.Ordinal)
            .Replace("<start>", VoltaClassicFrames.Iso(start), StringComparison.Ordinal)
            .Replace("<finish>", VoltaClassicFrames.Iso(start.AddSeconds(40)), StringComparison.Ordinal)
            .Replace("<firstBet>", TimeZoneInfo.ConvertTime(new DateTimeOffset(firstBet, TimeSpan.Zero), vietnam).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .ReplaceLineEndings("\n")
            .Split('\n');
        var told = said.Lines;
        for (var i = 0; i < Math.Max(expected.Length, told.Count); i++)
        {
            Assert.True(
                i < expected.Length && i < told.Count && expected[i] == told[i],
                $"Line {i + 1}:\nexpected {(i < expected.Length ? expected[i] : "(none)")}\nactual   {(i < told.Count ? told[i] : "(none)")}");
        }
    }

    /// <summary>
    /// What Sunwin's host told its 313 page before the generation-B wire (step V1), as <see cref="VoltaTranscript"/> writes it: a JSON string's
    /// <c>\u0022</c> stands as <c>\q</c> (an escape no JSON has, so the marks cannot meet a real body).
    /// </summary>
    private const string SunwinVoltaGolden = """
        GET /volta/setting?agentId=32 → 503 application/json {"errorCode":418}
        GET /volta/user/getUserByToken?token=junk → 401
        GET /volta/user/getBalanceUser → 401
        GET /volta/volta/statistics/player?eventId=1 → 401
        GET /volta/volta/bet/groupReporting?check-total=true&index=0&size=50 → 401
        POST /volta/volta/place-bet {"selectionId":"1a","stake":1000} → 401
        GET /volta/bet/getStatusByTicketId?ticketId=1-00000000000000000000000000000001 → 401
        WS /ws/volta?token=junk → Incomplete handshake, status code: 401
        GET /volta/setting?agentId=32 → 200 application/json {"domains":{"expose":"https://localhost/volta","betting":"https://localhost/volta","socket":"wss://localhost/ws/volta","urlVideoJS":"https://localhost/volta/player","urlVirtualVideoJS":"https://localhost/volta/player","oAuth":""},"updateBalance":{"timeRefeshBalance":5,"refeshWithAPI":true}}
        GET /volta/sbconfig → 200 application/json {"team":{},"league":{},"volta":{}}
        GET /volta/user/getUserByToken → 200 application/json {"uid":"<player>","displayName":"voltawireshow1","cust_login":"voltawireshow1","cust_id":"<player>","balance":10000000,"currency":"VND","status":"Active"}
        GET /volta/user/getBalanceUser → 200 application/json {"uid":"<player>","displayName":"voltawireshow1","cust_login":"voltawireshow1","cust_id":"<player>","balance":10000000,"currency":"VND","status":"Active"}
        GET /volta/volta?agentId=32&days=1&isLive=true → 200 application/json [{"0":2008,"1":"Volta League","2":[{"0":"<shown>","1":false,"2":"Portugal","3":"England","7":{"16":["1.98*9000000000313777h 1.98*9000000000313777a"]},"8":9000000000313777,"19":"https://logo.example/h.png","20":"https://logo.example/a.png","24":{"0":0,"1":0,"2":0,"3":0}}]}]
        GET /volta/volta/statistics → 200 application/json "[[],0,0,0,0]"
        GET /volta/volta/statistics/2008/9000000000313777 → 200 application/json "{\qh\q:\q6ad3c6baccc2cd9c4bdf6206cd7c918c\q,\qr\q:\q\q,\qm\q:{\q0\q:[],\q1\q:[],\q2\q:0,\q3\q:0,\q4\q:0,\q5\q:0,\q6\q:\qPortugal\q,\q7\q:\qEngland\q},\q1\q:\qhttps://logo.example/h.png\q,\q2\q:\qhttps://logo.example/a.png\q}"
        GET /volta/volta/statistics/player?eventId=9000000000313777 → 200 application/json "[null,9000000000313777,null,0,0]"
        GET /volta/volta/history?fromDate=x&timezoneOffset=-420&matchType=4&size=20 → 200 application/json "{\q1\q:[]}"
        GET /volta/volta/bet/groupReporting?check-total=true&index=0&size=50&status=Settled&status=Active → 200 application/json {"1":[]}
        GET /volta/streaming/get-live-link/9000000000313777/?brand=sun → 200 application/json {"h5Link":"","type":4}
        GET /volta/ranking?size=10 → 200 application/json {"message":"Success","data":[]}
        GET /volta/player/?link=x&sound=on&skip=3 → 302 Location https://player.example/?link=x&sound=on&skip=3
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777a","stake":50000,"winnings":99000} → 200 application/json {"ticketId":"<ticket>","status":"Active","selections":[{"stake":50000,"winnings":99000}]}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777h","stake":1000,"winnings":1980} → 200 application/json {}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313778a","stake":1000,"winnings":1980} → 200 application/json {}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777a","stake":0,"winnings":0} → 200 application/json {}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777a","stake":"1000"} → 200 application/json {}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777a","stake":7777,"winnings":15398} → 200 application/json {"ticketId":"<round>-00000000000000000000000000007777","status":"Pending","selections":[{"stake":7777,"winnings":15398}]}
        GET /volta/bet/getStatusByTicketId?ticketId=<ticket> → 200 text/plain Active
        GET /volta/bet/getStatusByTicketId?ticketId=<round>-00000000000000000000000000007777 → 200 text/plain Pending
        GET /volta/bet/getStatusByTicketId?ticketId=not-a-ticket → 200 text/plain Pending
        GET /volta/volta/statistics/player?eventId=9000000000313777 → 200 application/json "[null,9000000000313777,null,0,50000]"
        GET /volta/user/getBalanceUser → 200 application/json {"uid":"<player>","displayName":"voltawireshow1","cust_login":"voltawireshow1","cust_id":"<player>","balance":9950000,"currency":"VND","status":"Active"}
        WS ← {"t":"current","d":"[{\q0\q:2008,\q1\q:\qVolta League\q,\q2\q:[{\q0\q:\q<shown>\q,\q1\q:false,\q2\q:\qPortugal\q,\q3\q:\qEngland\q,\q7\q:{\q16\q:[\q1.98*9000000000313777h 1.98*9000000000313777a\q]},\q8\q:9000000000313777,\q19\q:\qhttps://logo.example/h.png\q,\q20\q:\qhttps://logo.example/a.png\q,\q24\q:{\q0\q:0,\q1\q:50000,\q2\q:0,\q3\q:1}}]}]"}
        WS ← {"pong":1}
        POST /volta/volta/place-bet {"displayOdds":"1.98","selectionId":"9000000000313777a","stake":1000,"winnings":1980} → 200 application/json {}
        WS ← {"t":"current","d":"[{\q0\q:2008,\q1\q:\qVolta League\q,\q2\q:[{\q0\q:\q<shown>\q,\q1\q:true,\q2\q:\qPortugal\q,\q3\q:\qEngland\q,\q7\q:{\q16\q:[\q1.98*9000000000313777h 1.98*9000000000313777a\q]},\q8\q:9000000000313777,\q19\q:\qhttps://logo.example/h.png\q,\q20\q:\qhttps://logo.example/a.png\q,\q24\q:{\q0\q:0,\q1\q:50000,\q2\q:0,\q3\q:1},\q25\q:2,\q28\q:\q<finish>\q}]}]"}
        GET /volta/user/getBalanceUser → 200 application/json {"uid":"<player>","displayName":"voltawireshow1","cust_login":"voltawireshow1","cust_id":"<player>","balance":10049000,"currency":"VND","status":"Active"}
        GET /volta/volta/statistics → 200 application/json "[[\qA\q],0,1,0,100]"
        GET /volta/volta/statistics/2008/9000000000313777 → 200 application/json "{\qh\q:\q6ad3c6baccc2cd9c4bdf6206cd7c918c\q,\qr\q:\qIq_{0,1}_zq\q,\qm\q:{\q0\q:[\qL\q],\q1\q:[\qW\q],\q2\q:0,\q3\q:100,\q4\q:0,\q5\q:1,\q6\q:\qPortugal\q,\q7\q:\qEngland\q},\q1\q:\qhttps://logo.example/h.png\q,\q2\q:\qhttps://logo.example/a.png\q}"
        GET /volta/volta/history?fromDate=x&timezoneOffset=-420&matchType=4&size=20 → 200 application/json "{\q1\q:[[\q<start>\q,null,\qPortugal\q,\qEngland\q,null,null,null,null,null,null,null,\qEngland\q,\q\q,{\qh\q:\q6ad3c6baccc2cd9c4bdf6206cd7c918c\q,\qr\q:\qIq_{0,1}_zq\q},\qhttps://logo.example/h.png\q,\qhttps://logo.example/a.png\q]]}"
        GET /volta/volta/bet/groupReporting?check-total=true&index=0&size=50&status=Settled&status=Active → 200 application/json {"1":[["<round>","<firstBet>",null,null,"Portugal vs England","Away",null,null,"1.98",50000,null,null,"Settled",99000,"0:1",null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,9000000000313777,null,null]]}
        GET /volta/streaming/get-live-link/9000000000313777/?brand=sun → 200 application/json {"h5Link":"https://clip.example/1.m3u8","type":4}
        GET /volta/ranking?size=10 → 200 application/json {"message":"Success","data":[{"name":"voltawireshow1","score":49000}]}
        """;

    private static object Bet(string selection, long stake) => new { displayOdds = "1.98", selectionId = selection, stake, winnings = stake * 198 / 100 };

    /// <summary>The next <c>current</c> frame, as sent, whose match <paramref name="wanted"/> says yes to.</summary>
    private static Task<string> ReceiveVoltaCurrentAsync(WebSocket socket, Func<JsonElement, bool> wanted) =>
        ReceiveVoltaRawAsync(socket, text =>
        {
            using var frame = JsonDocument.Parse(text);
            if (!frame.RootElement.TryGetProperty("t", out var t) || t.GetString() != "current")
            {
                return false;
            }

            using var leagues = JsonDocument.Parse(frame.RootElement.GetProperty("d").GetString()!);
            var matches = leagues.RootElement[0].GetProperty("2");
            return matches.GetArrayLength() > 0 && wanted(matches[0]);
        });

    /// <summary>The next text frame, as sent, that <paramref name="wanted"/> says yes to.</summary>
    private static async Task<string> ReceiveVoltaRawAsync(WebSocket socket, Func<string, bool> wanted)
    {
        string? found = null;
        await ReceiveVoltaTextAsync(socket, text =>
        {
            if (!wanted(text))
            {
                return false;
            }

            found = text;
            return true;
        });
        return found!;
    }

    /// <summary>Each answer the page is given, one line each: what was asked, the status, the content type, the <c>Location</c>, the body.</summary>
    private sealed class VoltaTranscript
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines => _lines;

        public void Line(string line) => _lines.Add(Marked(line));

        /// <summary>A GET as the page sends it; a redirect is told, not followed (the test server's client follows none).</summary>
        public async Task<string> GetAsync(HttpClient http, string path)
        {
            using var response = await http.GetAsync(path, Ct);
            return await RecordAsync("GET " + path, response);
        }

        public async Task<string> PostAsync(HttpClient http, string path, object body)
        {
            using var response = await http.PostAsJsonAsync(path, body, Ct);
            return await RecordAsync("POST " + path + " " + JsonSerializer.Serialize(body), response);
        }

        private async Task<string> RecordAsync(string asked, HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            var location = response.Headers.Location is { } to ? "Location " + to : "";
            string[] parts = [asked, "→", ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), $"{response.Content.Headers.ContentType}", location, body];
            Line(string.Join(' ', parts.Where(part => part.Length > 0)));
            return body;
        }

        private static string Marked(string text) => text.Replace("\\u0022", "\\q", StringComparison.Ordinal);
    }

    /// <summary>The live desk, but a bet of <see cref="UnsureStake"/> is answered "its fate unknown" — sent to nobody.</summary>
    private sealed class UnsureOfOneStake(LiveBetDesk desk) : ILiveBetDesk
    {
        public LiveTableView? TableOf(short gameId) => desk.TableOf(gameId);

        public Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken) =>
            desk.WaitForChangeAsync(gameId, sinceVersion, cancellationToken);

        public Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken) =>
            lines is [{ Amount: UnsureStake }] && desk.TableOf(gameId)?.Table.Round is { } round
                ? Task.FromResult(new LiveDeskAnswer(round.Id, LiveBetPlacement.Unknown, UnsureRequest))
                : desk.BetAsync(gameId, playerId, loginId, lines, cancellationToken);

        public Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken) =>
            desk.ReadRequestAsync(gameId, playerId, roundId, requestId, cancellationToken);

        public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
            desk.StandingAsync(roundId, playerId, cancellationToken);

        public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
            desk.ReadPlayerRoundsAsync(gameId, playerId, skip, limit, inPlayToo, cancellationToken);

        public Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken) =>
            desk.TipAsync(gameId, session, amount, cancellationToken);

        public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken) =>
            desk.ReadTopTippersAsync(gameId, count, cancellationToken);

        public Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken) =>
            desk.ReadRoundBetsAsync(gameId, sessionId, limit, cancellationToken);

        public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken) =>
            desk.ReadTopWinnersAsync(gameId, count, cancellationToken);
    }
}
