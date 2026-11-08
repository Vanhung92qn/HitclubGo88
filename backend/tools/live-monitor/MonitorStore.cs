using System.Collections.Concurrent;
using System.Globalization;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

namespace LiveMonitor;

/// <summary>
/// The monitor's in-memory live state (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5). It is an <see cref="ILiveRoundStore"/>, so the
/// real feed writes its rounds straight here - no database. The dashboard reads <see cref="BuildState"/> as JSON. Liveness is
/// taken from how fresh the last round event is (rounds arrive every ~30 s; nothing recent means the feed is not alive).
/// </summary>
public sealed class MonitorStore(TimeProvider time, LiveConfigResolver resolver) : ILiveRoundStore
{
    private const int HistoryKept = 24;
    private const int StaleSeconds = 90;

    private readonly ConcurrentDictionary<int, Game> _games = new();

    private Game GameOf(int gameId) => _games.GetOrAdd(gameId, id => new Game(NameOf(id)));

    public Task OpenAsync(int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet, bool isJackpot, string? dealerName, CancellationToken cancellationToken)
    {
        var g = GameOf(gameId);
        lock (g.Sync)
        {
            g.LastEventAt = time.GetUtcNow();
            g.Current = new RoundInfo(sessionId, 1, betOpenAt, betCloseAt, timeBet, dealerName);
        }

        return Task.CompletedTask;
    }

    public Task<LiveSettleOutcome> SettleAsync(int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult, string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken)
    {
        var g = GameOf(gameId);
        lock (g.Sync)
        {
            g.LastEventAt = time.GetUtcNow();
            var result = new ResultInfo(sessionId, resultRaw, Format(gameId, resultRaw, false), Format(gameId, resultRaw, true), resultAt);
            g.LastResult = result;
            if (g.Current?.SessionId == sessionId)
            {
                g.Current = g.Current with { Phase = 2 };
            }

            if (!g.History.Any(h => h.SessionId == sessionId))
            {
                g.History.Insert(0, result);
                if (g.History.Count > HistoryKept)
                {
                    g.History.RemoveAt(g.History.Count - 1);
                }
            }
        }

        return Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
    }

    /// <summary>The broker stores a game's current video ticket (from auth-stream) for the dashboard to load.</summary>
    public void SetVideo(int gameId, string provider, string streamName, string jwtoken)
    {
        var g = GameOf(gameId);
        lock (g.Sync)
        {
            g.Video = new VideoInfo(provider, streamName, jwtoken, time.GetUtcNow());
        }
    }

    /// <summary>The whole state the dashboard renders, as plain objects System.Text.Json serializes.</summary>
    public object BuildState()
    {
        var now = time.GetUtcNow();
        var games = new List<object>();
        var anyAlive = false;
        var anyVideo = false;

        foreach (var gameId in new[] { 305, 306, 323, 321, 329, 322, 327, 320, 324 })
        {
            if (!_games.TryGetValue(gameId, out var g))
            {
                games.Add(new { gameId, name = NameOf(gameId), feedConnected = false, lastFrameAt = (string?)null, staleSeconds = (int?)null, video = (object?)null, round = (object?)null, lastResult = (object?)null, history = Array.Empty<object>() });
                continue;
            }

            lock (g.Sync)
            {
                var stale = g.LastEventAt is null ? (int?)null : (int)Math.Round((now - g.LastEventAt.Value).TotalSeconds);
                var alive = stale is not null && stale < StaleSeconds;
                anyAlive |= alive;
                anyVideo |= g.Video is not null;

                games.Add(new
                {
                    gameId,
                    name = g.Name,
                    feedConnected = alive,
                    lastFrameAt = g.LastEventAt?.ToString("o"),
                    staleSeconds = stale,
                    video = g.Video is null ? null : new
                    {
                        provider = g.Video.Provider,
                        streamName = g.Video.StreamName,
                        // The dashboard embeds the UPSTREAM player page in an iframe so its origin matches the video token's
                        // domain claim (the current web domain); nanocosmos refuses a token played from any other domain. Still
                        // zero-bandwidth: the video streams from the Nanocosmos CDN straight into the iframe, never the VPS. The
                        // web domain comes from the resolver, so when the upstream rotates it the iframe follows (§6).
                        playerUrl = resolver.Current.PlayerUrl(gameId, g.Video.StreamName, g.Video.Jwtoken),
                    },
                    round = g.Current is null ? null : new
                    {
                        sessionId = g.Current.SessionId,
                        phase = g.Current.Phase,
                        betCloseAt = g.Current.BetCloseAt?.ToString("o"),
                        timeBet = g.Current.TimeBet,
                        dealer = g.Current.Dealer,
                    },
                    lastResult = g.LastResult is null ? null : new
                    {
                        sessionId = g.LastResult.SessionId,
                        resultRaw = g.LastResult.ResultRaw,
                        text = g.LastResult.Full,
                        at = g.LastResult.At.ToString("o"),
                    },
                    history = g.History.Select(h => new { sessionId = h.SessionId, resultRaw = h.ResultRaw, text = h.Chip }).ToArray(),
                });
            }
        }

