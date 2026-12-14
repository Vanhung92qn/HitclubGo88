using System.Text.Json;
using LiveMonitor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Hit;
using Platform.Infrastructure.Games.Live.Volta;

// A lightweight live monitor (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5): runs the real feed + the real auth-stream against the
// Sunwin upstream through the VN proxy, keeps the state in memory, and serves the dashboard + /api/live/state on one Kestrel
// port. No database — except, with --sunwin-from-db, a read-only look at the round mirror (below). It reads its seed (auth
// frame, WS URLs, access token) from <seed-dir>/seed.json and RE-READS it in place, so the relogin refreshing tokens needs no
// restart and causes no blip. Run:
//   dotnet run --project backend/tools/live-monitor -- --seed-dir=/app/seed --html=<index.html> --port=8899 --proxy=<socks5>

var opts = ParseArgs(args);
var port = int.Parse(opts.GetValueOrDefault("port", "8899"));
var configUrl = opts.GetValueOrDefault("config-url", LiveConfigSource.DefaultUrl);
var brand = opts.GetValueOrDefault("brand", LiveConfigSource.DefaultBrand);
var htmlPath = opts.GetValueOrDefault("html", Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));
var seedDir = opts.GetValueOrDefault("seed-dir", ".");
var seedDir789 = opts.GetValueOrDefault("seed-dir-789", "");
// The third operator, HITCLUB (v.hitclub.dealer). Enabled only when its seed dir is given; the user token is pushed to
// POST /api/live/hit-seed (guarded by hit-inject-key) after a captcha login, and the feed/video run off it.
var seedDirHit = opts.GetValueOrDefault("seed-dir-hit", "");
var hitSiteKey = opts.GetValueOrDefault("hit-site-key", "3550581795");
// --hit-frames-dir=<dir> (off by default; HITCLUB 1310/1311 only, never B52): the HITCLUB feed also writes the raw round frames
// around jackpot rounds, token and account id masked, to <dir>/hit-frames-<game>.jsonl — at most 5 jackpot rounds a game and
// 5 MB a file, then it stops (docs/cong/THIET-KE-LIVE-DOI-B.md §7 measurement 8). A write that fails is logged; the feed goes on.
var hitFramesDir = opts.GetValueOrDefault("hit-frames-dir", "");
// The fourth operator, B52 (play.b52r.club) — the SAME Cocos 2.1.3 client and readable array-envelope protocol as HITCLUB,
// on a different brand backend (weskb5gams.net / genesockezlyfeapy.com), a fully isolated feed under game ids 1320/1321.
var seedDirB52 = opts.GetValueOrDefault("seed-dir-b52", "");
var b52SiteKey = opts.GetValueOrDefault("b52-site-key", "1370443343");

// --sunwin-from-db (docs/THIET-KE-LIVE.md §4.7 (a); positive sense, off by default): the worker is the ONLY holder of the seed's
// Sunwin socket — Sunwin feeds game frames to the newest socket of a token only, so a second one here would mute it — and the
// monitor opens none for 305/306: their tiles are read back from game.live_round as the monitor's own read-only role
// (live_monitor_reader, V355). The connection string comes ONLY from the LIVE_MONITOR_DB environment (a mode-600 env file on the
// VPS): never an argument (process listings), never a log. Asked for without it, the monitor refuses to start — falling back to
// a socket of its own would mute the worker. The video of 305/306 is unchanged (auth-stream is HTTP, not the feed socket).
var sunwinFromDb = opts.TryGetValue("sunwin-from-db", out var fromDbFlag) && !string.Equals(fromDbFlag, "false", StringComparison.OrdinalIgnoreCase);
NpgsqlDataSource? roundMirror = null;
if (sunwinFromDb)
{
    var mirrorConnection = Environment.GetEnvironmentVariable("LIVE_MONITOR_DB");
    if (string.IsNullOrWhiteSpace(mirrorConnection))
    {
        Console.Error.WriteLine("== --sunwin-from-db needs LIVE_MONITOR_DB (the monitor's read-only connection string); refusing to start rather than open a Sunwin socket of its own.");
        return 2;
    }

    try
    {
        // At most 2 connections: the role's CONNECTION LIMIT is 3, and one poller needs one.
        roundMirror = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(mirrorConnection) { ApplicationName = "live-monitor", MaxPoolSize = 2 }.ConnectionString);
    }
    catch (ArgumentException)
    {
        Console.Error.WriteLine("== LIVE_MONITOR_DB is not a valid connection string; refusing to start.");
        return 2;
    }
}

