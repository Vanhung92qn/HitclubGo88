using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Infrastructure.Games.Live.Board;

/// <summary>
/// The rounds of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306, read from the livestream page's own board (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L3):
/// the live monitor beside Sunwin already watches the HITCLUB dealer tables they are played on (its tiles 1310 and 1311) and says each one's
/// round, close and results in <c>/api/live/state</c>. This worker asks that page once a second and writes what it says into
/// <c>game.live_round</c>; it opens no socket to the operator and holds no login of theirs.
/// <list type="bullet">
/// <item>One request at a time, <see cref="Patience"/> each; a page that fails is asked again after a pause that doubles up to
/// <see cref="MostBackoff"/>.</item>
/// <item><b>Closed on failure</b>: a round is taken only from a tile whose feed is alive, still betting, on a page whose clock is within
/// <see cref="LiveRelayClock.MostSkew"/> of this server's (a page held back by a cache is late, and refused by the same measure). A round
/// taken whose result never comes is refunded by the money layer as any live round (<see cref="LiveRoundTiming.VoidAfter"/>).</item>
/// <item>Results come from the tile's history, so a read missed loses none; one that is not a result of the game's is never written.</item>
/// <item>A line is logged when something changes — the page, a tile, the clocks —, never a line a read.</item>
/// </list>
/// The store's doors are idempotent: two workers overlapping at a deploy write the same rows.
/// </summary>
public sealed partial class LiveBoardClient(
    IHttpClientFactory httpClients,
    ILiveRoundStore rounds,
    ILiveRulesCatalog rules,
    IOptions<LiveOptions> options,
    TimeProvider time,
    ILogger<LiveBoardClient> logger) : BackgroundService
{
    /// <summary>The named HttpClient of the board (no logging handler: it would log a line a call).</summary>
    public const string ClientName = "live-board";

    /// <summary>The path of the board on the livestream page.</summary>
    public const string StatePath = "/api/live/state";

    /// <summary>How long one read may take.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>The pause between two reads.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    /// <summary>The longest pause after a read that failed.</summary>
    public static readonly TimeSpan MostBackoff = TimeSpan.FromSeconds(30);

    /// <summary>The page's most bytes (about 40 KB on 2026-12-26).</summary>
    public const int MostBytes = 1024 * 1024;

    /// <summary>The page's tile of each of our games: the HITCLUB dealer tables Live Tài Xỉu (1310) and Live Xóc Đĩa (1311).</summary>
    public static IReadOnlyDictionary<int, short> GameOfTile { get; } = new Dictionary<int, short> { [1310] = 2305, [1311] = 2306 };

    private const int MostDealerName = 100;

    private readonly LiveRelayClock _clock = new();
    private readonly Dictionary<short, Tile> _tiles = GameOfTile.Values.ToDictionary(game => game, _ => new Tile());
    private bool? _pageRead;
    private bool? _clocksAgree;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var address = new Uri(options.Value.Board.Url.TrimEnd('/') + StatePath);
        var pause = Every;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReadOnceAsync(address, stoppingToken).ConfigureAwait(false);
                pause = Every;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Any failure of the read or of its rows, not a list of them (LiveRelayClient's loop): the next read says it all again.
                if (_pageRead is not false)
                {
                    Log.PageLost(logger, ex.GetType().Name, ex.Message);
                }

                _pageRead = false;
                pause = pause * 2 > MostBackoff ? MostBackoff : pause * 2;
            }

            try
            {
                await Task.Delay(pause, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One read of the page and its rows written.</summary>
    internal async Task ReadOnceAsync(Uri address, CancellationToken cancellationToken)
    {
        var http = httpClients.CreateClient(ClientName);
        var sent = time.GetUtcNow();
        using var response = await http.GetAsync(address, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var received = time.GetUtcNow();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var board = await JsonSerializer.DeserializeAsync<LiveBoardState>(body, cancellationToken: cancellationToken).ConfigureAwait(false)
                    ?? throw new JsonException("The livestream page answered no board.");
        _clock.Measure(sent, received, board.CheckedAt, waitedMs: 0);
        if (_clocksAgree != _clock.NewRoundsAllowed)
        {
            _clocksAgree = _clock.NewRoundsAllowed;
            if (_clock.NewRoundsAllowed)
            {
                Log.ClocksAgree(logger);
            }
            else
            {
                Log.ClocksApart(logger, _clock.Skew?.TotalMilliseconds, LiveRelayClock.MostSkew.TotalMilliseconds);
            }
        }

        foreach (var tile in board.Games ?? [])
        {
            if (GameOfTile.TryGetValue(tile.GameId, out var gameId))
            {
                await ApplyAsync(gameId, tile, board.CheckedAt, cancellationToken).ConfigureAwait(false);
            }
        }

        if (_pageRead is not true)
        {
            Log.PageRead(logger);
        }

        _pageRead = true;
    }

    private async Task ApplyAsync(short gameId, LiveBoardTile tile, DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        var known = _tiles[gameId];
        if (known.Alive != tile.FeedConnected)
        {
            if (tile.FeedConnected)
            {
                Log.TileAlive(logger, gameId, tile.GameId);
            }
            else
            {
                Log.TileSilent(logger, gameId, tile.GameId, tile.LastFrameAt);
            }

            known.Alive = tile.FeedConnected;
        }

        // A silent tile says what it knew when it fell silent, days ago or not: nothing of it is news.
        if (!tile.FeedConnected)
        {
            return;
        }

        // The results first, then the round being bet on: in the order they happened. Oldest first, as they were dealt; the last one's own
        // telling, with its moment, before the history's of the same round.
        var told = (tile.History ?? []).Prepend(tile.LastResult).OfType<LiveBoardResult>().OrderBy(result => result.SessionId).ToList();
        foreach (var result in told)
        {
            if (string.IsNullOrEmpty(result.ResultRaw) || !known.Results.Add((result.SessionId, result.ResultRaw)))
            {
                continue;
            }

            if (rules.RulesOf(gameId)?.Returns(result.ResultRaw) is null)
            {
                Log.NoResult(logger, gameId, result.SessionId, result.ResultRaw);
                continue;
            }

            try
            {
                var outcome = await rounds.SettleAsync(
                    gameId, result.SessionId, result.ResultRaw, resultJson: null, betTypeResult: null, jackpotRaw: null, isJackpot: false,
                    result.At ?? checkedAt, cancellationToken).ConfigureAwait(false);
                if (outcome.Result == LiveSettleResult.AlreadyDifferentResult)
                {
                    Log.Conflict(logger, gameId, result.SessionId, outcome.StoredResultRaw, result.ResultRaw);
                }
            }
            catch
            {
                // Not known written: told again by the next read.
                known.Results.Remove((result.SessionId, result.ResultRaw));
                throw;
            }
        }

        known.Results.IntersectWith(told.Select(result => (result.SessionId, result.ResultRaw ?? "")));

        if (_clock.NewRoundsAllowed && OpenRoundOf(tile, time.GetUtcNow()) is { } round && known.Opened != round)
        {
            await rounds.OpenAsync(
                gameId, round.SessionId, round.ClosesAt - TimeSpan.FromSeconds(round.TimeBet), round.ClosesAt, round.TimeBet, isJackpot: false,
                tile.Round!.Dealer is { Length: <= MostDealerName } dealer ? dealer : null, cancellationToken).ConfigureAwait(false);
            known.Opened = round;
        }
    }

    /// <summary>
    /// The round a tile says is being bet on, or null: none, closed already, or one whose close or length is missing or out of what a live
    /// round may have (<see cref="LiveBetStore.MostTimeBetSeconds"/>). The tile's length is the operator's own number: seconds on most tables,
    /// milliseconds on the HITCLUB ones (45998) — whole seconds here, rounded up; the close is the moment that counts.
    /// </summary>
    internal static LiveBoardOpenRound? OpenRoundOf(LiveBoardTile tile, DateTimeOffset now)
    {
        if (tile.Round is not { Phase: 1, SessionId: > 0, BetCloseAt: { } closesAt, TimeBet: { } told } || closesAt <= now)
        {
            return null;
        }

        var seconds = told >= 1000 ? (told + 999) / 1000 : told;
        return seconds is > 0 and <= LiveBetStore.MostTimeBetSeconds && closesAt - now <= TimeSpan.FromSeconds(seconds) + LiveRelayClock.MostSkew
            ? new LiveBoardOpenRound(tile.Round.SessionId, closesAt, (int)seconds)
            : null;
    }

    /// <summary>What this worker knows of one tile: whether it was alive, the round it last wrote open, the results it wrote and the page still tells.</summary>
    private sealed class Tile
    {
        public bool? Alive { get; set; }

        public LiveBoardOpenRound? Opened { get; set; }

        public HashSet<(long SessionId, string ResultRaw)> Results { get; } = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live board: the livestream page is read")]
        public static partial void PageRead(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: the livestream page cannot be read, or its rounds not written ({Kind}: {Message}); no round opens until it can")]
        public static partial void PageLost(ILogger logger, string kind, string message);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live board: game {GameId}'s dealer table (tile {Tile}) is told live")]
        public static partial void TileAlive(ILogger logger, short gameId, int tile);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: game {GameId}'s dealer table (tile {Tile}) is silent since {LastFrameAt}; no round of it opens until it is told again")]
        public static partial void TileSilent(ILogger logger, short gameId, int tile, DateTimeOffset? lastFrameAt);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live board: the page's clock and this server's agree")]
        public static partial void ClocksAgree(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live board: the page's clock is {SkewMs} ms off this server's (most {MostMs}), or not measured yet: no round opens")]
        public static partial void ClocksApart(ILogger logger, double? skewMs, double mostMs);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live board: game {GameId}'s round {SessionId} came with '{ResultRaw}', no result of the game: not written (the round is refunded)")]
        public static partial void NoResult(ILogger logger, short gameId, long sessionId, string resultRaw);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live board: game {GameId}'s round {SessionId} was settled with '{Stored}' and is now told '{Told}': the first is kept")]
        public static partial void Conflict(ILogger logger, short gameId, long sessionId, string? stored, string told);
    }
}

/// <summary>A round open for betting as a tile says it: its number, when the Dealer closes it, its length in seconds.</summary>
internal sealed record LiveBoardOpenRound(long SessionId, DateTimeOffset ClosesAt, int TimeBet);

/// <summary>What the board reads of the livestream page's <c>/api/live/state</c> (its names: the live monitor's MonitorStore).</summary>
internal sealed record LiveBoardState(
    [property: JsonPropertyName("checkedAt")] DateTimeOffset CheckedAt,
    [property: JsonPropertyName("games")] IReadOnlyList<LiveBoardTile>? Games);

/// <summary>One tile of the page: its feed's life, the round it is at, its last results.</summary>
internal sealed record LiveBoardTile(
    [property: JsonPropertyName("gameId")] int GameId,
    [property: JsonPropertyName("feedConnected")] bool FeedConnected,
    [property: JsonPropertyName("lastFrameAt")] DateTimeOffset? LastFrameAt,
    [property: JsonPropertyName("round")] LiveBoardRound? Round,
    [property: JsonPropertyName("lastResult")] LiveBoardResult? LastResult,
    [property: JsonPropertyName("history")] IReadOnlyList<LiveBoardResult>? History);

/// <summary>The round a tile is at: betting (1) or settled (2).</summary>
internal sealed record LiveBoardRound(
    [property: JsonPropertyName("sessionId")] long SessionId,
    [property: JsonPropertyName("phase")] int Phase,
    [property: JsonPropertyName("betCloseAt")] DateTimeOffset? BetCloseAt,
    [property: JsonPropertyName("timeBet")] long? TimeBet,
    [property: JsonPropertyName("dealer")] string? Dealer);

/// <summary>One result of a tile; its moment comes with the last one alone.</summary>
internal sealed record LiveBoardResult(
    [property: JsonPropertyName("sessionId")] long SessionId,
    [property: JsonPropertyName("resultRaw")] string? ResultRaw,
    [property: JsonPropertyName("at")] DateTimeOffset? At);
