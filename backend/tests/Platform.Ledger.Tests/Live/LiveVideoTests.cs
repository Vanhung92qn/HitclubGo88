using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live games' video tickets (docs/THIET-KE-LIVE.md §6.3, C3a.2: V-B). Each plays only on the operator's own player page, on its
/// current web domain, so the worker's broker stores the page with the ticket; a ticket lives as long as its JWT's exp says (the
/// upstream may hand back an old one, V0 13/11), and is handed out only while it still opens a connection, for a game whose switch is
/// open. The upstreams are stubs over HTTP (nothing leaves the machine); the vault is a real PostgreSQL.
/// </summary>
public sealed class LiveVideoTests(PostgresFixture fixture)
{
    private const string Operator = "https://web.operator.test";

    /// <summary>The C5 tables C5GameOptions lists (the lanes of Đợt Live 2 add theirs), and every ticket: Sunwin's two besides.</summary>
    private static int C5Tables => C5GameOptions.All.Count;

    private static int AllTickets => 2 + C5Tables;
    private static readonly DateTimeOffset Start = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Expiry_is_the_JWTs_own_exp_claim_and_anything_else_reads_as_none()
    {
        Assert.Equal(Start.AddMinutes(30), LiveVideoTickets.ExpiryOf(Jwt(Start.AddMinutes(30))));
        // A fractional exp is floored; the claims around it do not matter.
        Assert.Equal(Start, LiveVideoTickets.ExpiryOf(Token(new JsonObject { ["iat"] = 1, ["exp"] = Start.ToUnixTimeSeconds() + 0.9 })));

        Assert.Null(LiveVideoTickets.ExpiryOf(null));
        Assert.Null(LiveVideoTickets.ExpiryOf(""));
        Assert.Null(LiveVideoTickets.ExpiryOf("not-a-jwt"));
        Assert.Null(LiveVideoTickets.ExpiryOf("a.b"));
        Assert.Null(LiveVideoTickets.ExpiryOf("eyJ.%%%.sig"));
        Assert.Null(LiveVideoTickets.ExpiryOf("eyJ." + Base64Url("[1,2]") + ".sig"));
        Assert.Null(LiveVideoTickets.ExpiryOf(Token(new JsonObject { ["iat"] = 1 })));
        Assert.Null(LiveVideoTickets.ExpiryOf(Token(new JsonObject { ["exp"] = "1763000000" })));
        Assert.Null(LiveVideoTickets.ExpiryOf(Token(new JsonObject { ["exp"] = -1 })));
        Assert.Null(LiveVideoTickets.ExpiryOf(Token(new JsonObject { ["exp"] = 1e300 })));
        Assert.Null(LiveVideoTickets.ExpiryOf("eyJ." + Base64Url("{\"exp\":") + ".sig"));
    }

