using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;

namespace LiveMonitor;

/// <summary>
/// The HITCLUB monitor seed (v.hitclub.dealer — the third live operator). Unlike Sunwin's, HITCLUB's WS auth frame is not a
/// captured blob: it is built straight from the account's access token —
/// <c>[1,"MiniGame2","","",{"agentId":"1","accessToken":&lt;token&gt;,"reconnect":false}]</c> (verified live 2026-11-08). So
/// this seed is just <c>{accessToken, wsUrl}</c>; both live games (Tài Xỉu 1310, Xóc Đĩa 1311) share the one auth frame and
/// socket and differ only in the gateway plugin they subscribe. It re-reads the file in place so an injected/refreshed token
/// is picked up with no restart. It is an <see cref="IFeedSeedSource"/> (the feed) and an <see cref="IAccessTokenSource"/>
/// (the video auth-verify). The token comes from the browser (a captcha login), pushed to <c>POST /api/live/hit-seed</c>.
/// </summary>
public sealed class HitSeedStore : IFeedSeedSource, IAccessTokenSource
{
    private readonly string _seedFile;
    private readonly string _agentId;
    private readonly ILogger<HitSeedStore> _logger;
    private volatile Snapshot _snapshot = Snapshot.Empty;

    public HitSeedStore(string seedDir, string seedFileName, string agentId, ILogger<HitSeedStore> logger)
    {
        _seedFile = Path.Combine(seedDir, seedFileName);
        _agentId = agentId;
        _logger = logger;
        Reload();
    }

    /// <summary>The current access (user) token for the video auth-verify (null until the first seed is read).</summary>
    public string? AccessToken => _snapshot.AccessToken;

    public FeedSeed? Current(int gameId) => _snapshot.Seed;

    public void Reload()
    {
        SeedFile? seed;
        try
        {
            if (!File.Exists(_seedFile))
            {
                return;
            }

            seed = JsonSerializer.Deserialize<SeedFile>(File.ReadAllText(_seedFile));
        }
        catch (Exception ex)
        {
            _logger.LogWarning("HIT monitor: seed re-read failed: {Message}", ex.Message);
            return;
        }

        if (seed is null || string.IsNullOrEmpty(seed.AccessToken) || string.IsNullOrEmpty(seed.WsUrl)
            || !seed.WsUrl.StartsWith("wss://", StringComparison.Ordinal))
        {
            return; // partial/invalid read: keep the last good seed.
        }

        var old = _snapshot;
        var changed = seed.AccessToken != old.AccessToken || seed.WsUrl != old.Seed?.WsUrl;
        if (!changed)
        {
            return;
        }

        var generation = old.Generation + 1;
        var authFrame = BuildAuthFrame(seed.AccessToken, _agentId);
        _snapshot = new Snapshot(seed.AccessToken, new FeedSeed(authFrame, seed.WsUrl, generation), generation);
        if (old.Generation > 0)
        {
            _logger.LogInformation("HIT monitor: seed refreshed (generation {Generation})", generation);
        }
    }

    // [1,"MiniGame2","","",{"agentId":<agentId>,"accessToken":<token>,"reconnect":false}] — the zone-authenticate frame, built
    // from the account token exactly as the client does (no username/password, no signature). agentId is the account's agent
    // prefix: HITCLUB "1", B52 "13" (its accounts and uids are "13_…").
    private static string BuildAuthFrame(string token, string agentId) =>
        JsonSerializer.Serialize(new object[]
        {
            1, "MiniGame2", "", "",
            new AuthBody(agentId, token, false),
        });

    private sealed record AuthBody(
        [property: JsonPropertyName("agentId")] string AgentId,
        [property: JsonPropertyName("accessToken")] string AccessToken,
        [property: JsonPropertyName("reconnect")] bool Reconnect);

    private sealed record Snapshot(string? AccessToken, FeedSeed? Seed, long Generation)
    {
        public static Snapshot Empty { get; } = new(null, null, 0);
    }

    private sealed record SeedFile(
        [property: JsonPropertyName("accessToken")] string? AccessToken,
        [property: JsonPropertyName("wsUrl")] string? WsUrl);
}

/// <summary>Re-reads the HITCLUB seed every few seconds, so an injected/refreshed token is picked up without a restart.</summary>
public sealed class HitSeedReloadService(HitSeedStore store) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(8));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                store.Reload();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping with the host.
        }
    }
}
