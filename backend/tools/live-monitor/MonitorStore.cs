using System.Collections.Concurrent;
using System.Globalization;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

namespace LiveMonitor;

/// <summary>
/// The monitor's in-memory live state (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5). It is an <see cref="ILiveRoundStore"/>, so the
/// real feed writes its rounds straight here - no database. The dashboard reads <see cref="BuildState"/> as JSON. Liveness is
/// taken from how fresh the last round event is (rounds arrive every ~30 s; nothing recent means the feed is not alive). The
/// Dealer video is NOT stored here (its token lives only minutes): a game that has video advertises a stable endpoint
/// (<c>/api/live/video/{gid}</c>) that <see cref="VideoBroker"/> mints fresh at load time.
/// </summary>
public sealed class MonitorStore(TimeProvider time, VideoBroker video) : ILiveRoundStore
{
    private const int HistoryKept = 24;
    private const int StaleSeconds = 90;

    // A tile read back from the round mirror (--sunwin-from-db) moves only when a round opens and when its result lands —
    // Tài Xỉu Live's cycle is ~148 s — not with every socket frame, so it is judged dead over a longer quiet: the same 180 s every
    // tile is held to at a cut-over (docs/THIET-KE-LIVE.md §4.6–4.7). 90 s would show it dead between two rounds.
    private const int DatabaseStaleSeconds = 180;

    // Every tile the dashboard draws: the two Sunwin feeds (305/306), the SAME two from the 789Club backup operator
    // (1305/1306 — a fully isolated atpman.net feed, for failover when Sunwin is in maintenance), the seven C5 feeds, and
    // the video-only phising notice (331). A 789 game id is its Sunwin id + 1000, so 1305 = Tài Xỉu from 789Club.
    private static readonly int[] Tiles = [305, 306, 1305, 1306, 1310, 1311, 1320, 1321, 1330, 1331, 1332, 1333, 1334, 1335, 1340, 323, 321, 329, 322, 327, 320, 324, 328, 435, VideoBroker.VoltaGameId, VideoBroker.VoltaBalanceGameId, VideoBroker.PhisingGameId];

    private readonly ConcurrentDictionary<int, Game> _games = new();

    /// <summary>The current FLV stream URL the SXXBet collector reported for each SXX live tile (1330..1335 → the AllBet table's
    /// v-wsc.intsxxb.net stream). The dashboard plays it with mpegts.js via the /api/live/sxx-flv relay. URLs can rotate per
    /// session, so the collector re-reports them; empty until the first report after a (re)start.</summary>
    private readonly ConcurrentDictionary<int, string> _sxxVideo = new();

    /// <summary>Records (or clears) the FLV URL for an SXX tile; the relay reads it back with <see cref="SxxVideo"/>.</summary>
    public void SetSxxVideo(int gid, string url) => _sxxVideo[gid] = url;

    /// <summary>The FLV URL last reported for an SXX tile, or null.</summary>
    public string? SxxVideo(int gid) => _sxxVideo.TryGetValue(gid, out var u) ? u : null;

    /// <summary>HK79 Xóc Đĩa (gid 1340) is a plain web game: its video is an iframe the dashboard embeds directly (makes.live,
    /// no FLV relay needed), and the feed reports its current URL from the operator's live-game-streams endpoint.</summary>
    public volatile string? Hk79Stream;

