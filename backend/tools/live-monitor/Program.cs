using LiveMonitor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

// A lightweight live monitor (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5): runs the real feed + the real auth-stream against the
// Sunwin upstream through the VN proxy, keeps the state in memory, and serves the dashboard + /api/live/state on one Kestrel
// port. No database. It reads its seed (auth frame, WS URLs, access token) from <seed-dir>/seed.json and RE-READS it in
// place, so the relogin refreshing tokens needs no restart and causes no blip. Run:
//   dotnet run --project backend/tools/live-monitor -- --seed-dir=/app/seed --html=<index.html> --port=8899 --proxy=<socks5>

var opts = ParseArgs(args);
var port = int.Parse(opts.GetValueOrDefault("port", "8899"));
var configUrl = opts.GetValueOrDefault("config-url", LiveConfigSource.DefaultUrl);
var brand = opts.GetValueOrDefault("brand", LiveConfigSource.DefaultBrand);
var htmlPath = opts.GetValueOrDefault("html", Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));
var seedDir = opts.GetValueOrDefault("seed-dir", ".");
var seedDir789 = opts.GetValueOrDefault("seed-dir-789", "");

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
builder.Services.AddSingleton<IReadOnlyList<C5GameOptions>>(C5GameOptions.All);
// Mints Dealer-video player URLs on demand (Sunwin 305/306, the 7 C5 games, the 331 phising notice) — see VideoBroker.
builder.Services.AddSingleton<VideoBroker>();
// The isolated ingestion engine (§4): Sunwin (305/306) and C5/StreamingTP (323) each a provider, run independently.
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new SunwinLiveProvider(sp.GetRequiredService<SunwinFeedClient>(), sp.GetRequiredService<IFeedSeedSource>(), games));
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new C5LiveProvider(C5GameOptions.All, sp.GetRequiredService<C5AuthClient>(), sp.GetRequiredService<C5FeedClient>(), sp.GetRequiredService<IAccessTokenSource>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<C5LiveProvider>>()));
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
    builder.Services.AddHostedService(sp => new SeedReloadService(Seed789(sp)));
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
builder.Services.AddHostedService<SeedReloadService>();
builder.Services.AddHostedService<EngineService>();

var app = builder.Build();
app.MapGet("/", () => File.Exists(htmlPath)
    ? Results.Content(File.ReadAllText(htmlPath), "text/html; charset=utf-8")
    : Results.Content("<h1>Live Monitor</h1><p>index.html not found at " + htmlPath + "</p>", "text/html; charset=utf-8"));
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

Console.WriteLine($"== Live monitor on http://localhost:{port}  (seed dir: {seedDir})");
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

namespace LiveMonitor
{
    /// <summary>Runs the isolated live ingestion engine — every provider (Sunwin, C5, …) independently.</summary>
    public sealed class EngineService(LiveIngestionEngine engine) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => engine.RunAsync(stoppingToken);
    }
}