// Both live games; the auth frame and WS URLs come from the seed (account-scoped, re-read live), the plugin is fixed.
var games = new List<LiveOptions.FeedGameOptions>
{
    new() { GameId = 305, Plugin = "TaiXiuLivestreamPlugin" },
    new() { GameId = 306, Plugin = "ShakeDiskLivestreamPlugin" },
};

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(c => { c.TimestampFormat = "HH:mm:ss "; c.SingleLine = true; }).SetMinimumLevel(opts.ContainsKey("debug") ? LogLevel.Debug : LogLevel.Information);
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var proxy = SunwinProxy.From(opts.GetValueOrDefault("proxy"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(proxy);
// The resolver + its refresher keep the current web domain fresh (§6): auth-stream Origin and the iframe player base both
// follow it, so when Sunwin rotates its domain the monitor adapts with no restart.
builder.Services.AddLiveConfigResolver(new LiveConfigSource(configUrl, brand, TimeSpan.FromMinutes(3)));
builder.Services.AddSingleton(sp => new MonitorSeedStore(seedDir, sp.GetRequiredService<ILogger<MonitorSeedStore>>()));
builder.Services.AddSingleton<IFeedSeedSource>(sp => sp.GetRequiredService<MonitorSeedStore>());
builder.Services.AddSingleton<IAccessTokenSource>(sp => sp.GetRequiredService<MonitorSeedStore>());
builder.Services.AddSingleton<MonitorStore>();
builder.Services.AddSingleton<ILiveRoundStore>(sp => sp.GetRequiredService<MonitorStore>());
builder.Services.AddSingleton<SunwinAuthClient>();
builder.Services.AddSingleton<SunwinFeedClient>();
builder.Services.AddSingleton<C5AuthClient>();
builder.Services.AddSingleton<C5FeedClient>();
builder.Services.AddSingleton<C5VideoClient>();
// Two MORE C5/TechPlay live tables, shown on THIS MONITOR ONLY — deliberately NOT added to the shared C5GameOptions.All, so
// the Api/Worker/GameHost are untouched (these are dashboard tiles, not implemented games): Baccarat Long Bảo (gid 328, table
// 77779) and Roulette (gid 435, table 77886). Data socket + Nanocosmos video config lifted verbatim from the Sunwin client
// bundles (Client/assets/c5_baccaratlongbao/.../C5BCRLLB_Define.ts, c5-roullet/.../C5RoulletConfig.ts), verified live 2026-11-17
// (feed + stream-token mint). Any of the five shared streamingtp gateways serves either table; Roulette's client gameId is the
// long lctp_ form, and neither table has a jackpot.
var c5Games = new List<C5GameOptions>(C5GameOptions.All)
{
    new(328, "C5-BaccaratLongBao", "77779", "bacca_77779", "wss://baccarat-api.streamingtp.com/ws", C5GameOptions.All[0].GetTokenUrl,
        "XpjSI-Tct8l", "7d6aab0a-8306-4449-9b81-276d8ed046dd", "internal/livestream_page/c5_bcrlivelongbao_withautoplay_01w_s.html", true),
    new(435, "C5-Roulette", "77886", "lctp_roulette_77886", "wss://api.streamingtp.com/ws", C5GameOptions.All[0].GetTokenUrl,
        "XpjSI-LixfJ", "76073bcb-65cb-492b-ac9c-4592c2ff95f5", "internal/livestream_page/c5_roullet_withautoplay_1_s.html", true),
};
builder.Services.AddSingleton<IReadOnlyList<C5GameOptions>>(c5Games);
// Mints Dealer-video player URLs on demand (Sunwin 305/306, the 7 C5 games, the 331 phising notice) — see VideoBroker.
builder.Services.AddSingleton<VideoBroker>();
// The isolated ingestion engine (§4): Sunwin (305/306) and C5/StreamingTP (323) each a provider, run independently. Sunwin is
// EITHER the monitor's own socket OR, with --sunwin-from-db, the round mirror the worker writes — never both (§4.7).
if (roundMirror is null)
{
    builder.Services.AddSingleton<ILiveStreamProvider>(sp => new SunwinLiveProvider(sp.GetRequiredService<SunwinFeedClient>(), sp.GetRequiredService<IFeedSeedSource>(), games));
}
else
{
    var mirror = roundMirror;
    builder.Services.AddSingleton<ILiveStreamProvider>(sp => new SunwinDatabaseProvider(
        new LiveRoundSnapshotReader(mirror), sp.GetRequiredService<MonitorStore>(), games.Select(g => g.GameId).ToList(),
        sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<SunwinDatabaseProvider>>()));
}
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new C5LiveProvider(c5Games, sp.GetRequiredService<C5AuthClient>(), sp.GetRequiredService<C5FeedClient>(), sp.GetRequiredService<IAccessTokenSource>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<C5LiveProvider>>()));
// Volta (Bóng Đá Ảo MD5) — one more live tile (gid 313), a REST poller (no WebSocket, no video pulled): it shows each match
// (teams + the 1-0 result + MD5 — public game data) and hands the viewer the provider's OWN player page for the current
// clip (iuvtr.sb21.net), same model as the other operators' tiles. Reuses the Sunwin access token to mint its own token, so
// its tile goes live once the monitor is logged in. Isolated under LiveIngestionEngine. Shares the VN proxy.
builder.Services.AddSingleton<VoltaLiveState>();
builder.Services.AddSingleton<VoltaFeedClient>();
builder.Services.AddSingleton<VoltaFeedWebSocket>();
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new VoltaLiveProvider(
    VoltaLiveOptions.Default, sp.GetRequiredService<VoltaFeedClient>(), sp.GetRequiredService<VoltaFeedWebSocket>(),
    sp.GetRequiredService<IAccessTokenSource>(), sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILogger<VoltaLiveProvider>>()));