    [Fact]
    public async Task The_resolver_reads_the_pages_as_the_client_picks_them_and_never_a_path_that_leaves_the_web_base()
    {
        // streamUrls present: stream and j_stream from it, each key it lacks the client's own default (GameConfigManager.ts:494-524).
        var resolver = await ResolvedAsync(new JsonObject
        {
            ["web_domains"] = new JsonObject { ["sun.win"] = Operator + "/" },
            ["tx_livestream_video_url"] = "internal/livestream_page/top_tx.html",
            ["streamUrls"] = new JsonObject
            {
                ["stream"] = new JsonObject
                {
                    ["tx_livestream_video_url"] = "internal/livestream_page/tx_new.html",
                    ["tx_livestream_video_url_nosound"] = "/internal/livestream_page/tx_new_nosound.html",
                    ["xd_livestream_video_url"] = "https://evil.test/xd.html",
                    ["xd_livestream_video_url_nosound"] = "internal/livestream_page/xd.html?x=1",
                },
                ["j_stream"] = new JsonObject
                {
                    ["tx_livestream_video_url"] = "internal/livestream_page/../../tx.html",
                    ["xd_livestream_video_url"] = "internal/livestream_page/xdlive_jstream.html",
                },
            },
        });
        var config = resolver.Current;

        Assert.Equal(Operator, config.WebBase);
        // The monitor's top-level path is as before.
        Assert.Equal("internal/livestream_page/top_tx.html", config.TaiXiuPlayerPath);
        Assert.Equal($"{Operator}/internal/livestream_page/tx_new.html", config.SunwinPageOf(305, "Nanocosmos", sound: true));
        Assert.Equal($"{Operator}/internal/livestream_page/tx_new_nosound.html", config.SunwinPageOf(305, "Nanocosmos", sound: false));
        // A scheme or a query of its own is not a page path: the client's default instead.
        Assert.Equal($"{Operator}/{LivePlayerPaths.ClientDefault.XocDia}", config.SunwinPageOf(306, "Nanocosmos", sound: true));
        Assert.Equal($"{Operator}/{LivePlayerPaths.ClientDefault.XocDiaNoSound}", config.SunwinPageOf(306, "Nanocosmos", sound: false));
        // JStream: ".." is refused; the keys it has are read.
        Assert.Equal($"{Operator}/{LivePlayerPaths.ClientDefault.TaiXiu}", config.SunwinPageOf(305, "JStream", sound: true));
        Assert.Equal($"{Operator}/internal/livestream_page/xdlive_jstream.html", config.SunwinPageOf(306, "JStream", sound: true));
        Assert.Null(config.SunwinPageOf(323, "Nanocosmos", sound: true));
        Assert.Equal($"{Operator}/internal/livestream_page/c5_baucualive_withautoplay.html", config.C5PageOf(C5GameOptions.All.Single(g => g.GameId == 323)));

        // No streamUrls: both providers read the top level, as the client does (`r.streamUrls ? … : r`).
        var flat = (await ResolvedAsync(new JsonObject
        {
            ["web_domains"] = new JsonObject { ["sun.win"] = Operator },
            ["xd_livestream_video_url_nosound"] = "internal/livestream_page/flat_xd_nosound.html",
        })).Current;
        Assert.Equal($"{Operator}/internal/livestream_page/flat_xd_nosound.html", flat.SunwinPageOf(306, "Nanocosmos", sound: false));
        Assert.Equal($"{Operator}/internal/livestream_page/flat_xd_nosound.html", flat.SunwinPageOf(306, "JStream", sound: false));
        Assert.Equal($"{Operator}/{LivePlayerPaths.ClientDefault.TaiXiu}", flat.SunwinPageOf(305, "JStream", sound: true));
    }

