using LiveMonitor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;

// A lightweight live monitor (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5): runs the real feed + the real auth-stream against the
// Sunwin upstream from a machine with an allowed VN IP, keeps the state in memory, and serves the dashboard + /api/live/state
// on one Kestrel port. No database. Run:
//   dotnet run --project backend/tools/live-monitor -- \
//     --storage=<storage-state.json> --auth-tx=<auth-tx.json> --ws-tx=<full ws url> \
//     --auth-xd=<auth-xd.json> --ws-xd=<full ws url> --html=<path to index.html> --port=8899

var opts = ParseArgs(args);
var port = int.Parse(opts.GetValueOrDefault("port", "8899"));
var configUrl = opts.GetValueOrDefault("config-url", LiveConfigSource.DefaultUrl);
var brand = opts.GetValueOrDefault("brand", LiveConfigSource.DefaultBrand);
var htmlPath = opts.GetValueOrDefault("html", Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));
var accessToken = opts.GetValueOrDefault("access") ?? ReadStorageValue(opts.GetValueOrDefault("storage"), "user_token");

var games = new List<LiveOptions.FeedGameOptions>();
AddGame(games, opts, "auth-tx", "ws-tx", 305, "wss://ws-taixiu-ls.azhkthg1.com/websocket", "TaiXiuLivestreamPlugin");
AddGame(games, opts, "auth-xd", "ws-xd", 306, "wss://ws-xocdia-ls.azhkthg1.com/websocket", "ShakeDiskLivestreamPlugin");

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
builder.Services.AddSingleton<MonitorStore>();
builder.Services.AddSingleton<ILiveRoundStore>(sp => sp.GetRequiredService<MonitorStore>());
builder.Services.AddSingleton<SunwinAuthClient>();
builder.Services.AddSingleton<SunwinFeedClient>();
builder.Services.AddSingleton(new MonitorRuntime(accessToken, games));
builder.Services.AddHttpClient(SunwinAuthClient.ClientName, client =>
{
    client.BaseAddress = new Uri("https://api100.azhkthg1.net");
    client.Timeout = TimeSpan.FromSeconds(20);
    // Origin/Referer are stamped per request by SunwinAuthClient from the resolver (the web domain rotates, §6).
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
}).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });
builder.Services.AddHostedService<FeedService>();
builder.Services.AddHostedService<VideoService>();

var app = builder.Build();
app.MapGet("/", () => File.Exists(htmlPath)
    ? Results.Content(File.ReadAllText(htmlPath), "text/html; charset=utf-8")
    : Results.Content("<h1>Live Monitor</h1><p>index.html not found at " + htmlPath + "</p>", "text/html; charset=utf-8"));
app.MapGet("/api/live/state", (MonitorStore store) => Results.Json(store.BuildState()));

Console.WriteLine($"== Live monitor on http://localhost:{port}  (games: {string.Join(", ", games.Select(g => g.GameId))}; access token: {(string.IsNullOrEmpty(accessToken) ? "none" : "yes")})");
await app.RunAsync();
return 0;

static void AddGame(List<LiveOptions.FeedGameOptions> games, Dictionary<string, string> opts, string authKey, string wsKey, int gameId, string wsDefault, string plugin)
{
    var authPath = opts.GetValueOrDefault(authKey);
    if (string.IsNullOrWhiteSpace(authPath) || !File.Exists(authPath))
    {
        return;
    }

    var frame = File.ReadAllText(authPath).Trim();
    if (frame.Length == 0)
    {
        return;
    }

    games.Add(new LiveOptions.FeedGameOptions { GameId = gameId, WsUrl = opts.GetValueOrDefault(wsKey, wsDefault), Plugin = plugin, AuthFrame = frame });
}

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

static string? ReadStorageValue(string? path, string name)
{
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
    if (!doc.RootElement.TryGetProperty("origins", out var origins)) return null;
    foreach (var o in origins.EnumerateArray())
    {
        if (!o.TryGetProperty("localStorage", out var items)) continue;
        foreach (var it in items.EnumerateArray())
        {
            if (it.TryGetProperty("name", out var n) && n.GetString() == name && it.TryGetProperty("value", out var v))
                return v.GetString();
        }
    }
    return null;
}

namespace LiveMonitor
{
    /// <summary>The monitor's runtime seed: the access token for auth-stream, and the feeds to run.</summary>
    public sealed record MonitorRuntime(string? AccessToken, IReadOnlyList<LiveOptions.FeedGameOptions> Games);

    /// <summary>Runs one live feed per seeded game, writing rounds into the <see cref="MonitorStore"/>.</summary>
    public sealed class FeedService(MonitorRuntime runtime, SunwinFeedClient feed, ILogger<FeedService> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (runtime.Games.Count == 0)
            {
                logger.LogWarning("Live monitor: no game feed seeded (give --auth-tx/--auth-xd).");
                return;
            }

            await Task.WhenAll(runtime.Games.Select(g => feed.RunAsync(g, stoppingToken))).ConfigureAwait(false);
        }
    }

    /// <summary>Keeps each game's video ticket fresh via auth-stream (on start, then every 20 minutes).</summary>
    public sealed class VideoService(MonitorRuntime runtime, SunwinAuthClient auth, MonitorStore store, ILogger<VideoService> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (string.IsNullOrWhiteSpace(runtime.AccessToken))
            {
                logger.LogWarning("Live monitor: no access token (give --storage or --access); video tickets cannot be fetched.");
                return;
            }

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(20));
            do
            {
                foreach (var game in runtime.Games)
                {
                    try
                    {
                        var ticket = await auth.AuthStreamAsync(runtime.AccessToken!, game.GameId, 4, stoppingToken).ConfigureAwait(false);
                        store.SetVideo(game.GameId, ticket.Provider, ticket.StreamName, ticket.Token);
                        logger.LogInformation("Live monitor: video ticket for game {GameId} (stream {Stream}, {Provider})", game.GameId, ticket.StreamName, ticket.Provider);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Live monitor: could not fetch video ticket for game {GameId}: {Message}", game.GameId, ex.Message);
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
    }
}