    public void SetHk79Stream(string url) => Hk79Stream = url;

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
            Remember(g, new ResultInfo(sessionId, resultRaw, Format(gameId, resultRaw, false), Format(gameId, resultRaw, true), resultAt));
            if (g.Current?.SessionId == sessionId)
            {
                g.Current = g.Current with { Phase = 2 };
            }
        }

        return Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
    }

    /// <summary>Settles a round with a result the feed already formatted (the SXXBet collector decodes Baccarat/Sicbo/Rồng Hổ in
    /// JS, where the cards are, and sends the display label): <paramref name="chip"/> is the short history token, <paramref
    /// name="text"/> the full label. Mirrors <see cref="SettleAsync"/>'s bookkeeping but skips <see cref="Format"/>.</summary>
    public void SettleLabel(int gameId, long sessionId, string chip, string text, DateTimeOffset at)
    {
        var g = GameOf(gameId);
        lock (g.Sync)
        {
            g.LastEventAt = time.GetUtcNow();
            Remember(g, new ResultInfo(sessionId, text, chip, text, at));
            if (g.Current?.SessionId == sessionId)
            {
                g.Current = g.Current with { Phase = 2 };
            }
        }
    }

    // A tile's history is kept newest-first BY ROUND NUMBER, not by arrival: every feed's round numbers rise, but a reconnect's
    // backfill arrives newest-first (C5 frame 100's history[]), and inserting each at the head kept the OLDEST rounds of it,
    // upside down, under the live ones (prod 2026-11-13: 323 went 862080..862077 then 861977, 861978...). Its last result is
    // the newest round's, not the last one to arrive. Called under the game's lock.
    private static void Remember(Game g, ResultInfo result)
    {
        if (g.History.Any(h => h.SessionId == result.SessionId))
        {
            return;
        }

        var at = g.History.FindIndex(h => h.SessionId < result.SessionId);
        g.History.Insert(at < 0 ? g.History.Count : at, result);
        if (g.History.Count > HistoryKept)
        {
            g.History.RemoveAt(g.History.Count - 1);
        }

        if (g.History.Count > 0)
        {
            g.LastResult = g.History[0];
        }
    }

    /// <summary>
    /// A game's tile read back from the round mirror (--sunwin-from-db, docs/THIET-KE-LIVE.md §4.7 (a)): the whole tile IS the
    /// snapshot — its current round, its history (newest first), and as its freshness the mirror's newest write, NOT the time of the
    /// read: a mirror nobody writes to any more must show a dead feed however often the monitor reads it.
    /// </summary>
    public void ApplyDatabaseTile(LiveRoundSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var g = GameOf(snapshot.GameId);
        lock (g.Sync)
        {
            g.StaleAfter = DatabaseStaleSeconds;
            g.LastEventAt = snapshot.LastWriteAt;
            var current = snapshot.Current;
            g.Current = current is null
                ? null
                : new RoundInfo(current.SessionId, current.Phase, current.BetOpenAt, current.BetCloseAt, current.TimeBet, current.DealerName);
            g.History.Clear();
            foreach (var round in snapshot.History)
            {
                var raw = round.ResultRaw ?? "";
                g.History.Add(new ResultInfo(round.SessionId, raw, Format(snapshot.GameId, raw, false), Format(snapshot.GameId, raw, true), round.ResultAt ?? round.UpdatedAt));
            }

            g.LastResult = g.History.Count > 0 ? g.History[0] : null;
        }
    }

    /// <summary>The whole state the dashboard renders, as plain objects System.Text.Json serializes.</summary>
    public object BuildState()
    {
        var now = time.GetUtcNow();
        var games = new List<object>();
        var anyAlive = false;
        var anyVideo = false;

        foreach (var gameId in Tiles)
        {
            // The iframe target is a stable per-game endpoint, not a token — the browser's load of it mints a fresh one.
            // SXXBet (1330) is the exception: the collector reports a live FLV-over-WS URL the dashboard plays with mpegts.js.
            var hasVideo = video.HasVideo(gameId);
            object? videoTile = hasVideo
                ? new { playerUrl = "/api/live/video/" + gameId.ToString(CultureInfo.InvariantCulture), popup = video.PopupOnly(gameId) }
                : gameId is >= 1330 and <= 1335 && SxxVideo(gameId) is not null
                    ? new { playerUrl = "/api/live/sxx-flv?gid=" + gameId.ToString(CultureInfo.InvariantCulture), flv = true } // the monitor relays each table's upstream FLV (VN IP + intsxxb Origin)
                    : gameId == 1340 && Hk79Stream is { Length: > 0 } hk
                        ? new { playerUrl = hk } // HK79: the dashboard embeds the operator's makes.live player iframe directly
                        : (object?)null;
            anyVideo |= videoTile is not null;

            if (!_games.TryGetValue(gameId, out var g))
            {
                games.Add(new { gameId, name = NameOf(gameId), feedConnected = false, lastFrameAt = (string?)null, staleSeconds = (int?)null, video = videoTile, round = (object?)null, lastResult = (object?)null, history = Array.Empty<object>() });
                continue;
            }

            lock (g.Sync)
            {
                var stale = g.LastEventAt is null ? (int?)null : (int)Math.Round((now - g.LastEventAt.Value).TotalSeconds);
                var alive = stale is not null && stale < g.StaleAfter;
                anyAlive |= alive;

                games.Add(new
                {
                    gameId,
                    name = g.Name,
                    feedConnected = alive,
                    lastFrameAt = g.LastEventAt?.ToString("o"),
                    staleSeconds = stale,
                    video = videoTile,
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
        1305 => "Tài Xỉu Live · 789",
        1306 => "Xóc Đĩa Live · 789",
        1310 => "Tài Xỉu Live · HIT",
        1311 => "Xóc Đĩa Live · HIT",
        1320 => "Tài Xỉu Live · B52",
        1321 => "Xóc Đĩa Live · B52",
        1330 => "Xóc Đĩa Live · SXX",
        1331 => "Baccarat 1 · SXX",
        1332 => "Baccarat 2 · SXX",
        1333 => "Baccarat 3 · SXX",
        1334 => "Rồng Hổ Live · SXX",
        1335 => "Sicbo Live · SXX",
        1340 => "Xóc Đĩa Live · HK79",
        323 => "Bầu Cua Live",
        321 => "Xóc Đĩa C5",
        329 => "Xóc Đĩa JP C5",
        322 => "Sicbo C5",
        327 => "Tài Xỉu JP C5",
        320 => "Rồng Hổ C5",
        324 => "Baccarat C5",
        328 => "Baccarat Long Bảo C5",
        435 => "Roulette C5",
        313 => "Volta · Bóng Đá Ảo",
        325 => "Volta S · Bóng Đá Ảo",
        331 => "Thông Báo Chính Chủ",
        _ => "Game " + gameId,
    };

    // The short chip (history) and the full label (last result), from the authoritative result string.
    private static string Format(int gameId, string raw, bool full)
    {
        raw = (raw ?? "").Trim();
        if ((gameId is 305 or 1305 or 1310 or 1320) && raw.Length == 3 && raw.All(char.IsDigit))
        {
            var sum = (raw[0] - '0') + (raw[1] - '0') + (raw[2] - '0');
            var face = sum >= 11 ? "Tài" : "Xỉu";
            return full ? string.Create(CultureInfo.InvariantCulture, $"{sum} · {face}") : sum.ToString(CultureInfo.InvariantCulture);
        }

        // Xóc Đĩa (Sunwin 306, 789 1306, HITCLUB 1311, B52 1321, SXXBet 1330) all store the red-coin count (0..4); Chẵn/Lẻ is its parity.
        if ((gameId is 306 or 1306 or 1311 or 1321 or 1330) && int.TryParse(raw, out var reds))
        {
            var face = reds % 2 == 0 ? "Chẵn" : "Lẻ";
            return full ? string.Create(CultureInfo.InvariantCulture, $"{reds} đỏ · {face}") : reds.ToString(CultureInfo.InvariantCulture);
        }

        if (gameId == 323)
        {
            var label = C5ResultParser.BauCuaLabel(raw); // "chicken-crab-gourd" → "Gà · Cua · Bầu"
            return label.Length > 0 ? label : raw;
        }

        // Volta (313) and Volta S (325): the provider encodes "home\taway\thomeScore\tawayScore" (a team name never has a tab).
        // The chip is the score, the full label the matchup with its score — "Atletico Madrid 0-1 Bayern Munchen".
        if (gameId is 313 or 325)
        {
            var parts = raw.Split('\t');
            if (parts.Length == 4)
            {
                return full
                    ? string.Create(CultureInfo.InvariantCulture, $"{parts[0]} {parts[2]}-{parts[3]} {parts[1]}")
                    : string.Create(CultureInfo.InvariantCulture, $"{parts[2]}-{parts[3]}");
            }

            return raw;
        }

        // Baccarat Long Bảo (328): result "P-cards|B-cards|winner::pay-…" → show the winning side (Con/Cái/Hòa). Roulette (435)
        // is a plain number 0..36, which the default below shows as-is.
        if (gameId == 328)
        {
            var sections = raw.Split('|');
            if (sections.Length >= 3 && sections[2].Length > 0)
            {
                var side = sections[2].Split('-')[0].Split(':')[0];
                return side switch { "player" => "Con", "banker" => "Cái", "tie" => "Hòa", _ => raw };
            }

            return raw;
        }

        // Other C5 games (Rồng Hổ, Baccarat, Xóc Đĩa, Sicbo, Tài Xỉu JP …): show the upstream's raw result for now.
        return raw;
    }

    private sealed class Game(string name)
    {
        public object Sync { get; } = new();
        public string Name { get; } = name;
        public int StaleAfter { get; set; } = StaleSeconds;
        public DateTimeOffset? LastEventAt { get; set; }
        public RoundInfo? Current { get; set; }
        public ResultInfo? LastResult { get; set; }
        public List<ResultInfo> History { get; } = [];
    }

    private sealed record RoundInfo(long SessionId, int Phase, DateTimeOffset? BetOpenAt, DateTimeOffset? BetCloseAt, int? TimeBet, string? Dealer);

    private sealed record ResultInfo(long SessionId, string ResultRaw, string Chip, string Full, DateTimeOffset At);
}