builder.Services.AddHttpClient(VoltaFeedClient.DefaultClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
}).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
// Volta S (volta_balance, gid 325) — a SECOND, separate Volta tile beside gid 313: its own sb21 server (wss://novoba.sb21.net),
// a token-authenticated setting, and a binary {"1":type,"3":data} wire. Reuses the gid-313 token mint + "live-volta" HttpClient
// + VN proxy; isolated under LiveIngestionEngine (a failure here never touches the gid-313 Volta or any other feed). Verified
// live 2026-11-16.
builder.Services.AddSingleton<VoltaBalanceLiveState>();
builder.Services.AddSingleton<VoltaBalanceFeedClient>();
builder.Services.AddSingleton<VoltaBalanceFeedWebSocket>();
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new VoltaBalanceLiveProvider(
    VoltaBalanceLiveOptions.Default, sp.GetRequiredService<VoltaFeedClient>(), sp.GetRequiredService<VoltaBalanceFeedClient>(),
    sp.GetRequiredService<VoltaBalanceFeedWebSocket>(), sp.GetRequiredService<IAccessTokenSource>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<VoltaBalanceLiveProvider>>()));
// The 789Club backup operator (atpman.net) — the SAME type-1 protocol as Sunwin, a fully isolated second feed under game
// ids 1305/1306 (= Sunwin id + 1000). Enabled only when its own seed dir is given (--seed-dir-789); its own relogin writes
// a separate seed.json there (the varder4dev account), re-read live like Sunwin's. It writes rounds straight into the shared
// MonitorStore under 1305/1306, so the dashboard draws one "· 789" tile per game — failover at a glance when Sunwin is in
// maintenance. No video yet (a verified follow-up); the tile shows the live round data. It shares the VN proxy.
if (!string.IsNullOrEmpty(seedDir789))
{
    MonitorSeedStore? seed789 = null;
    LiveConfigResolver? resolver789 = null;
    MonitorSeedStore Seed789(IServiceProvider sp) => seed789 ??=
        new MonitorSeedStore(seedDir789, sp.GetRequiredService<ILogger<MonitorSeedStore>>(), txGameId: 1305, xdGameId: 1306);
    LiveConfigResolver Resolver789(IServiceProvider sp)
    {
        if (resolver789 is not null) { return resolver789; }
        resolver789 = new LiveConfigResolver(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<LiveConfigResolver>>());
        // The 789 web origin the feed's WS expects, and the 789 Nanocosmos player pages (both on play.789club.voting; the
        // .club iFrame domain does not resolve). Fixed — 789 does not rotate its domain like Sunwin.
        resolver789.Seed(new LiveConfig("https://play.789club.voting", "https://play.789club.voting",
            "internal/livestream_page/taixiulive_789_withautoplay_07w.html",
            "internal/livestream_page/xocdialive_789_withautoplay_07w.html"));
        return resolver789;
    }
    var games789 = new List<LiveOptions.FeedGameOptions>
    {
        new() { GameId = 1305, Plugin = "TaiXiuLivestreamPlugin" },
        new() { GameId = 1306, Plugin = "ShakeDiskLivestreamPlugin" },
    };
    builder.Services.AddSingleton<ILiveStreamProvider>(sp =>
    {
        var feed789 = new SunwinFeedClient(sp.GetRequiredService<ILiveRoundStore>(), proxy, Resolver789(sp), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<SunwinFeedClient>>());
        return new SunwinLiveProvider(feed789, Seed789(sp), games789);
    });
    // A plain IHostedService singleton, NOT AddHostedService — see the note at the Sunwin reloader below: AddHostedService
    // de-duplicates SeedReloadService by type, so the two seed stores must each register their reloader without de-dup.
    builder.Services.AddSingleton<IHostedService>(sp => new SeedReloadService(Seed789(sp)));
    // The 789 video operator the VideoBroker uses for 1305/1306: offset 1000, its own resolver + auth client (atpman
    // "live-789") + token source (the same 789 seed), so the Nanocosmos video mints exactly as Sunwin's does.
    builder.Services.AddSingleton<VideoOperator>(sp => new VideoOperator(1000,
        Resolver789(sp),
        new SunwinAuthClient(sp.GetRequiredService<IHttpClientFactory>(), Resolver789(sp), "live-789"),
        Seed789(sp)));
    builder.Services.AddHttpClient("live-789", client =>
    {
        client.BaseAddress = new Uri("https://api100.atpman.net");
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
    }).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
}
// The HITCLUB operator (v.hitclub.dealer) — the SAME readable array-envelope protocol as Sunwin, on hytsocesk.com, a fully
// isolated third feed under game ids 1310 (Tài Xỉu Live) / 1311 (Xóc Đĩa Live). Enabled only with --seed-dir-hit. Its seed
// is just the user token (hit-seed.json), from which the auth frame is built; the feed and the Nanocosmos video both use it.
if (!string.IsNullOrEmpty(seedDirHit))
{
    const string hitOrigin = "https://v.hitclub.dealer";
    HitSeedStore? hitSeed = null;
    HitSeedStore HitSeed(IServiceProvider sp) => hitSeed ??= new HitSeedStore(seedDirHit, "hit-seed.json", "1", sp.GetRequiredService<ILogger<HitSeedStore>>());
    var hitGames = new List<HitGame> { HitGame.TaiXiu(1310, hitOrigin), HitGame.XocDia(1311, hitOrigin) };
    builder.Services.AddSingleton<ILiveStreamProvider>(sp =>
    {
        var recorder = string.IsNullOrEmpty(hitFramesDir) ? null
            : new HitFrameRecorder(hitFramesDir, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<HitFrameRecorder>>());
        var feedHit = new HitFeedClient(sp.GetRequiredService<ILiveRoundStore>(), proxy, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<HitFeedClient>>(), recorder);
        return new HitLiveProvider(feedHit, HitSeed(sp), hitGames);
    });
    // Plain IHostedService singleton (NOT AddHostedService — that de-duplicates reloaders by type; see the Sunwin reloader
    // note below). Re-reads hit-seed.json so an injected/refreshed token is picked up with no restart.
    builder.Services.AddSingleton<IHostedService>(sp => new HitSeedReloadService(HitSeed(sp)));
    // The HITCLUB video operator the VideoBroker uses for 1310/1311: its own auth-verify (authenstreamapi.hytsocesk.com)
    // and the same seed's user token. Nanocosmos (bintu); popup-only (domain+IP-bound), so the viewer's browser plays it.
    builder.Services.AddSingleton<HitVideoOperator>(sp => new HitVideoOperator(1310, 1311,
        new HitAuthClient(sp.GetRequiredService<IHttpClientFactory>(), hitSiteKey, hitOrigin, "https://authenstreamapi.hytsocesk.com/api/v4/auth/verify"),
        HitSeed(sp), "taixiulivepre.html", "xocdialive.html"));
    builder.Services.AddHttpClient(HitAuthClient.ClientName, client =>
    {
        client.BaseAddress = new Uri("https://authenstreamapi.hytsocesk.com");
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
    }).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
}
// The B52 operator (play.b52r.club) — the SAME readable array-envelope protocol as HITCLUB, on the weskb5gams.net brand
// backend, a fully isolated fourth feed under game ids 1320 (Tài Xỉu Live) / 1321 (Xóc Đĩa Live). Different dealers (DORIS…)
// and session sequence from HITCLUB, so it is NOT a duplicate. Its live socket is wss://minylivebodergs.weskb5gams.net/
// websocket_live, zone MiniGame2; its TX gateway is "taixiu_chanle_live_gateway_plugin" (the only difference from HITCLUB's).
if (!string.IsNullOrEmpty(seedDirB52))
{
    const string b52Origin = "https://play.b52r.club";
    const string b52ClientName = "live-b52";
    HitSeedStore? b52Seed = null;
    HitSeedStore B52Seed(IServiceProvider sp) => b52Seed ??= new HitSeedStore(seedDirB52, "b52-seed.json", "13", sp.GetRequiredService<ILogger<HitSeedStore>>());
    var b52Games = new List<HitGame> { HitGame.TaiXiu(1320, b52Origin, "taixiu_chanle_live_gateway_plugin"), HitGame.XocDia(1321, b52Origin) };
    builder.Services.AddSingleton<ILiveStreamProvider>(sp =>
    {
        var feedB52 = new HitFeedClient(sp.GetRequiredService<ILiveRoundStore>(), proxy, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<HitFeedClient>>());
        return new HitLiveProvider(feedB52, B52Seed(sp), b52Games);
    });
    // Plain IHostedService singleton (NOT AddHostedService — that de-duplicates reloaders by type, so each seed store must
    // register its own reloader without de-dup). Re-reads b52-seed.json so an injected/refreshed token is picked up live.
    builder.Services.AddSingleton<IHostedService>(sp => new HitSeedReloadService(B52Seed(sp)));
    // The B52 video operator for 1320/1321: its own auth-verify (authenstreamapi.genesockezlyfeapy.com), site key and player
    // pages (taixiulive_v2 / xocdiablive_v2). Nanocosmos; popup-only like HITCLUB.
    builder.Services.AddSingleton<HitVideoOperator>(sp => new HitVideoOperator(1320, 1321,
        new HitAuthClient(sp.GetRequiredService<IHttpClientFactory>(), b52SiteKey, b52Origin, "https://authenstreamapi.genesockezlyfeapy.com/api/v4/auth/verify", b52ClientName),
        B52Seed(sp), "taixiulive_v2.html", "xocdiablive_v2.html", GameCodePrefix: "098-"));
    builder.Services.AddHttpClient(b52ClientName, client =>
    {
        client.BaseAddress = new Uri("https://authenstreamapi.genesockezlyfeapy.com");
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
    }).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
}
builder.Services.AddSingleton<LiveIngestionEngine>();
builder.Services.AddHttpClient(SunwinAuthClient.ClientName, client =>
{
    client.BaseAddress = new Uri("https://api100.azhkthg1.net");
    client.Timeout = TimeSpan.FromSeconds(20);
    // Origin/Referer are stamped per request by SunwinAuthClient from the resolver (the web domain rotates, §6).
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
}).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
builder.Services.AddHttpClient(C5AuthClient.ClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
}).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
// Reload the Sunwin seed. NOTE: both AddHostedService<T>() and AddHostedService(factory) register the IHostedService via
// TryAddEnumerable, which DE-DUPLICATES by implementation type. With the 789 reloader (same SeedReloadService type) already
// registered above, a second AddHostedService<SeedReloadService>() here is SILENTLY dropped — the Sunwin seed then never
// re-reads, its video access token freezes at startup and expires, and auth-stream answers 500 ("Đang kết nối video" on the
// Sunwin Tài Xỉu/Xóc Đĩa tiles) until the next full relogin. Register both reloaders as plain IHostedService singletons
// (ServiceCollection.Add, no de-dup) so every seed store always has its own running reloader.
builder.Services.AddSingleton<IHostedService>(sp => new SeedReloadService(sp.GetRequiredService<MonitorSeedStore>()));
builder.Services.AddHostedService<EngineService>();

