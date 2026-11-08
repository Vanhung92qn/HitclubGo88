using System.Text.Json;
using LiveMonitor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Hit;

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
// The third operator, HITCLUB (v.hitclub.dealer). Enabled only when its seed dir is given; the user token is pushed to
// POST /api/live/hit-seed (guarded by hit-inject-key) after a captcha login, and the feed/video run off it.
var seedDirHit = opts.GetValueOrDefault("seed-dir-hit", "");
var hitSiteKey = opts.GetValueOrDefault("hit-site-key", "3550581795");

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
    HitSeedStore? hitSeed = null;
    HitSeedStore HitSeed(IServiceProvider sp) => hitSeed ??= new HitSeedStore(seedDirHit, sp.GetRequiredService<ILogger<HitSeedStore>>());
    var hitGames = new List<HitGame> { HitGame.TaiXiu(1310), HitGame.XocDia(1311) };
    builder.Services.AddSingleton<ILiveStreamProvider>(sp =>
    {
        var feedHit = new HitFeedClient(sp.GetRequiredService<ILiveRoundStore>(), proxy, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<HitFeedClient>>());
        return new HitLiveProvider(feedHit, HitSeed(sp), hitGames);
    });
    // Plain IHostedService singleton (NOT AddHostedService — that de-duplicates reloaders by type; see the Sunwin reloader
    // note below). Re-reads hit-seed.json so an injected/refreshed token is picked up with no restart.
    builder.Services.AddSingleton<IHostedService>(sp => new HitSeedReloadService(HitSeed(sp)));
    // The HITCLUB video operator the VideoBroker uses for 1310/1311: its own auth-verify (authenstreamapi.hytsocesk.com)
    // and the same seed's user token. Nanocosmos (bintu), so the /live-player page plays it.
    builder.Services.AddSingleton<HitVideoOperator>(sp => new HitVideoOperator(1310, 1311,
        new HitAuthClient(sp.GetRequiredService<IHttpClientFactory>(), hitSiteKey), HitSeed(sp)));
    builder.Services.AddHttpClient(HitAuthClient.ClientName, client =>
    {
        client.BaseAddress = new Uri("https://authenstreamapi.hytsocesk.com");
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
  var s=document.createElement('script');s.src='https://play.789club.voting/internal/livestream_page/nanoplayer.4.min.js?20210225';
  s.onload=function(){setTimeout(start,200);};s.onerror=function(){msgEl.textContent='Đang kết nối video…';};document.head.appendChild(s);
  document.body.addEventListener('click',function(){var v=document.getElementById('h5live-playerDiv');if(!v)return;muted=!muted;v.muted=muted;soundEl.style.display=muted?'block':'none';if(!muted){v.play&&v.play().catch(function(){});}});
  setInterval(function(){var v=document.getElementById('h5live-playerDiv');if(v&&!v.paused&&v.currentTime>lastTime+0.05){lastTime=v.currentTime;stalls=0;}else{if(++stalls>=6)reloadOnce();}},5000);
})();
</script></body></html>
""";
app.MapGet("/live-player", () => Results.Content(livePlayerHtml, "text/html; charset=utf-8"));

// HITCLUB token injection (docs/NHIEM-VU-GAME-LIVESTREAM.md): HITCLUB's login needs a human captcha, so its token cannot be
// refreshed headlessly like Sunwin. Instead, after a captcha login the HITCLUB page (v.hitclub.dealer) pushes its user token
// here; the HITCLUB feed and video then run off it, and the page re-pushes when the token rolls. No shared key: the token
// IS the credential — we accept it only if HITCLUB's own auth-verify mints a stream for it (so only a real account token is
// written), then save it to hit-seed.json, which HitSeedStore hot-reads. CORS-open so the cross-origin push is allowed.
if (!string.IsNullOrEmpty(seedDirHit))
{
    app.MapMethods("/api/live/hit-seed", ["POST", "OPTIONS"], async (HttpContext ctx, IEnumerable<HitVideoOperator> hitOps) =>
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
        if (string.IsNullOrEmpty(token) || !token.StartsWith("1-", StringComparison.Ordinal) || token.Length is < 8 or > 128)
        {
            return Results.BadRequest(new { error = "token required (1-…)" });
        }

        // Prove the token is a real HITCLUB account token by minting a stream for it; a bogus token cannot, so nothing
        // writes a junk seed that would break the feed.
        var op = hitOps.FirstOrDefault();
        if (op is null)
        {
            return Results.NotFound();
        }

        try
        {
            await op.Auth.VerifyAsync(token, "tx", ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return Results.Json(new { error = "token did not verify" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var wsUrl = string.IsNullOrWhiteSpace(body!.WsUrl) ? "wss://mynisketgw.hytsocesk.com/websocket" : body.WsUrl!.Trim();
        Directory.CreateDirectory(seedDirHit);
        var tmp = Path.Combine(seedDirHit, "hit-seed.json.tmp");
        var dst = Path.Combine(seedDirHit, "hit-seed.json");
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(new { accessToken = token, wsUrl }), ctx.RequestAborted).ConfigureAwait(false);
        File.Move(tmp, dst, overwrite: true);
        return Results.Ok(new { ok = true });
    });
}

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

    /// <summary>The body of POST /api/live/hit-seed: the HITCLUB user token the page pushed (and optionally the socket URL).</summary>
    public sealed record HitInjection(string? Token, string? WsUrl);
}