    [Fact]
    public async Task A_pass_stores_the_nine_tickets_with_their_operator_pages_and_their_JWT_expiry_and_logs_no_ticket()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new VideoWorld(db, Operator);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);

        // Sunwin's two and every C5 table C5GameOptions lists (the lanes of Đợt Live 2 add theirs: Baccarat Long Bảo 328 among them).
        int[] games = [305, 306, .. C5GameOptions.All.Select(g => g.GameId)];
        Assert.Contains(328, games);
        Assert.Equal(games.Length, await world.Broker.KeepAsync(Ct));

        var rows = (await world.Vault.ReadVideoTokensAsync(Ct)).ToDictionary(t => t.GameId);
        Assert.Equal(games.Order(), rows.Keys.Order());
        var taiXiu = rows[305];
        Assert.Equal(("Nanocosmos", "stream-305", world.Upstream.Issued["stream-305"]), (taiXiu.Provider, taiXiu.StreamName, taiXiu.Token));
        Assert.Equal($"{Operator}/internal/livestream_page/taixiulive_withautoplay_213_017d.html", taiXiu.PlayerPage);
        Assert.Equal($"{Operator}/internal/livestream_page/taixiulive_nosound_213_017d.html", taiXiu.PlayerPageNoSound);
        Assert.Equal(Start.AddMinutes(30), taiXiu.ExpiresAt);
        Assert.Equal(Start.AddMinutes(20), taiXiu.RenewAt);
        Assert.Equal($"{Operator}/internal/livestream_page/xocdialive_nosound_213_017d.html", rows[306].PlayerPageNoSound);
        foreach (var game in C5GameOptions.All)
        {
            var row = rows[game.GameId];
            Assert.Equal(("Nanocosmos", game.StreamName), (row.Provider, row.StreamName));
            Assert.Equal($"{Operator}/{game.VideoPage}", row.PlayerPage);
            Assert.Null(row.PlayerPageNoSound);
            Assert.Equal((Start.AddMinutes(5), Start.AddSeconds(200)), (row.ExpiresAt, row.RenewAt));
        }

        // The upstreams were asked as the client asks: Sunwin with the seed's access token and pid 4, C5 for the operator's own site.
        Assert.Equal([305, 306], world.Upstream.SunwinCalls.Select(c => c.GameId).Order());
        Assert.All(world.Upstream.SunwinCalls, c => Assert.Equal(("seed-access", 4, Operator), (c.Authorization, c.PlatformId, c.Origin)));
        Assert.Equal(C5Tables, world.Upstream.C5Calls.Count);
        Assert.All(world.Upstream.C5Calls, c => Assert.Equal("web.operator.test", c.Site));
        Assert.Equal(
            C5GameOptions.All.Select(g => (g.GroupId, g.StreamName)).Order(),
            world.Upstream.C5Calls.Select(c => (c.GroupId, c.StreamId)).Order());

        // A ticket is a credential that rides in a query string: no line of the broker's log carries one.
        Assert.NotEmpty(world.Log.Lines);
        Assert.All(world.Log.Lines, line => Assert.DoesNotContain(world.Upstream.Issued.Values, line.Contains));
    }

    [Fact]
    public async Task Only_due_tickets_are_renewed_and_a_rotated_domain_renews_them_all()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new VideoWorld(db, Operator);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);
        Assert.Equal(AllTickets, await world.Broker.KeepAsync(Ct));

        // Nothing is due yet: nothing is asked.
        world.Upstream.Clear();
        world.Clock.Advance(TimeSpan.FromSeconds(199));
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        Assert.Empty(world.Upstream.SunwinCalls);
        Assert.Empty(world.Upstream.C5Calls);

        // Two thirds of a C5 ticket's life gone: the seven C5 tickets, and only they.
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(C5Tables, await world.Broker.KeepAsync(Ct));
        Assert.Empty(world.Upstream.SunwinCalls);
        Assert.Equal(C5Tables, world.Upstream.C5Calls.Count);
        Assert.Equal(Start.AddSeconds(200 + 300), (await world.Vault.ReadVideoTokenAsync(323, Ct))!.Value.ExpiresAt);

        // The operator moved its web domain: every ticket was minted for the old one and plays on its pages — all nine again.
        world.Upstream.Clear();
        world.Resolver.Seed(LiveConfig.FromOrigin("https://web.operator2.test"));
        Assert.Equal(AllTickets, await world.Broker.KeepAsync(Ct));
        Assert.All(world.Upstream.C5Calls, c => Assert.Equal("web.operator2.test", c.Site));
        Assert.All(await world.Vault.ReadVideoTokensAsync(Ct), t => Assert.StartsWith("https://web.operator2.test/internal/livestream_page/", t.PlayerPage));
    }

    [Fact]
    public async Task After_a_restart_nothing_is_minted_until_the_config_is_read_and_then_only_what_is_due()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The tickets the worker stored before it restarted: on the operator's current domain, with life left.
        var before = new VideoWorld(db, Operator);
        before.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        before.Upstream.C5Life = TimeSpan.FromMinutes(5);
        Assert.Equal(AllTickets, await before.Broker.KeepAsync(Ct));
        var stored = (await before.Vault.ReadVideoTokensAsync(Ct)).ToDictionary(t => t.GameId, t => (t.Token, t.PlayerPage));

        // The new process: its config is still the code's default (another domain), not yet read. Passes come and go: nothing minted,
        // nothing overwritten — the stored tickets keep playing.
        var world = new VideoWorld(db, origin: null);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        world.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        Assert.Empty(world.Upstream.SunwinCalls);
        Assert.Empty(world.Upstream.C5Calls);
        Assert.Equal(stored, (await world.Vault.ReadVideoTokensAsync(Ct)).ToDictionary(t => t.GameId, t => (t.Token, t.PlayerPage)));
        Assert.Single(world.Log.Lines, l => l.Contains("waiting up to", StringComparison.Ordinal));

        // The config is read: the operator's domain, as before the restart. Nothing is due — nothing is asked, nothing changes.
        world.Clients.Answer(LiveConfigResolver.ClientName, _ => Json(new JsonObject { ["web_domains"] = new JsonObject { ["sun.win"] = Operator } }));
        await world.Resolver.RefreshAsync("https://config.test/swebv363.json", "sun.win", Ct);
        world.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        Assert.Empty(world.Upstream.SunwinCalls);
        Assert.Empty(world.Upstream.C5Calls);
        Assert.Equal(stored, (await world.Vault.ReadVideoTokensAsync(Ct)).ToDictionary(t => t.GameId, t => (t.Token, t.PlayerPage)));

        // And what falls due later is renewed on that domain, as ever.
        world.Clock.Advance(TimeSpan.FromSeconds(200));
        Assert.Equal(C5Tables, await world.Broker.KeepAsync(Ct));
        Assert.All(world.Upstream.C5Calls, c => Assert.Equal("web.operator.test", c.Site));
    }

    [Fact]
    public async Task A_config_never_read_lets_the_broker_mint_on_the_default_domain_once_it_has_waited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new VideoWorld(db, origin: null);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);

        // No ticket stored and the config source dead: waiting, but not forever.
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        world.Clock.Advance(LiveTokenBroker.FirstConfigWait - TimeSpan.FromTicks(1));
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        Assert.Empty(world.Upstream.C5Calls);

        world.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(AllTickets, await world.Broker.KeepAsync(Ct));
        Assert.All(world.Upstream.C5Calls, c => Assert.Equal(new Uri(LiveConfig.Default.WebOrigin).Host, c.Site));
        Assert.All(await world.Vault.ReadVideoTokensAsync(Ct), t => Assert.StartsWith(LiveConfig.Default.WebBase + "/", t.PlayerPage));
        Assert.Single(world.Log.Lines, l => l.Contains("was not read within", StringComparison.Ordinal));
        // Said once, not at every pass.
        world.Clock.Advance(TimeSpan.FromSeconds(15));
        await world.Broker.KeepAsync(Ct);
        Assert.Single(world.Log.Lines, l => l.Contains("was not read within", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_ticket_handed_back_old_is_renewed_sooner_and_one_without_exp_or_already_spent_is_not_stored()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new VideoWorld(db, Operator);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);
        Assert.Equal(AllTickets, await world.Broker.KeepAsync(Ct));
        var first = (await world.Vault.ReadVideoTokenAsync(305, Ct))!.Value;

        // At its renewal the upstream hands back the SAME ticket (V0, 13/11): it keeps its 10 minutes left, not 30 new ones, and is
        // asked for again with two thirds of those gone.
        world.Clock.Advance(TimeSpan.FromMinutes(20));
        world.Upstream.SunwinHandsBack = true;
        await world.Broker.KeepAsync(Ct);
        var handedBack = (await world.Vault.ReadVideoTokenAsync(305, Ct))!.Value;
        Assert.Equal((first.Token, first.ExpiresAt), (handedBack.Token, handedBack.ExpiresAt));
        Assert.Equal(Start.AddMinutes(20) + TimeSpan.FromMinutes(10) * 2 / 3, handedBack.RenewAt);

        // A ticket with no readable exp, or one already past it, is not stored: the old one stays, the other games go on.
        world.Upstream.SunwinHandsBack = false;
        world.Upstream.SunwinToken = _ => "opaque-ticket-without-claims";
        world.Upstream.C5Life = TimeSpan.FromSeconds(-1);
        world.Clock.Advance(TimeSpan.FromMinutes(7));
        Assert.Equal(0, await world.Broker.KeepAsync(Ct));
        Assert.Equal(first.Token, (await world.Vault.ReadVideoTokenAsync(305, Ct))!.Value.Token);
        Assert.Contains(world.Log.Lines, l => l.Contains("game 305's ticket carries no readable exp", StringComparison.Ordinal));
        Assert.Contains(world.Log.Lines, l => l.Contains("game 323's ticket came back already expired", StringComparison.Ordinal));

        // A mint that fails stops nothing else: the C5 tables still renew while Sunwin answers 500.
        world.Upstream.SunwinToken = null;
        world.Upstream.SunwinFails = true;
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);
        Assert.Equal(C5Tables, await world.Broker.KeepAsync(Ct));
        Assert.Contains(world.Log.Lines, l => l.Contains("could not renew game 305's video ticket", StringComparison.Ordinal));
        Assert.All(world.Log.Lines, line => Assert.DoesNotContain(world.Upstream.Issued.Values, line.Contains));
    }

    [Fact]
    public async Task A_JStream_ticket_plays_on_the_JStream_pages()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new VideoWorld(db, Operator);
        world.Upstream.SunwinLife = TimeSpan.FromMinutes(30);
        world.Upstream.C5Life = TimeSpan.FromMinutes(5);
        world.Upstream.SunwinProvider = "JStream";

        await world.Broker.KeepAsync(Ct);

        var xocDia = (await world.Vault.ReadVideoTokenAsync(306, Ct))!.Value;
        Assert.Equal("JStream", xocDia.Provider);
        Assert.Equal($"{Operator}/{LivePlayerPaths.JStreamAtWriting.XocDia}", xocDia.PlayerPage);
        Assert.Equal($"{Operator}/{LivePlayerPaths.JStreamAtWriting.XocDiaNoSound}", xocDia.PlayerPageNoSound);
    }

    [Fact]
    public async Task A_ticket_is_playable_only_while_it_still_opens_a_connection_and_only_for_an_open_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var vault = new LiveTokenVault(db.App);
        await vault.WriteVideoTokenAsync(Ticket(323, Start, Start.AddMinutes(5)), Ct);

        // Brought in closed (V356): no video.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start, Ct));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(323, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal("ticket-323", (await vault.ReadPlayableVideoTokenAsync(323, Start.AddMinutes(5).AddTicks(-10), Ct))?.Token);
        // At its expiry it opens no new connection: none.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start.AddMinutes(5), Ct));
        // Another game, open or not, has no ticket of its own.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(321, Start, Ct));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(323, open: false, "the tests", "closed for the tests", Ct));
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start, Ct));
    }

    [Theory]
    [InlineData("http://web.operator.test/internal/livestream_page/p.html")]
    [InlineData("https://web.operator.test/internal/livestream_page/p.html?jwtoken=x")]
    [InlineData("https://web.operator.test/internal/livestream_page/p.html#x")]
    [InlineData("https://user:pass@web.operator.test/p.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://web.operator.test")]
    public async Task The_table_keeps_a_page_to_an_https_page_alone(string page)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var vault = new LiveTokenVault(db.App);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(305, Start, Start.AddMinutes(30)) with { PlayerPage = page }, Ct));
        Assert.Equal(("23514", "ck_live_video_token_page"), (refused.SqlState, refused.ConstraintName));
        var refusedMuted = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(305, Start, Start.AddMinutes(30)) with { PlayerPageNoSound = page }, Ct));
        Assert.Equal(("23514", "ck_live_video_token_page_nosound"), (refusedMuted.SqlState, refusedMuted.ConstraintName));
        // A renewal past the expiry is no ticket either.
        var late = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(305, Start, Start.AddMinutes(30)) with { RenewAt = Start.AddMinutes(31) }, Ct));
        Assert.Equal("ck_live_video_token_times", late.ConstraintName);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_video_token"));
    }

    private static LiveVideoToken Ticket(int gameId, DateTimeOffset obtainedAt, DateTimeOffset expiresAt) => new(
        gameId, "Nanocosmos", $"stream-{gameId}", $"ticket-{gameId}", obtainedAt, LiveTokenBroker.RenewAtOf(obtainedAt, expiresAt), expiresAt,
        $"{Operator}/internal/livestream_page/page.html", null);

    private static async Task<LiveConfigResolver> ResolvedAsync(JsonObject config)
    {
        var clients = new StubClients();
        clients.Answer(LiveConfigResolver.ClientName, _ => Json(config));
        var resolver = new LiveConfigResolver(clients, NullLogger<LiveConfigResolver>.Instance);
        Assert.True(await resolver.RefreshAsync("https://config.test/swebv363.json", "sun.win", Ct));
        return resolver;
    }

    internal static string Jwt(DateTimeOffset expiresAt) =>
        Token(new JsonObject { ["iss"] = "upstream", ["iat"] = Start.ToUnixTimeSeconds(), ["exp"] = expiresAt.ToUnixTimeSeconds() });

    private static string Token(JsonObject claims) => "eyJhbGciOiJIUzI1NiJ9." + Base64Url(claims.ToJsonString()) + ".c2lnbmF0dXJl";

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static HttpResponseMessage Json(JsonNode body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>
    /// The broker over a real vault, a fake clock, the stub upstreams and a resolver pinned to an operator's domain — or, with no origin,
    /// a resolver as a process starts with: the operator's config not read yet.
    /// </summary>
    private sealed class VideoWorld
    {
        public VideoWorld(TestDatabase db, string? origin)
        {
            Vault = new LiveTokenVault(db.App);
            Resolver = new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance);
            if (origin is not null)
            {
                Resolver.Seed(LiveConfig.FromOrigin(origin));
            }

            Upstream = new StubUpstream(Clock);
            Clients.Answer(SunwinAuthClient.ClientName, Upstream.Sunwin, new Uri("https://api.test"));
            Clients.Answer(C5AuthClient.ClientName, Upstream.C5);
            Broker = new LiveTokenBroker(
                Options.Create(new LiveOptions { Enabled = true, Video = { Enabled = true } }),
                Vault,
                new SunwinAuthClient(Clients, Resolver),
                new C5VideoClient(Clients),
                Resolver,
                new Seed("seed-access"),
                Clock,
                Log);
        }

        public FakeTimeProvider Clock { get; } = new(Start);

        public StubClients Clients { get; } = new();

        public LiveTokenVault Vault { get; }

        public LiveConfigResolver Resolver { get; }

        public StubUpstream Upstream { get; }

        public HeardLog Log { get; } = new();

        public LiveTokenBroker Broker { get; }
    }

    private sealed class Seed(string token) : IAccessTokenSource
    {
        public string? AccessToken => token;
    }

    /// <summary>Sunwin's auth-stream and C5's stream mint as they answer (C3a.1, V0), each ticket a JWT with its own exp.</summary>
    private sealed class StubUpstream(TimeProvider clock)
    {
        public TimeSpan SunwinLife { get; set; }

        public TimeSpan C5Life { get; set; }

        public string SunwinProvider { get; set; } = "Nanocosmos";

        /// <summary>Hand back the ticket already given, as the upstream may (V0 finding 1).</summary>
        public bool SunwinHandsBack { get; set; }

        public bool SunwinFails { get; set; }

        public Func<int, string>? SunwinToken { get; set; }

        /// <summary>The newest ticket issued under each stream name.</summary>
        public ConcurrentDictionary<string, string> Issued { get; } = new();

        public ConcurrentQueue<(int GameId, int PlatformId, string? Authorization, string? Origin)> SunwinCallsQueue { get; } = new();

        public IReadOnlyList<(int GameId, int PlatformId, string? Authorization, string? Origin)> SunwinCalls => [.. SunwinCallsQueue];

        public ConcurrentQueue<(string GroupId, string StreamId, string Site)> C5CallsQueue { get; } = new();

        public IReadOnlyList<(string GroupId, string StreamId, string Site)> C5Calls => [.. C5CallsQueue];

        public void Clear()
        {
            SunwinCallsQueue.Clear();
            C5CallsQueue.Clear();
        }

        public HttpResponseMessage Sunwin(HttpRequestMessage request)
        {
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            var gameId = body["gameId"]!.GetValue<int>();
            SunwinCallsQueue.Enqueue((gameId, body["platformId"]!.GetValue<int>(), Header(request, "Authorization"), Header(request, "Origin")));
            if (SunwinFails)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            var stream = $"stream-{gameId}";
            var token = SunwinToken?.Invoke(gameId)
                ?? (SunwinHandsBack && Issued.TryGetValue(stream, out var given) ? given : Jwt(clock.GetUtcNow() + SunwinLife));
            Issued[stream] = token;
            return Json(new JsonObject
            {
                ["status"] = 0,
                ["data"] = new JsonObject { ["streamName"] = stream, ["token"] = token, ["provider"] = SunwinProvider },
            });
        }

        public HttpResponseMessage C5(HttpRequestMessage request)
        {
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            var streamId = body["streamId"]!.GetValue<string>();
            C5CallsQueue.Enqueue((body["groupId"]!.GetValue<string>(), streamId, body["site"]!.GetValue<string>()));
            var token = Jwt(clock.GetUtcNow() + C5Life);
            Issued[streamId] = token;
            return Json(new JsonObject { ["success"] = true, ["data"] = new JsonObject { ["token"] = token } });
        }

        private static string? Header(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
    }

    /// <summary>Named HttpClients answered in process: nothing leaves the machine.</summary>
    internal sealed class StubClients : IHttpClientFactory
    {
        private readonly ConcurrentDictionary<string, (Func<HttpRequestMessage, HttpResponseMessage> Answer, Uri? Base)> _answers = new();

        public void Answer(string name, Func<HttpRequestMessage, HttpResponseMessage> answer, Uri? baseAddress = null) =>
            _answers[name] = (answer, baseAddress);

        public HttpClient CreateClient(string name)
        {
            var (answer, baseAddress) = _answers.TryGetValue(name, out var found)
                ? found
                : throw new InvalidOperationException($"No stub for the HttpClient '{name}'.");
            return new HttpClient(new Handler(answer)) { BaseAddress = baseAddress };
        }

        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(answer(request));
        }
    }

    /// <summary>Every line the broker logs, with its exception, formatted.</summary>
    internal sealed class HeardLog : ILogger<LiveTokenBroker>
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception) + (exception is null ? "" : " | " + exception));
    }
}