        var online = anyAlive && anyVideo;
        var reason = online ? "" : !anyAlive ? "feed chưa nhận ván" : "chưa có token video";
        return new { online, checkedAt = now.ToString("o"), reason, games };
    }

    private static string NameOf(int gameId) => gameId switch
    {
        305 => "Tài Xỉu Live",
        306 => "Xóc Đĩa Live",
        323 => "Bầu Cua Live",
        321 => "Xóc Đĩa C5",
        329 => "Xóc Đĩa JP C5",
        322 => "Sicbo C5",
        327 => "Tài Xỉu JP C5",
        320 => "Rồng Hổ C5",
        324 => "Baccarat C5",
        _ => "Game " + gameId,
    };

    // The short chip (history) and the full label (last result), from the authoritative result string.
    private static string Format(int gameId, string raw, bool full)
    {
        raw = (raw ?? "").Trim();
        if (gameId == 305 && raw.Length == 3 && raw.All(char.IsDigit))
        {
            var sum = (raw[0] - '0') + (raw[1] - '0') + (raw[2] - '0');
            var face = sum >= 11 ? "Tài" : "Xỉu";
            return full ? string.Create(CultureInfo.InvariantCulture, $"{sum} · {face}") : sum.ToString(CultureInfo.InvariantCulture);
        }

        if (gameId == 306 && int.TryParse(raw, out var reds))
        {
            var face = reds % 2 == 0 ? "Chẵn" : "Lẻ";
            return full ? string.Create(CultureInfo.InvariantCulture, $"{reds} đỏ · {face}") : reds.ToString(CultureInfo.InvariantCulture);
        }

        if (gameId == 323)
        {
            var label = C5ResultParser.BauCuaLabel(raw); // "chicken-crab-gourd" → "Gà · Cua · Bầu"
            return label.Length > 0 ? label : raw;
        }

        // Other C5 games (Rồng Hổ, Baccarat, Xóc Đĩa, Sicbo, Tài Xỉu JP …): show the upstream's raw result for now.
        return raw;
    }

    private sealed class Game(string name)
    {
        public object Sync { get; } = new();
        public string Name { get; } = name;
        public DateTimeOffset? LastEventAt { get; set; }
        public RoundInfo? Current { get; set; }
        public ResultInfo? LastResult { get; set; }
        public List<ResultInfo> History { get; } = [];
        public VideoInfo? Video { get; set; }
    }

    private sealed record RoundInfo(long SessionId, int Phase, DateTimeOffset? BetOpenAt, DateTimeOffset? BetCloseAt, int? TimeBet, string? Dealer);

    private sealed record ResultInfo(long SessionId, string ResultRaw, string Chip, string Full, DateTimeOffset At);

    private sealed record VideoInfo(string Provider, string StreamName, string Jwtoken, DateTimeOffset ObtainedAt);
}
