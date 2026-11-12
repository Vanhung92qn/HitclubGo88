using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveMonitor;

/// <summary>
/// HK79 (hk79xseo.com) Xóc Đĩa Live feed → tile 1340. Unlike the Cocos/AllBet operators, HK79 is a .NET web backend whose
/// round data is plain PUBLIC REST (no auth, no geo/CF block, reachable straight from the VPS), so we just poll it: the
/// sessions list gives the current round (status BETTING / BETTING_CLOSED, with its betting-close/auto-close times) and the
/// settled ones (redCount 0..4 → Chẵn/Lẻ by parity, the same result model as the other Xóc Đĩa tiles). The video is the
/// operator's own makes.live player, embedded by the dashboard as an iframe (its URL comes from the live-game-streams endpoint).
/// </summary>
public sealed class Hk79Feed : BackgroundService
{
    private const int Gid = 1340;

    private readonly MonitorStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<Hk79Feed> _log;
    private readonly string _base;
    private readonly HttpClient _http;

    private string? _lastSettled;
    private string? _lastOpen;

    public Hk79Feed(MonitorStore store, TimeProvider time, ILogger<Hk79Feed> log, string baseUrl)
    {
        _store = store;
        _time = time;
        _log = log;
        _base = baseUrl.TrimEnd('/');
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.LogInformation("HK79 feed polling {Base}", _base);
        await RefreshStreamAsync(stoppingToken).ConfigureAwait(false);
        var lastStream = _time.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogDebug(e, "HK79 poll failed");
            }

            if (_time.GetUtcNow() - lastStream > TimeSpan.FromMinutes(2))
            {
                await RefreshStreamAsync(stoppingToken).ConfigureAwait(false);
                lastStream = _time.GetUtcNow();
            }

            try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RefreshStreamAsync(CancellationToken ct)
    {
        try
        {
            var s = await _http.GetFromJsonAsync<StreamInfo>($"{_base}/api/live-game-streams/xoc-dia", ct).ConfigureAwait(false);
            if (s is { IsActive: true, StreamUrl: { Length: > 0 } url })
            {
                _store.SetHk79Stream(url);
            }
        }
        catch (Exception)
        {
            // keep the last known stream URL
        }
    }

    private async Task PollAsync(CancellationToken ct)
    {
        var page = await _http.GetFromJsonAsync<SessionPage>($"{_base}/api/xoc-dia/sessions?page=1&pageSize=3", ct).ConfigureAwait(false);
        if (page?.Items is not { Count: > 0 })
        {
            return;
        }

        var now = _time.GetUtcNow();

        // Settle the newest round that has a result we have not emitted yet (its parity gives Chẵn/Lẻ).
        var settled = page.Items.FirstOrDefault(i => i is { Status: "SETTLED", RedCount: not null });
        if (settled is not null && settled.SessionCode != _lastSettled)
        {
            _lastSettled = settled.SessionCode;
            var red = settled.RedCount!.Value;
            _store.SettleLabel(Gid, Sid(settled.SessionCode), red.ToString(CultureInfo.InvariantCulture), $"{red} đỏ · {(red % 2 == 0 ? "Chẵn" : "Lẻ")}", settled.SettledAt ?? now);
        }

        // Open the newest round still in progress (betting or betting-closed), for the live session + countdown.
        var open = page.Items.FirstOrDefault(i => i.Status != "SETTLED");
        if (open is not null && open.SessionCode != _lastOpen)
        {
            _lastOpen = open.SessionCode;
            var closeAt = open.AutoCloseAt ?? open.BettingClosedAt;
            await _store.OpenAsync(Gid, Sid(open.SessionCode), open.CreatedAt ?? now, closeAt, open.BettingDurationSeconds is int d and > 0 ? d * 1000 : null, false, null, ct).ConfigureAwait(false);
        }
    }

    // The session id for the store: the digits of the session code (e.g. "XD1794224872" → 1794224872).
    private static long Sid(string? code)
    {
        if (string.IsNullOrEmpty(code)) return 0;
        var digits = new string(code.Where(char.IsDigit).ToArray());
        return long.TryParse(digits, out var v) ? v : 0;
    }

    private sealed record StreamInfo(
        [property: JsonPropertyName("streamUrl")] string? StreamUrl,
        [property: JsonPropertyName("isActive")] bool IsActive);

    private sealed record SessionPage(
        [property: JsonPropertyName("items")] List<SessionItem>? Items);

    private sealed record SessionItem(
        [property: JsonPropertyName("sessionCode")] string? SessionCode,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("redCount")] int? RedCount,
        [property: JsonPropertyName("whiteCount")] int? WhiteCount,
        [property: JsonPropertyName("createdAt")] DateTimeOffset? CreatedAt,
        [property: JsonPropertyName("bettingClosedAt")] DateTimeOffset? BettingClosedAt,
        [property: JsonPropertyName("autoCloseAt")] DateTimeOffset? AutoCloseAt,
        [property: JsonPropertyName("settledAt")] DateTimeOffset? SettledAt,
        [property: JsonPropertyName("bettingDurationSeconds")] int? BettingDurationSeconds);
}