// HK79 Xóc Đĩa Live (tile 1340): a plain public-REST feed (no seed/login), polled straight from the VPS. The obfuscated API
// subdomain can rotate, so it is overridable with --hk79-base. Registered as a plain singleton (its ctor takes the base URL).
var hk79Base = opts.GetValueOrDefault("hk79-base", "https://fsrt877mp4kl.app6868.shop");
builder.Services.AddSingleton<IHostedService>(sp => new Hk79Feed(sp.GetRequiredService<MonitorStore>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<Hk79Feed>>(), hk79Base));

var app = builder.Build();
app.UseWebSockets();

// SXXBet Xóc Đĩa (1330) FLV relay: the upstream FLV-over-WS (v-wsc.intsxxb.net) only serves a VN IP with an intsxxb Origin,
// so the dashboard can't play it directly (it's cross-origin + the viewer may not be VN). The monitor (VN proxy) connects
// upstream with that Origin and pipes the bytes to the dashboard's mpegts.js over this same-origin socket. One upstream
// connection per viewer (fine for a private monitor); the stream is fresh from its FLV header each time.
app.MapGet("/api/live/sxx-flv", async (HttpContext ctx, MonitorStore store, SunwinProxy proxy) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    // ?gid= picks which SXX table's stream to relay (1330..1335); default to Xóc Đĩa (1330) for the original single-table URL.
    var gid = int.TryParse(ctx.Request.Query["gid"], out var g) && g is >= 1330 and <= 1335 ? g : 1330;
    var upstreamUrl = store.SxxVideo(gid);
    if (string.IsNullOrEmpty(upstreamUrl) || !upstreamUrl.StartsWith("wss://", StringComparison.Ordinal))
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return;
    }

    using var client = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    using var up = new System.Net.WebSockets.ClientWebSocket();
    up.Options.SetRequestHeader("Origin", "https://www.intsxxb.net");
    up.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    if (proxy.Proxy is not null)
    {
        up.Options.Proxy = proxy.Proxy;
    }

    try
    {
        await up.ConnectAsync(new Uri(upstreamUrl), ctx.RequestAborted).ConfigureAwait(false);
    }
    catch (Exception)
    {
        try { await client.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.EndpointUnavailable, "upstream", CancellationToken.None).ConfigureAwait(false); } catch (Exception) { }
        return;
    }

    var buffer = new byte[64 * 1024];
    try
    {
        while (up.State == System.Net.WebSockets.WebSocketState.Open && client.State == System.Net.WebSockets.WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
        {
            var received = await up.ReceiveAsync(buffer, ctx.RequestAborted).ConfigureAwait(false);
            if (received.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
            {
                break;
            }

            await client.SendAsync(new ArraySegment<byte>(buffer, 0, received.Count), System.Net.WebSockets.WebSocketMessageType.Binary, received.EndOfMessage, ctx.RequestAborted).ConfigureAwait(false);
        }
    }
    catch (Exception)
    {
        // viewer left or upstream dropped
    }
    finally
    {
        try { await up.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false); } catch (Exception) { }
    }
});
app.MapGet("/", (HttpContext ctx) =>
{
    // Always revalidate: the dashboard HTML is redeployed often, and a browser caching the old copy would run stale JS
    // (e.g. an old video player that can't reach a new relay), so no-store keeps every load on the current page.
    ctx.Response.Headers.CacheControl = "no-store, must-revalidate";
    return File.Exists(htmlPath)
        ? Results.Content(File.ReadAllText(htmlPath), "text/html; charset=utf-8")
        : Results.Content("<h1>Live Monitor</h1><p>index.html not found at " + htmlPath + "</p>", "text/html; charset=utf-8");
});
app.MapGet("/api/live/state", (MonitorStore store) => Results.Json(store.BuildState()));

