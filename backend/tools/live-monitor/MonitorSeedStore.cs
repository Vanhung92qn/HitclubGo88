using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;

namespace LiveMonitor;

/// <summary>
/// The monitor's live seed, re-read from <c>seed.json</c> in place as the relogin rewrites it (docs/NHIEM-VU-GAME-LIVESTREAM.md
/// §4.3). It is an <see cref="IFeedSeedSource"/>: when a token refresh changes the file, the per-game <see cref="FeedSeed"/>
/// gets a new generation and the running feed reconnects on the fresh token — no container restart, no blip. It also holds
/// the current access token for the video auth-stream. The token is account-scoped, so one auth frame drives both games.
/// A partial or invalid read keeps the last good seed (the relogin promotes <c>seed.json</c> atomically, but never blank a
/// working feed on a bad read).
/// </summary>
public sealed class MonitorSeedStore : IFeedSeedSource, IAccessTokenSource
{
    private readonly string _seedFile;
    private readonly ILogger<MonitorSeedStore> _logger;
    private readonly int _txGameId;
    private readonly int _xdGameId;
    private volatile Snapshot _snapshot = Snapshot.Empty;

    // The two type-1 game ids this seed answers for. Default is the Sunwin operator (305 Tài Xỉu, 306 Xóc Đĩa); a second
    // operator (789Club) seeds its own feeds under its own ids (e.g. 1305/1306) from its own seed dir, fully isolated.
    public MonitorSeedStore(string seedDir, ILogger<MonitorSeedStore> logger, int txGameId = 305, int xdGameId = 306)
    {
        _seedFile = Path.Combine(seedDir, "seed.json");
        _logger = logger;
        _txGameId = txGameId;
        _xdGameId = xdGameId;
        Reload();
    }

    /// <summary>The current access token for the video auth-stream (null until the first seed is read).</summary>
    public string? AccessToken => _snapshot.AccessToken;

    public FeedSeed? Current(int gameId) =>
        gameId == _txGameId ? _snapshot.TaiXiu
        : gameId == _xdGameId ? _snapshot.XocDia
        : null;

    /// <summary>Re-reads <c>seed.json</c>. Bumps the generation only when the token actually changed; keeps the last good seed on any bad read.</summary>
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
            _logger.LogWarning("Live monitor: seed re-read failed: {Message}", ex.Message);
            return;
        }

        if (seed is null || string.IsNullOrEmpty(seed.AuthFrame) || string.IsNullOrEmpty(seed.TxUrl)
            || !seed.AuthFrame.StartsWith("[1,", StringComparison.Ordinal) || !seed.TxUrl.Contains("token=", StringComparison.Ordinal))
        {
            return; // partial/invalid read (e.g. mid-write): keep the last good seed.
        }

        var old = _snapshot;
        var xdUrl = string.IsNullOrEmpty(seed.XdUrl) ? seed.TxUrl : seed.XdUrl;
        var changed = seed.AuthFrame != old.RawFrame || seed.TxUrl != old.RawTx || xdUrl != old.RawXd;
        var generation = changed ? old.Generation + 1 : old.Generation;
        _snapshot = new Snapshot(
            seed.AccessToken,
            new FeedSeed(seed.AuthFrame, seed.TxUrl, generation),
            new FeedSeed(seed.AuthFrame, xdUrl, generation),
            seed.AuthFrame, seed.TxUrl, xdUrl, generation);

        if (changed && old.Generation > 0)
        {
            _logger.LogInformation("Live monitor: seed refreshed (generation {Generation})", generation);
        }
    }

    private sealed record Snapshot(string? AccessToken, FeedSeed? TaiXiu, FeedSeed? XocDia,
        string RawFrame, string RawTx, string RawXd, long Generation)
    {
        public static Snapshot Empty { get; } = new(null, null, null, "", "", "", 0);
    }

    private sealed record SeedFile(
        [property: JsonPropertyName("accessToken")] string? AccessToken,
        [property: JsonPropertyName("authFrame")] string? AuthFrame,
        [property: JsonPropertyName("txUrl")] string? TxUrl,
        [property: JsonPropertyName("xdUrl")] string? XdUrl);
}

/// <summary>Re-reads the seed file every few seconds, so a token refresh written by the relogin is picked up without a restart.</summary>
public sealed class SeedReloadService(MonitorSeedStore store) : BackgroundService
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
