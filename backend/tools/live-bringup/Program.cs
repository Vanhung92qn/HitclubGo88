using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;

// A manual bring-up probe for the Live lane (docs/NHIEM-VU-GAME-LIVESTREAM.md §4, Pha A/B). Runs the REAL auth client and
// feed client against the real upstream and prints what it gets - no database. Run from a machine with an allowed IP.
//
//   dotnet run --project backend/tools/live-bringup -- \
//       --refresh=<refreshToken> --device=<deviceId> \
//       --auth-tx=<path to auth-tx.json> --auth-xd=<path to auth-xd.json> --seconds=90
//
// Any subset works: give --refresh/--device to probe Pha A (the broker's HTTP), give --auth-tx/--auth-xd to probe Pha B
// (the feed's WebSocket). Secrets are passed in here, never embedded.

var options = ParseArgs(args);
var baseUrl = options.GetValueOrDefault("base", "https://api100.azhkthg1.net");
var origin = options.GetValueOrDefault("origin", "https://web.sunwin.airforce");
var platformId = int.Parse(options.GetValueOrDefault("platform", "4"));
var seconds = int.Parse(options.GetValueOrDefault("seconds", "90"));

var proxy = Platform.Infrastructure.Games.Live.SunwinProxy.From(options.GetValueOrDefault("proxy"));
Console.WriteLine($"== proxy: {(proxy.Proxy is null ? "none (direct)" : options.GetValueOrDefault("proxy"))}");

var services = new ServiceCollection();
services.AddLogging(b => b.AddSimpleConsole(c => { c.TimestampFormat = "HH:mm:ss "; c.SingleLine = true; }).SetMinimumLevel(LogLevel.Information));
services.AddSingleton(TimeProvider.System);
services.AddSingleton(proxy);
services.AddSingleton<ILiveRoundStore, ConsoleRoundStore>();
// The probe pins the origin it was given (seeded below), so it registers the resolver but not the background refresher.
services.AddSingleton<LiveConfigResolver>();
services.AddSingleton<SunwinAuthClient>();
services.AddSingleton<SunwinFeedClient>();
services.AddHttpClient(SunwinAuthClient.ClientName, client =>
{
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(20);
    // Origin/Referer are stamped per request by SunwinAuthClient from the resolver (seeded with --origin above).
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
    client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
}).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null });

using var provider = services.BuildServiceProvider();
using var stopping = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping.Cancel(); };

// Either resolve the CURRENT web domain from the operator's config (--config-url, proving the §6 resolver end to end and
// reporting the domain the system would use right now), or pin the --origin given. The rest of the probe uses that origin.
var resolver = provider.GetRequiredService<LiveConfigResolver>();
var configUrl = options.GetValueOrDefault("config-url");
if (!string.IsNullOrWhiteSpace(configUrl))
{
    var brand = options.GetValueOrDefault("brand", LiveConfigSource.DefaultBrand);
    Console.WriteLine($"\n[resolve] fetching {configUrl} (brand {brand}) ...");
    await resolver.RefreshAsync(configUrl, brand, stopping.Token);
    var resolved = resolver.Current;
    origin = resolved.WebOrigin;
    Console.WriteLine($"[resolve] web domain = {resolved.WebOrigin}");
    Console.WriteLine($"[resolve] tx player  = {resolved.WebBase}/{resolved.TaiXiuPlayerPath}");
    Console.WriteLine($"[resolve] xd player  = {resolved.WebBase}/{resolved.XocDiaPlayerPath}");
}
else
{
    resolver.Seed(LiveConfig.FromOrigin(origin));
}

Console.WriteLine($"== Live bring-up probe == base={baseUrl} origin={origin} platform={platformId}");

// -------- Pha A: the broker's HTTP (refresh + auth-stream) --------
var refresh = options.GetValueOrDefault("refresh");
var device = options.GetValueOrDefault("device");
var access = options.GetValueOrDefault("access");

// Read the tokens straight from a captured Playwright storage-state.json, so no credential passes through the shell.
var storage = options.GetValueOrDefault("storage");
if (!string.IsNullOrWhiteSpace(storage))
{
    var local = ReadStorage(storage);
    access ??= local.GetValueOrDefault("user_token");
    refresh ??= local.GetValueOrDefault("refresh_token");
    device ??= local.GetValueOrDefault("deviceID");
    Console.WriteLine($"[storage] loaded user_token={(local.ContainsKey("user_token") ? "yes" : "no")} refresh_token={(local.ContainsKey("refresh_token") ? "yes" : "no")} deviceID={(local.ContainsKey("deviceID") ? "yes" : "no")}");
}

var auth = provider.GetRequiredService<SunwinAuthClient>();