// The dashboard's video iframe loads this stable per-game URL; we mint a fresh upstream player URL (fresh token) and
// redirect to it. Stable src = an already-connected player never reloads (no blip), yet every page load gets a fresh token
// — which matters because the C5 video token lives only ~5 minutes. On a miss (not logged in / mint failed) show a small
// "reconnecting" page inside the frame instead of the browser's error page.
const string videoReconnecting = "<!doctype html><meta charset=\"utf-8\"><body style=\"margin:0;background:#0b0d14;color:#aeb4c6;font:13px system-ui,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh\">Đang kết nối video…</body>";
app.MapGet("/api/live/video/{gid:int}", async (int gid, VideoBroker broker, HttpContext ctx) =>
{
    var url = await broker.ResolvePlayerUrlAsync(gid, ctx.RequestAborted).ConfigureAwait(false);
    return url is null
        ? Results.Content(videoReconnecting, "text/html; charset=utf-8")
        : Results.Redirect(url);
});

// Our own Nanocosmos player page, served from our domain for the type-1 streams whose operator page is broken. The 789Club
// Tài Xỉu page (taixiulive_789_withautoplay_07w.html) has a bug — `videoEl.onplaying = () => videoEl.style.opacity = "0"` —
// that hides a perfectly live stream the moment it plays (its Xóc Đĩa page is fine). We can't patch their page, so the
// VideoBroker points 789 video at this page instead: same stream name + Nanocosmos JWT (not origin-bound, verified playing
// from this origin), same bintu config, but the video stays visible, fills the tile, and self-heals (reloads for a fresh
// token if the stream stalls > 30 s). stream-name and jwtoken come in the query, exactly as the operator pages read them.
const string livePlayerHtml = """
<!doctype html>
<html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no,viewport-fit=cover">
<title>Live</title><style>
html,body{width:100vw;height:100vh;margin:0;padding:0;background:#000;overflow:hidden}
#playerDiv{width:100%;height:100%;position:relative;overflow:hidden;display:block;background:#000}
#h5live-playerDiv{width:100%;height:100%;object-fit:cover;opacity:1}
#sound{position:absolute;left:50%;top:50%;width:64px;height:64px;transform:translate(-50%,-50%);cursor:pointer;z-index:5;display:none}
#msg{position:absolute;inset:0;display:flex;align-items:center;justify-content:center;color:#aeb4c6;font:13px system-ui,sans-serif;z-index:4}
</style></head><body scroll="no" style="overflow:hidden">
<div id="playerDiv" style="overflow:hidden;position:relative;display:block">
<video id="h5live-playerDiv" playsinline autoplay muted></video>
</div>
<svg id="sound" viewBox="0 0 24 24"><path d="M3 9v6h4l5 5V4L7 9H3z" fill="#2196f3"/><path d="M14 8.5c1.4 1.2 1.4 6 0 7.2" fill="none" stroke="#2196f3" stroke-width="1.6"/><line x1="4" y1="3" x2="21" y2="21" stroke="#e53935" stroke-width="2.2"/></svg>
<div id="msg">Đang kết nối video…</div>
<script>
(function(){
  var p=new URLSearchParams(location.search),streamName=p.get('stream-name'),jwtoken=p.get('jwtoken');
  var soundEl=document.getElementById('sound'),msgEl=document.getElementById('msg');
  var muted=true,lastTime=-1,stalls=0,reloaded=false;
  function reloadOnce(){if(reloaded)return;reloaded=true;location.reload();}
  if(!streamName||!jwtoken){msgEl.textContent='Thiếu tham số video';return;}
  function entry(i){return {index:i,label:'s'+i,h5live:{rtmp:{url:'rtmp://bintu-splay.nanocosmos.de/splay',streamname:streamName},server:{websocket:'wss://bintu-h5live-secure.nanocosmos.de/h5live/authstream',hls:'https://bintu-h5live-secure.nanocosmos.de/h5live/authhttp/playlist.m3u8'},security:{jwtoken:jwtoken}}};}
  var config={source:{entries:[entry(0)],options:{adaption:{rule:'none'},switch:{method:'server',pauseOnError:false,forcePlay:true,timeout:10,fastStart:true}},startIndex:0},
    playback:{autoplay:true,automute:true,muted:true,faststart:true},
    style:{displayMutedAutoplay:false,controls:false,fullScreenControl:false,interactive:false},
    events:{onPlay:function(){msgEl.style.display='none';soundEl.style.display=muted?'block':'none';},onError:function(){}}};
  function start(){if(!window.NanoPlayer){return;}try{new NanoPlayer('playerDiv').setup(config).then(function(){},function(){setTimeout(reloadOnce,3000);});}catch(e){setTimeout(reloadOnce,3000);}}
  var s=document.createElement('script');s.src='/nanoplayer.4.min.js';
  s.onload=function(){setTimeout(start,200);};s.onerror=function(){msgEl.textContent='Đang kết nối video…';};document.head.appendChild(s);
  document.body.addEventListener('click',function(){var v=document.getElementById('h5live-playerDiv');if(!v)return;muted=!muted;v.muted=muted;soundEl.style.display=muted?'block':'none';if(!muted){v.play&&v.play().catch(function(){});}});
  setInterval(function(){var v=document.getElementById('h5live-playerDiv');if(v&&!v.paused&&v.currentTime>lastTime+0.05){lastTime=v.currentTime;stalls=0;}else{if(++stalls>=6)reloadOnce();}},5000);
})();
</script></body></html>
""";
app.MapGet("/live-player", () => Results.Content(livePlayerHtml, "text/html; charset=utf-8"));

