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

    /// <summary>
    /// The jackpot of the operator's table (V812): its number written once with the round it was told with, its pops once each — the first
    /// telling kept, a differing one noted —, a round not watched live left empty, and nothing of it that does not read costs a round.
    /// </summary>
    [Fact]
    public async Task The_sources_jackpot_comes_with_its_rounds_and_its_pops_are_kept_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var jackpots = new LiveSourceJackpotStore(db.App);
        var page = new BoardPage();
        using var client = Client(db, page);
        var closesAt = DateTimeOffset.UtcNow.AddSeconds(40);

        // A page that tells no jackpot, tells it in another form, or tells an old one: the rounds go on, the table keeps the portal's own.
        page.Tiles = () => [Tile(1310, round: Round(100, 1, closesAt), results: [(99, "123")])];
        await client.ReadOnceAsync(Page, Ct);
        page.Tiles = () => [Tile(1310, round: Round(101, 1, closesAt), results: [(100, "456")], jackpot: Jackpot("1.234", "none"), ofRounds: new() { [100] = "yes" })];
        await client.ReadOnceAsync(Page, Ct);
        page.Tiles = () => [Tile(1310, round: Round(101, 1, closesAt), results: [(100, "456")], jackpot: Jackpot(700_000_000, at: DateTimeOffset.UtcNow.AddMinutes(-61)))];
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("99:2:123,100:2:456,101:1:", await RowsAsync(db, 2305));
        Assert.Null(await jackpots.ReadPoolAsync(2305, Ct));

        // Round 101 opened on 700 millions, and its result popped it: the frame's number is the one after the pop.
        page.Tiles = () => [Tile(1310, round: Round(101, 1, closesAt), results: [(100, "456")], jackpot: Jackpot(700_000_000))];
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal(700_000_000, await jackpots.ReadPoolAsync(2305, Ct));
        object[] pops =
        [
            new { sessionId = 101, gate = "2", amount = 701_000_000, at = "27/12/2026 13:05:00", tableBet = (long?)null, winners = 20 },
            new { sessionId = 50, gate = "9", amount = 5_000, at = (string?)null },
            new { sessionId = 49, gate = "Tài", amount = 5_000, at = "x" },
            new { sessionId = 48, gate = "1", amount = 0, at = "x" },
            new { sessionId = 47, gate = "1", amount = (long?)null, at = "x" },
        ];
        page.Tiles = () => [Tile(1310, round: Round(101, 2, closesAt), results: [(101, "566"), (100, "456")], jackpot: Jackpot(50_000_000, pops), ofRounds: new() { [101] = new { amount = 50_000_000, popped = true, gate = (string?)null } })];
        var listed = page.Tiles;

        // First the result alone, as the monitor hears it: the round popped, how much and where is not told yet.
        page.Tiles = () => [Tile(1310, round: Round(101, 2, closesAt), results: [(101, "566"), (100, "456")], jackpot: Jackpot(50_000_000), ofRounds: new() { [101] = new { amount = 50_000_000, popped = true, gate = (string?)null } })];
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("101:-:-:-", await PopsAsync(db));
        Assert.Empty(await jackpots.ReadPopsAsync(2305, 20, Ct));
        page.Tiles = listed;
        await client.ReadOnceAsync(Page, Ct);
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("100 - - false,101 700000000 50000000 true", await db.ScalarAsync<string>(
            """
            SELECT string_agg(concat_ws(' ', session_id, coalesce(jackpot_amount::text, '-'), coalesce(jackpot_amount_at_result::text, '-'), is_jackpot::text), ',' ORDER BY session_id)
              FROM game.live_round WHERE game_id = 2305 AND session_id >= 100
            """));
        Assert.Equal(50_000_000, await jackpots.ReadPoolAsync(2305, Ct));
        Assert.Null(await jackpots.ReadPoolAsync(2306, Ct));
        Assert.Equal("50:9:-:5000,101:2:2:701000000", await PopsAsync(db));

        // One the rules know no gate for is no table's to show; the other comes with the source's own words.
        var shown = Assert.Single(await jackpots.ReadPopsAsync(2305, 20, Ct));
        Assert.Equal(new LiveSourcePop(2305, 101, 2, 2, 701_000_000, "27/12/2026 13:05:00", shown.RecordedAt), shown);

        // Told again with another gate and amount: the first stands, the other is noted. The rounds go on.
        page.Tiles = () => [Tile(1310, round: Round(102, 1, closesAt), results: [(101, "566")], jackpot: Jackpot(50_000_000, new object[] { new { sessionId = 101, gate = "1", amount = 5 } }))];
        await client.ReadOnceAsync(Page, Ct);
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal("50:9:-:5000,101:2:2:701000000", await PopsAsync(db));
        Assert.Equal("1 5", await db.ScalarAsync<string>("SELECT other_eid || ' ' || other_amount FROM game.live_source_pop WHERE session_id = 101"));
        Assert.EndsWith("102:1:", await RowsAsync(db, 2305), StringComparison.Ordinal);

        // Live Xóc Đĩa's result names the gate too; the amount comes with the list.
        page.Tiles = () => [Tile(1311, results: [(7, "3")], jackpot: Jackpot(10_000_000), ofRounds: new() { [7] = new { amount = 10_000_000, popped = true, gate = "4" } })];
        await client.ReadOnceAsync(Page, Ct);
        Assert.Equal(new LiveSourcePop(2306, 7, 4, 4, null), (await jackpots.RecordAsync(new LiveSourcePop(2306, 7, null, null, null), Ct)).Stands with { RecordedAt = null });
        Assert.Equal((880_000L, true), await FillAsync(880_000));
        Assert.Equal((880_000L, false), await FillAsync(880_001));

        // What a row says is written once, whoever writes.
        foreach (var change in new[] { "amount = 1", "eid = 1, gate = 1", "told_at = NULL" })
        {
            await using var command = db.App.CreateCommand($"UPDATE game.live_source_pop SET {change} WHERE session_id = 101");
            Assert.Equal("GAM02", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        async Task<(long?, bool)> FillAsync(long amount)
        {
            var (stands, written) = await jackpots.RecordAsync(new LiveSourcePop(2306, 7, 4, 4, amount), Ct);
            return (stands.Amount, written);
        }

        static object Jackpot(object amount, object? pops = null, DateTimeOffset? at = null) =>
            new { amount, at = (at ?? DateTimeOffset.UtcNow).ToString("o"), popsAt = (string?)null, pops };

        static Task<string> PopsAsync(TestDatabase db) => db.ScalarAsync<string>(
            "SELECT string_agg(concat_ws(':', session_id, coalesce(eid::text, '-'), coalesce(gate::text, '-'), coalesce(amount::text, '-')), ',' ORDER BY session_id) FROM game.live_source_pop WHERE game_id = 2305");
    }

    private static Task<string> RowsAsync(TestDatabase db, int gameId) => db.ScalarAsync<string>(
        $"SELECT COALESCE(string_agg(session_id || ':' || phase || ':' || COALESCE(result_raw, ''), ',' ORDER BY session_id), '') FROM game.live_round WHERE game_id = {gameId}");

    private static LiveBoardClient Client(TestDatabase db, BoardPage page) => new(
        page, new LiveRoundStore(db.App), new LiveSourceJackpotStore(db.App), new LiveRulesCatalog(),
        Options.Create(new LiveOptions { Board = new LiveBoardOptions { Url = "https://livestream.example" } }), TimeProvider.System, NullLogger<LiveBoardClient>.Instance);

    // The names and forms of the live monitor's /api/live/state, read from the page on 2026-12-26; the jackpot's: its MonitorStore of 2026-12-27.
    private static object Tile(
        int gameId, bool alive = true, object? round = null, (long SessionId, string ResultRaw)[]? results = null, object? jackpot = null, Dictionary<long, object>? ofRounds = null) => new
    {
        gameId,
        name = "HIT",
        feedConnected = alive,
        lastFrameAt = "2026-12-18T20:16:06.1441607+00:00",
        staleSeconds = alive ? 3 : 648_500,
        video = new { playerUrl = "/api/live/video/" + gameId, popup = true },
        round,
        lastResult = results is [var last, ..] ? new { sessionId = last.SessionId, resultRaw = last.ResultRaw, text = "x", at = "2026-12-18T20:15:56.7630350+00:00" } : null,
        history = (results ?? []).Select(r => new { sessionId = r.SessionId, resultRaw = r.ResultRaw, text = "x", jackpot = ofRounds?.GetValueOrDefault(r.SessionId) }).ToArray(),
        jackpot,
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