// Attempt the refresh whenever its inputs are present (a diagnostic of the broker's refresh path); if no access token was
// given, use the refreshed one for the auth-stream below.
if (!string.IsNullOrWhiteSpace(refresh) && !string.IsNullOrWhiteSpace(device))
{
    try
    {
        Console.WriteLine("\n[Pha A] refreshing the access token ...");
        var refreshed = await auth.RefreshAccessTokenAsync(refresh, device, platformId, stopping.Token);
        Console.WriteLine($"[Pha A] refresh OK access token = {Mask(refreshed.AccessToken)} (rotated refresh: {refreshed.RotatedRefreshToken is not null})");
        if (string.IsNullOrWhiteSpace(access))
        {
            access = refreshed.AccessToken;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[Pha A] refresh FAILED: {ex.Message}");
    }
}

if (!string.IsNullOrWhiteSpace(access))
{
    Console.WriteLine($"\n[Pha A] auth-stream with access token {Mask(access)} ...");
    foreach (var gameId in new[] { 305, 306 })
    {
        try
        {
            var ticket = await auth.AuthStreamAsync(access, gameId, platformId, stopping.Token);
            Console.WriteLine($"[Pha A] auth-stream game {gameId}: provider={ticket.Provider} stream={ticket.StreamName} domain={JwtClaim(ticket.Token, "domain")} token={Mask(ticket.Token)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Pha A] auth-stream game {gameId} FAILED: {ex.Message}");
        }
    }
}
else
{
    Console.WriteLine("\n[Pha A] skipped (give --access=<token>, or --refresh=<token> --device=<id>).");
}

// -------- Pha B: the feed's WebSocket (305, 306) --------
var feedGames = new List<LiveOptions.FeedGameOptions>();
AddFeed(feedGames, options, "auth-tx", 305, options.GetValueOrDefault("ws-tx", "wss://ws-taixiu-ls.azhkthg1.com/websocket"), "TaiXiuLivestreamPlugin");
AddFeed(feedGames, options, "auth-xd", 306, options.GetValueOrDefault("ws-xd", "wss://ws-xocdia-ls.azhkthg1.com/websocket"), "ShakeDiskLivestreamPlugin");

if (feedGames.Count > 0)
{
    var feed = provider.GetRequiredService<SunwinFeedClient>();
    using var feedWindow = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
    feedWindow.CancelAfter(TimeSpan.FromSeconds(seconds));
    Console.WriteLine($"\n[Pha B] feeding {feedGames.Count} game(s) for {seconds}s (Ctrl+C to stop early) ...");
    var seedSource = new StaticFeedSeedSource(feedGames.ToDictionary(g => g.GameId, g => new FeedSeed(g.AuthFrame, g.WsUrl, 0)));
    var tasks = feedGames.Select(g => feed.RunAsync(g, seedSource, feedWindow.Token)).ToArray();
    try
    {
        await Task.WhenAll(tasks);
    }
    catch (OperationCanceledException)
    {
        // The window elapsed or Ctrl+C: expected.
    }
    Console.WriteLine("[Pha B] feed window ended.");
}
else
{
    Console.WriteLine("\n[Pha B] skipped (no --auth-tx/--auth-xd).");
}

Console.WriteLine("\n== Done ==");
return 0;

static void AddFeed(List<LiveOptions.FeedGameOptions> feeds, Dictionary<string, string> opts, string key, int gameId, string wsUrl, string plugin)
{
    var path = opts.GetValueOrDefault(key);
    if (string.IsNullOrWhiteSpace(path))
    {
        return;
    }

    var frame = File.ReadAllText(path).Trim();
    if (frame.Length == 0)
    {
        Console.WriteLine($"[Pha B] {key}: file '{path}' is empty, skipping game {gameId}.");
        return;
    }

    feeds.Add(new LiveOptions.FeedGameOptions { GameId = gameId, WsUrl = wsUrl, Plugin = plugin, AuthFrame = frame });
}

static Dictionary<string, string> ParseArgs(string[] args)
{
    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var arg in args)
    {
        if (!arg.StartsWith("--", StringComparison.Ordinal))
        {
            continue;
        }

        var body = arg[2..];
        var eq = body.IndexOf('=', StringComparison.Ordinal);
        if (eq < 0)
        {
            map[body] = "true";
        }
        else
        {
            map[body[..eq]] = body[(eq + 1)..];
        }
    }

    return map;
}

static string Mask(string value) =>
    value.Length <= 12 ? "***" : $"{value[..6]}…{value[^4..]} (len {value.Length})";

// Reads one claim from a JWT's payload without verifying it — just to see what the token is scoped to (e.g. its domain).
static string JwtClaim(string jwt, string claim)
{
    try
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2)
        {
            return "?";
        }

        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        using var doc = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(payload));
        return doc.RootElement.TryGetProperty(claim, out var v) ? v.ToString() : "(none)";
    }
    catch
    {
        return "?";
    }
}

static Dictionary<string, string> ReadStorage(string path)
{
    var map = new Dictionary<string, string>(StringComparer.Ordinal);
    using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
    if (!document.RootElement.TryGetProperty("origins", out var origins))
    {
        return map;
    }

    foreach (var origin in origins.EnumerateArray())
    {
        if (!origin.TryGetProperty("localStorage", out var items))
        {
            continue;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("name", out var name) && item.TryGetProperty("value", out var value))
            {
                map[name.GetString() ?? ""] = value.GetString() ?? "";
            }
        }
    }

    return map;
}

/// <summary>An <see cref="ILiveRoundStore"/> that prints what the feed would write, so the probe needs no database.</summary>
internal sealed class ConsoleRoundStore : ILiveRoundStore
{
    public Task OpenAsync(int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet, bool isJackpot, string? dealerName, CancellationToken cancellationToken)
    {
        Console.WriteLine($"  [OPEN ] game {gameId} session {sessionId}  window {betOpenAt:HH:mm:ss}->{betCloseAt:HH:mm:ss} ({timeBet}s) dealer={dealerName} jackpot={isJackpot}");
        return Task.CompletedTask;
    }

    public Task<LiveSettleOutcome> SettleAsync(int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult, string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken)
    {
        Console.WriteLine($"  [RESULT] game {gameId} session {sessionId}  raw=\"{resultRaw}\" parsed={resultJson ?? "(none)"} betType={betTypeResult} jackpot={isJackpot}");
        return Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
    }
}