// The nanoStream H5Live player SDK, SELF-HOSTED next to the binary (/app/nanoplayer.4.min.js). The /live-player page used to
// pull it from the 789 operator's web domain (play.789club.voting), which the operator rotates/blocks like every other live
// domain — when it went dead the player hung at "Đang kết nối video…" though the stream (bintu-*.nanocosmos.de) was fine. The
// stream playback already talks to nanocosmos directly, so serving the SDK from our own origin removes the last operator-domain
// dependency: 789 (and any /live-player stream) survives a 789 web-domain rotation. The file ships beside LiveMonitor.
var nanoPlayerPath = Path.Combine(AppContext.BaseDirectory, "nanoplayer.4.min.js");
var nanoPlayerJs = File.Exists(nanoPlayerPath) ? await File.ReadAllBytesAsync(nanoPlayerPath) : null;
app.MapGet("/nanoplayer.4.min.js", (HttpContext c) =>
{
    if (nanoPlayerJs is null) return Results.NotFound();
    c.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Bytes(nanoPlayerJs, "application/javascript; charset=utf-8");
});

// Operator token injection (docs/NHIEM-VU-GAME-LIVESTREAM.md): HITCLUB (1310/1311) and B52 (1320/1321) logins need a human
// captcha, so their tokens cannot be refreshed headlessly like Sunwin. After a captcha login the operator page pushes its
// user token here; that operator's feed and video run off it, and the page re-pushes when the token rolls. No shared key: the
// token IS the credential — we accept it only if the operator's own auth-verify mints a stream for it (so only a real account
// token is written), then save it to the seed file the store hot-reads. CORS-open so the cross-origin push is allowed. One
// handler, picked per operator by its Tài Xỉu game id (the two operators' tokens even carry different prefixes: 1- vs 13-).
if (!string.IsNullOrEmpty(seedDirHit))
{
    app.MapMethods("/api/live/hit-seed", ["POST", "OPTIONS"], (HttpContext ctx, IEnumerable<HitVideoOperator> hitOps) =>
        InjectOperatorSeedAsync(ctx, hitOps.FirstOrDefault(o => o.TaiXiuGameId == 1310), "1-", "wss://mynisketgw.hytsocesk.com/websocket", seedDirHit, "hit-seed.json"));
}
if (!string.IsNullOrEmpty(seedDirB52))
{
    app.MapMethods("/api/live/b52-seed", ["POST", "OPTIONS"], (HttpContext ctx, IEnumerable<HitVideoOperator> hitOps) =>
        InjectOperatorSeedAsync(ctx, hitOps.FirstOrDefault(o => o.TaiXiuGameId == 1320), "13-", "wss://minylivebodergs.weskb5gams.net/websocket_live", seedDirB52, "b52-seed.json"));
}

