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
builder.Services.AddSingleton(new MonitorRuntime(games));
// The isolated ingestion engine (§4): Sunwin (305/306) and C5/StreamingTP (323) each a provider, run independently.
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new SunwinLiveProvider(sp.GetRequiredService<SunwinFeedClient>(), sp.GetRequiredService<IFeedSeedSource>(), games));
builder.Services.AddSingleton<ILiveStreamProvider>(sp => new C5LiveProvider([C5GameOptions.BauCua], sp.GetRequiredService<C5AuthClient>(), sp.GetRequiredService<C5FeedClient>(), sp.GetRequiredService<IAccessTokenSource>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<C5LiveProvider>>()));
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
builder.Services.AddHostedService<VideoService>();

var app = builder.Build();
app.MapGet("/", () => File.Exists(htmlPath)
    ? Results.Content(File.ReadAllText(htmlPath), "text/html; charset=utf-8")
    : Results.Content("<h1>Live Monitor</h1><p>index.html not found at " + htmlPath + "</p>", "text/html; charset=utf-8"));
app.MapGet("/api/live/state", (MonitorStore store) => Results.Json(store.BuildState()));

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
    /// <summary>The monitor's runtime seed: the feeds to run (their auth frames and WS URLs come from the seed store).</summary>
    public sealed record MonitorRuntime(IReadOnlyList<LiveOptions.FeedGameOptions> Games);

    /// <summary>Runs the isolated live ingestion engine — every provider (Sunwin, C5, …) independently.</summary>
    public sealed class EngineService(LiveIngestionEngine engine) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => engine.RunAsync(stoppingToken);
    }

    /// <summary>
    /// Keeps each game's video ticket fresh via auth-stream, reading the access token from the seed store. It re-fetches
    /// when the token changes (a refresh) or after a cap well inside the ticket's ~30-minute life, so the dashboard's iframe
    /// reloads only when it must.
    /// </summary>
    public sealed class VideoService(MonitorRuntime runtime, SunwinAuthClient auth, MonitorStore store, MonitorSeedStore seeds, TimeProvider time, ILogger<VideoService> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var lastToken = "";
            var lastFetch = DateTimeOffset.MinValue;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), time);
            do
            {
                var token = seeds.AccessToken;
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                if (token == lastToken && time.GetUtcNow() - lastFetch < TimeSpan.FromMinutes(18))
                {
                    continue; // the ticket is still fresh and the token has not changed — avoid a needless iframe reload.
                }

                var allOk = true;
                foreach (var game in runtime.Games)
                {
                    try
                    {
                        var ticket = await auth.AuthStreamAsync(token, game.GameId, 4, stoppingToken).ConfigureAwait(false);
                        store.SetVideo(game.GameId, ticket.Provider, ticket.StreamName, ticket.Token);
                        logger.LogInformation("Live monitor: video ticket for game {GameId} (stream {Stream}, {Provider})", game.GameId, ticket.StreamName, ticket.Provider);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                    {
                        allOk = false;
                        logger.LogWarning("Live monitor: could not fetch video ticket for game {GameId}: {Message}", game.GameId, ex.Message);
                    }
                }

                if (allOk)
                {
                    lastToken = token;
                    lastFetch = time.GetUtcNow();
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
    }
}
