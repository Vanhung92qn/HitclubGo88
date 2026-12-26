using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Board;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The rounds of 2305 and 2306 read from the livestream page's board, written on real PostgreSQL (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L3):
/// a live tile's round opens once with its window in seconds and settles once with the Dealer's result; a silent tile, a page late by its
/// clock, a round closed already and a result that is none of the game's write no round; a page that fails is asked again.
/// </summary>
public sealed class LiveBoardClientTests(PostgresFixture fixture)
{
    private static readonly Uri Page = new("https://livestream.example" + LiveBoardClient.StatePath);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_live_tile_opens_its_round_once_and_settles_it_once_with_the_dealers_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var page = new BoardPage();
        using var client = Client(db, page);
        var closesAt = DateTimeOffset.UtcNow.AddSeconds(40);
        page.Tiles = () => [Tile(1310, round: Round(926417, 1, closesAt), results: [(926416, "135"), (926415, "123")]), Tile(323, round: Round(5, 1, closesAt), results: [])];

        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("926415:2:123,926416:2:135,926417:1:", await RowsAsync(db, 2305));
        // 45998 ms on the wire is 46 seconds here, and the round opened that long before its close.
        Assert.Equal("46|46|Alice", await db.ScalarAsync<string>(
            "SELECT time_bet || '|' || round(extract(epoch FROM bet_close_at - bet_open_at)) || '|' || dealer_name FROM game.live_round WHERE game_id = 2305 AND session_id = 926417"));

        // The same page again writes nothing.
        var written = await db.ScalarAsync<DateTime>("SELECT max(updated_at) FROM game.live_round");
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal(written, await db.ScalarAsync<DateTime>("SELECT max(updated_at) FROM game.live_round"));

        page.Tiles = () => [Tile(1310, round: Round(926417, 2, closesAt), results: [(926417, "146"), (926416, "135")])];
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("926415:2:123,926416:2:135,926417:2:146", await RowsAsync(db, 2305));

        // Another result for a settled round never replaces it: a conflict, the first kept.
        page.Tiles = () => [Tile(1310, round: null, results: [(926417, "666")])];
        await client.ReadOnceAsync(Page, Ct);
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("926415:2:123,926416:2:135,926417:2:146", await RowsAsync(db, 2305));
        Assert.Equal("146|666|1", await db.ScalarAsync<string>("SELECT stored_raw || '|' || incoming_raw || '|' || seen FROM game.live_round_conflict"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id <> 2305"));
    }

    [Fact]
    public async Task Nothing_opens_from_a_silent_tile_a_late_page_or_a_round_closed_and_no_foreign_result_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var page = new BoardPage();
        var open = DateTimeOffset.UtcNow.AddSeconds(40);

        // Silent for a week: neither its round nor its results are news.
        page.Tiles = () => [Tile(1311, alive: false, Round(1, 1, open), results: [(7, "3")])];
        using (var client = Client(db, page))
        {
            await client.ReadOnceAsync(Page, Ct);
        }

        // A page held back three seconds (a cache, a clock off): the result it tells is the Dealer's, its round is not taken.
        page.Late = TimeSpan.FromSeconds(3);
        page.Tiles = () => [Tile(1311, round: Round(11, 1, open), results: [(10, "4")])];
        using (var client = Client(db, page))
        {
            await client.ReadOnceAsync(Page, Ct);
        }

        Assert.Equal("10:2:4", await RowsAsync(db, 2306));

        // Closed already, without a close, longer than any live round; five red coins of four.
        page.Late = TimeSpan.Zero;
        using (var client = Client(db, page))
        {
            foreach (var round in new[] { Round(12, 1, DateTimeOffset.UtcNow.AddSeconds(-1)), Round(13, 1, null), Round(14, 1, open, 900), Round(15, 2, open) })
            {
                page.Tiles = () => [Tile(1311, round: round, results: [(16, "5"), (17, "")])];
                await client.ReadOnceAsync(Page, Ct);
            }

            Assert.Equal("10:2:4", await RowsAsync(db, 2306));

            // The same reader takes a round it may: the refusals above are of those rounds, not of the page.
            page.Tiles = () => [Tile(1311, round: Round(18, 1, open), results: [])];
            await client.ReadOnceAsync(Page, Ct);
            Assert.Equal("10:2:4,18:1:", await RowsAsync(db, 2306));
        }
    }

    [Fact]
    public async Task A_page_that_fails_is_asked_again_until_it_answers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var page = new BoardPage { Failures = 1, Tiles = () => [Tile(1310, round: Round(1, 1, DateTimeOffset.UtcNow.AddSeconds(40)), results: [])] };
        using var client = Client(db, page);

        await client.StartAsync(Ct);
        for (var waited = 0; waited < 150 && await RowsAsync(db, 2305) == ""; waited++)
        {
            await Task.Delay(100, Ct);
        }

        await client.StopAsync(Ct);
        Assert.Equal("1:1:", await RowsAsync(db, 2305));
    }

    private static Task<string> RowsAsync(TestDatabase db, int gameId) => db.ScalarAsync<string>(
        $"SELECT COALESCE(string_agg(session_id || ':' || phase || ':' || COALESCE(result_raw, ''), ',' ORDER BY session_id), '') FROM game.live_round WHERE game_id = {gameId}");

    private static LiveBoardClient Client(TestDatabase db, BoardPage page) => new(
        page, new LiveRoundStore(db.App), new LiveRulesCatalog(),
        Options.Create(new LiveOptions { Board = new LiveBoardOptions { Url = "https://livestream.example" } }), TimeProvider.System, NullLogger<LiveBoardClient>.Instance);

    // The names and forms of the live monitor's /api/live/state, read from the page on 2026-12-26.
    private static object Tile(int gameId, bool alive = true, object? round = null, (long SessionId, string ResultRaw)[]? results = null) => new
    {
        gameId,
        name = "HIT",
        feedConnected = alive,
        lastFrameAt = "2026-12-18T20:16:06.1441607+00:00",
        staleSeconds = alive ? 3 : 648_500,
        video = new { playerUrl = "/api/live/video/" + gameId, popup = true },
        round,
        lastResult = results is [var last, ..] ? new { sessionId = last.SessionId, resultRaw = last.ResultRaw, text = "x", at = "2026-12-18T20:15:56.7630350+00:00" } : null,
        history = (results ?? []).Select(r => new { sessionId = r.SessionId, resultRaw = r.ResultRaw, text = "x" }).ToArray(),
    };

    private static object Round(long sessionId, int phase, DateTimeOffset? betCloseAt, long timeBet = 45_998) =>
        new { sessionId, phase, betCloseAt = betCloseAt?.ToString("o"), timeBet, dealer = "Alice" };

    /// <summary>The livestream page, in process.</summary>
    private sealed class BoardPage : HttpMessageHandler, IHttpClientFactory
    {
        public Func<object[]> Tiles { get; set; } = () => [];

        public TimeSpan Late { get; set; }

        public int Failures { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(Page, request.RequestUri);
            if (Failures-- > 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }

            var body = JsonSerializer.Serialize(new { online = true, checkedAt = (DateTimeOffset.UtcNow - Late).ToString("o"), reason = "", games = Tiles() });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