// TEMP capture aid (SXXBet, play.sxxbet.fun): SXXBet IP-blocks non-VN clients from live games, so the protocol must be
// captured from a VPS-side headless browser (VN proxy). This stashes the session/creds the browser pushes (browser → VPS,
// never through the agent) to seed-sxx/sxx-seed.json so that capture can log in. Not part of the committed feed — removed
// once the real (validated) feed is built, or if SXXBet is dropped.
app.MapMethods("/api/live/sxx-seed", ["POST", "OPTIONS"], async (HttpContext ctx) =>
{
    ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
    ctx.Response.Headers["Access-Control-Allow-Headers"] = "content-type";
    ctx.Response.Headers["Access-Control-Allow-Methods"] = "POST, OPTIONS";
    if (HttpMethods.IsOptions(ctx.Request.Method))
    {
        return Results.NoContent();
    }

    string raw;
    using (var reader = new StreamReader(ctx.Request.Body))
    {
        raw = await reader.ReadToEndAsync(ctx.RequestAborted).ConfigureAwait(false);
    }

    if (string.IsNullOrWhiteSpace(raw) || raw.Length > 60000)
    {
        return Results.BadRequest(new { error = "body" });
    }

    const string dir = "/app/seed-sxx";
    Directory.CreateDirectory(dir);
    var tmp = Path.Combine(dir, "sxx-seed.json.tmp");
    var dst = Path.Combine(dir, "sxx-seed.json");
    await File.WriteAllTextAsync(tmp, raw, ctx.RequestAborted).ConfigureAwait(false);
    File.Move(tmp, dst, overwrite: true);
    return Results.Ok(new { ok = true });
});

// SXXBet Xóc Đĩa Live (gid 1330) rounds, pushed by the standalone collector (collect-sxx.js — a headless browser on the VPS
// that logs into SXXBet, enters AllBet table 297 = VXD001, and decodes the 4-coin result). Server-to-server on the docker
// network, so no CORS. "count" opens a round (betting), "result" settles it with the red-coin count (parity → Chẵn/Lẻ).
app.MapMethods("/api/live/sxx-round", ["POST", "OPTIONS"], async (HttpContext ctx, MonitorStore store, TimeProvider time) =>
{
    if (HttpMethods.IsOptions(ctx.Request.Method))
    {
        return Results.NoContent();
    }

    SxxRound? r;
    try
    {
        r = await ctx.Request.ReadFromJsonAsync<SxxRound>(ctx.RequestAborted).ConfigureAwait(false);
    }
    catch (Exception)
    {
        return Results.BadRequest();
    }

    if (r is null)
    {
        return Results.BadRequest();
    }

    // The dashboard tile this event belongs to (1330..1335 = the six SXX live tables); default to Xóc Đĩa for old payloads.
    var tile = r.Tile is int tt and >= 1330 and <= 1335 ? tt : 1330;
    var now = time.GetUtcNow();

    // "video" carries the live FLV URL (no round id); the others are round events keyed by the AllBet game id.
    if (r.K == "video")
    {
        if (!string.IsNullOrWhiteSpace(r.Url) && r.Url.StartsWith("wss://", StringComparison.Ordinal) && r.Url.Length < 400)
        {
            store.SetSxxVideo(tile, r.Url);
        }

        return Results.Ok(new { ok = true });
    }

    if (string.IsNullOrWhiteSpace(r.Gid) || !long.TryParse(r.Gid, out var sid))
    {
        return Results.BadRequest();
    }

    if (r.K == "count")
    {
        var closeAt = r.Left is int l and > 0 ? now.AddSeconds(l) : (DateTimeOffset?)null;
        await store.OpenAsync(tile, sid, now, closeAt, r.Total is int t and > 0 ? t * 1000 : null, false, r.Dealer, ctx.RequestAborted).ConfigureAwait(false);
    }
    else if (r.K == "result")
    {
        // Baccarat/Sicbo/Rồng Hổ: the collector sends the formatted label (Text/Chip). Xóc Đĩa (old payloads): red-coin count.
        if (!string.IsNullOrEmpty(r.Text))
        {
            store.SettleLabel(tile, sid, string.IsNullOrEmpty(r.Chip) ? r.Text : r.Chip, r.Text, now);
        }
        else if (r.Reds is int reds)
        {
            await store.SettleAsync(tile, sid, reds.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, null, false, now, ctx.RequestAborted).ConfigureAwait(false);
        }
    }

    return Results.Ok(new { ok = true });
});

Console.WriteLine($"== Live monitor on http://localhost:{port}  (seed dir: {seedDir})");
if (!string.IsNullOrEmpty(seedDirHit) && !string.IsNullOrEmpty(hitFramesDir))
{
    Console.WriteLine($"== HITCLUB frame recorder on: {hitFramesDir} (jackpot rounds, masked; stops at its caps)");
}
await app.RunAsync();
return 0;

static Dictionary<string, string> ParseArgs(string[] args)
{
    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var a in args)
    {
        if (!a.StartsWith("--", StringComparison.Ordinal)) continue;
        var body = a[2..];
        var eq = body.IndexOf('=', StringComparison.Ordinal);
        if (eq < 0) map[body] = "true"; else map[body[..eq]] = body[(eq + 1)..];
    }
    return map;
}

// Validate-and-write for a hytsocesk-family operator's token push (HITCLUB /api/live/hit-seed, B52 /api/live/b52-seed): accept
// the token only if the operator's own auth-verify mints a stream for it, then write {accessToken, wsUrl} atomically to the
// seed file the store hot-reads. The token prefix and default WS URL are per operator; nothing writes a junk seed.
static async Task<IResult> InjectOperatorSeedAsync(HttpContext ctx, HitVideoOperator? op, string prefix, string defaultWsUrl, string seedDir, string fileName)
{
    ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
    ctx.Response.Headers["Access-Control-Allow-Headers"] = "content-type";
    ctx.Response.Headers["Access-Control-Allow-Methods"] = "POST, OPTIONS";
    if (HttpMethods.IsOptions(ctx.Request.Method))
    {
        return Results.NoContent();
    }

    HitInjection? body;
    try
    {
        body = await ctx.Request.ReadFromJsonAsync<HitInjection>(ctx.RequestAborted).ConfigureAwait(false);
    }
    catch (Exception)
    {
        return Results.BadRequest(new { error = "bad json" });
    }

    var token = body?.Token?.Trim();
    if (string.IsNullOrEmpty(token) || !token.StartsWith(prefix, StringComparison.Ordinal) || token.Length is < 8 or > 128)
    {
        return Results.BadRequest(new { error = $"token required ({prefix}…)" });
    }

    if (op is null)
    {
        return Results.NotFound();
    }

    try
    {
        await op.Auth.VerifyAsync(token, op.VerifyCodeFor("tx"), ctx.RequestAborted).ConfigureAwait(false);
    }
    catch (Exception)
    {
        return Results.Json(new { error = "token did not verify" }, statusCode: StatusCodes.Status401Unauthorized);
    }

    var wsUrl = string.IsNullOrWhiteSpace(body!.WsUrl) ? defaultWsUrl : body.WsUrl!.Trim();
    Directory.CreateDirectory(seedDir);
    var tmp = Path.Combine(seedDir, fileName + ".tmp");
    var dst = Path.Combine(seedDir, fileName);
    await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(new { accessToken = token, wsUrl }), ctx.RequestAborted).ConfigureAwait(false);
    File.Move(tmp, dst, overwrite: true);
    return Results.Ok(new { ok = true });
}

namespace LiveMonitor
{
    /// <summary>Runs the isolated live ingestion engine — every provider (Sunwin, C5, …) independently.</summary>
    public sealed class EngineService(LiveIngestionEngine engine) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => engine.RunAsync(stoppingToken);
    }

    /// <summary>The body of POST /api/live/hit-seed: the HITCLUB user token the page pushed (and optionally the socket URL).</summary>
    public sealed record HitInjection(string? Token, string? WsUrl);

    /// <summary>The body of POST /api/live/sxx-round from the SXXBet collector: a round event for one of the six AllBet live
    /// tables. <c>Tile</c> is the dashboard tile (1330..1335); <c>Gid</c> is the AllBet game id (a long as a string).
    /// <c>K</c> is "count" (round open, optional <c>Left</c>/<c>Total</c> seconds), "result" (settled — <c>Text</c>/<c>Chip</c>
    /// are the formatted label, or <c>Reds</c> for an old Xóc Đĩa payload), or "video" (the table's FLV <c>Url</c>).</summary>
    public sealed record SxxRound(string? K, int? Tile, string? Gid, int? Reds, string? Chip, string? Text, int? Left, int? Total, string? Dealer, string? Url);
}
