using System.Globalization;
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
/// <item>With the rounds, the jackpot of the operator's table (docs/THIET-KE-HU.md §13.10): its number as each round opened and as its result
/// came, and its pops — the round and mostly the gate with the result, the amount with its history minutes later. A round the page tells none for was not watched live, which is not "popped nothing": its columns stay
/// empty. What does not read costs no round: the rounds go on without.</item>
/// <item>A line is logged when something changes — the page, a tile, the clocks —, never a line a read.</item>
/// </list>
/// The store's doors are idempotent: two workers overlapping at a deploy write the same rows.
/// </summary>
public sealed partial class LiveBoardClient(
    IHttpClientFactory httpClients,
    ILiveRoundStore rounds,
    LiveSourceJackpotStore jackpots,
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

    /// <summary>
    /// How old the tile's jackpot may be to be a round's: the monitor hears it with every result, and again with each connection, which lives
    /// 18 minutes at most. An older one is no longer told — without this the table would show the last number for ever.
    /// </summary>
    public static readonly TimeSpan MostJackpotAge = TimeSpan.FromHours(1);

    private const int MostDealerName = 100;

    /// <summary>The longest an entry of the jackpot's history that does not read is logged at.</summary>
    private const int MostOddText = 200;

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

        // The pops first: a round's pop is then known before its result settles it.
        await RecordPopsAsync(gameId, tile, known, cancellationToken).ConfigureAwait(false);

        // The results, then the round being bet on: in the order they happened. Oldest first, as they were dealt; the last one's own
        // telling, with its moment, before the history's of the same round.
        var told = (tile.History ?? []).Prepend(tile.LastResult).OfType<LiveBoardResult>().OrderBy(result => result.SessionId).ToList();
        var jackpotOf = told.Where(result => result.Jackpot is not null).ToLookup(result => result.SessionId, result => result.Jackpot);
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
                // Written while the round is open, which its result ends: the jackpot as the result's own frame told it.
                var jackpot = jackpotOf[result.SessionId].FirstOrDefault();
                var popped = FieldOf(jackpot, "popped") is { ValueKind: JsonValueKind.True };
                if (popped)
                {
                    var eid = EidOf(FieldOf(jackpot, "gate"));
                    await RecordPopAsync(new LiveSourcePop(gameId, result.SessionId, eid, eid is { } gate ? LiveSourceGates.GateOf(gameId, gate) : null, Amount: null), cancellationToken).ConfigureAwait(false);
                }

                // On a round that popped, the jackpot left after it.
                if (AmountOf(FieldOf(jackpot, "amount")) is { } atResult)
                {
                    await rounds.RecordJackpotAsync(gameId, result.SessionId, new LiveJackpotSighting(AmountAtResult: atResult), cancellationToken).ConfigureAwait(false);
                }

                var outcome = await rounds.SettleAsync(
                    gameId, result.SessionId, result.ResultRaw, resultJson: null, betTypeResult: null, jackpotRaw: null,
                    isJackpot: popped,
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

        if (_clock.NewRoundsAllowed && OpenRoundOf(tile, time.GetUtcNow(), checkedAt) is { } round && known.Opened != round)
        {
            await rounds.OpenAsync(
                gameId, round.SessionId, round.ClosesAt - TimeSpan.FromSeconds(round.TimeBet), round.ClosesAt, round.TimeBet, isJackpot: false,
                tile.Round!.Dealer is { Length: <= MostDealerName } dealer ? dealer : null, cancellationToken).ConfigureAwait(false);
            if (round.Jackpot is { } atOpen)
            {
                await rounds.RecordJackpotAsync(gameId, round.SessionId, new LiveJackpotSighting(Amount: atOpen), cancellationToken).ConfigureAwait(false);
            }

            known.Opened = round;
        }
    }

    /// <summary>
    /// The pops the tile's jackpot history tells, each written once (<see cref="LiveSourceJackpotStore.RecordAsync"/>). One told differently
    /// from what is kept, on a gate that is none of the game's, or that does not read is said once and holds nothing up.
    /// </summary>
    private async Task RecordPopsAsync(short gameId, LiveBoardTile tile, Tile known, CancellationToken cancellationToken)
    {
        if (FieldOf(tile.Jackpot, "pops") is not { ValueKind: JsonValueKind.Array } history)
        {
            return;
        }

        var told = new HashSet<LiveSourcePop>();
        foreach (var entry in history.EnumerateArray())
        {
            if (PopOf(gameId, entry) is not { } pop)
            {
                if (!known.OddPopSaid)
                {
                    known.OddPopSaid = true;
                    Log.PopUnread(logger, gameId, entry.GetRawText() is { Length: > MostOddText } text ? text[..MostOddText] : entry.GetRawText());
                }

                continue;
            }

            told.Add(pop);
            if (known.Pops.Contains(pop))
            {
                continue;
            }

            await RecordPopAsync(pop, cancellationToken).ConfigureAwait(false);
            known.Pops.Add(pop);
        }

        known.Pops.IntersectWith(told);
    }

    private async Task RecordPopAsync(LiveSourcePop pop, CancellationToken cancellationToken)
    {
        var (stands, written) = await jackpots.RecordAsync(pop, cancellationToken).ConfigureAwait(false);
        if (written)
        {
            Log.SourcePopped(logger, pop.GameId, pop.SessionId, stands.Eid, stands.Amount);
            if (pop.Eid is { } eid && pop.Gate is null)
            {
                Log.PopOnNoGate(logger, pop.GameId, pop.SessionId, eid);
            }

            // Shared at our table with the round's result, of the jackpot it showed (V813): the source's word is compared, no money follows it.
            if (pop.Amount is { } amount && await jackpots.ReadSharedAsync(pop.GameId, pop.SessionId, cancellationToken).ConfigureAwait(false) is { } shared && shared != amount)
            {
                Log.PopSharedOfAnotherAmount(logger, pop.GameId, pop.SessionId, shared, amount);
            }
        }

        if (stands.Contradicts(pop))
        {
            Log.PopTwice(logger, pop.GameId, pop.SessionId, stands.Eid, stands.Amount, pop.Eid, pop.Amount);
        }
    }

    /// <summary>
    /// One entry of the history as a pop; null when its round, gate or amount is missing or not one a pop may have.
    /// </summary>
    internal static LiveSourcePop? PopOf(short gameId, JsonElement entry) =>
        AmountOf(FieldOf(entry, "sessionId")) is { } sessionId
        && EidOf(FieldOf(entry, "gate")) is { } eid
        && AmountOf(FieldOf(entry, "amount")) is { } amount
            ? new LiveSourcePop(
                gameId, sessionId, eid, LiveSourceGates.GateOf(gameId, eid), amount,
                FieldOf(entry, "at") is { ValueKind: JsonValueKind.String } at && at.GetString() is { Length: > 0 and <= LiveSourcePop.MostTimeText } text ? text : null)
            : null;

    /// <summary>A gate as the page tells it: the operator's own number, spelled as a text.</summary>
    private static int? EidOf(JsonElement? told) =>
        told is { ValueKind: JsonValueKind.String } text && int.TryParse(text.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var eid) ? eid : null;

    private static JsonElement? FieldOf(JsonElement? told, string name) =>
        told is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty(name, out var value) ? value : null;

    /// <summary>
    /// A whole number of 1 to <see cref="LiveSourcePop.MostAmount"/>; null for anything else, 0 too: the pages skip a jackpot of 0
    /// (T099/TXLiveController.ts:896), so it says nothing.
    /// </summary>
    private static long? AmountOf(JsonElement? told) =>
        told is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var value) && value is > 0 and <= LiveSourcePop.MostAmount ? value : null;

    /// <summary>
    /// The round a tile says is being bet on, or null: none, closed already, or one whose close or length is missing or out of what a live
    /// round may have (<see cref="LiveBetStore.MostTimeBetSeconds"/>). The tile's length is the operator's own number: seconds on most tables,
    /// milliseconds on the HITCLUB ones (45998) — whole seconds here, rounded up; the close is the moment that counts. The jackpot it opens on
    /// is the tile's newest, told within <see cref="MostJackpotAge"/> of <paramref name="checkedAt"/>, both the page's clock.
    /// </summary>
    internal static LiveBoardOpenRound? OpenRoundOf(LiveBoardTile tile, DateTimeOffset now, DateTimeOffset checkedAt)
    {
        if (tile.Round is not { Phase: 1, SessionId: > 0, BetCloseAt: { } closesAt, TimeBet: { } told } || closesAt <= now)
        {
            return null;
        }

        var seconds = told >= 1000 ? (told + 999) / 1000 : told;
        return seconds is > 0 and <= LiveBetStore.MostTimeBetSeconds && closesAt - now <= TimeSpan.FromSeconds(seconds) + LiveRelayClock.MostSkew
            ? new LiveBoardOpenRound(tile.Round.SessionId, closesAt, (int)seconds, JackpotNow())
            : null;

        long? JackpotNow() =>
            FieldOf(tile.Jackpot, "at") is { ValueKind: JsonValueKind.String } at && at.TryGetDateTimeOffset(out var toldAt) && checkedAt - toldAt <= MostJackpotAge
                ? AmountOf(FieldOf(tile.Jackpot, "amount"))
                : null;
    }

    /// <summary>What this worker knows of one tile: whether it was alive, the round it last wrote open, the results it wrote and the page still tells.</summary>
    private sealed class Tile
    {
        public bool? Alive { get; set; }

        public LiveBoardOpenRound? Opened { get; set; }

        public HashSet<(long SessionId, string ResultRaw)> Results { get; } = [];

        /// <summary>The pops written, or seen to stand, that the page still tells.</summary>
        public HashSet<LiveSourcePop> Pops { get; } = [];

        /// <summary>An entry of its jackpot history that does not read was said.</summary>
        public bool OddPopSaid { get; set; }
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

        [LoggerMessage(Level = LogLevel.Information, Message = "Live board: game {GameId}'s source popped its jackpot on round {SessionId}, gate {Eid}: {Amount} (null: not told yet)")]
        public static partial void SourcePopped(ILogger logger, short gameId, long sessionId, int? eid, long? amount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: game {GameId}'s source told the pop of round {SessionId} as gate {StoredEid}, {StoredAmount}, and now as gate {ToldEid}, {ToldAmount}: the first is kept")]
        public static partial void PopTwice(ILogger logger, short gameId, long sessionId, int? storedEid, long? storedAmount, int? toldEid, long? toldAmount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: our table shared {Shared} of the pop of game {GameId}'s round {SessionId}, and its source now tells {Told}: nothing is paid or taken back")]
        public static partial void PopSharedOfAnotherAmount(ILogger logger, short gameId, long sessionId, long shared, long told);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: game {GameId}'s source popped round {SessionId} on gate {Eid}, none of the game's: kept, shown at no table")]
        public static partial void PopOnNoGate(ILogger logger, short gameId, long sessionId, int eid);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live board: game {GameId}'s jackpot history has an entry that does not read (said once): {Entry}")]
        public static partial void PopUnread(ILogger logger, short gameId, string entry);
    }
}

/// <summary>A round open for betting as a tile says it: its number, when the Dealer closes it, its length in seconds, the operator's jackpot then.</summary>
internal sealed record LiveBoardOpenRound(long SessionId, DateTimeOffset ClosesAt, int TimeBet, long? Jackpot);

/// <summary>
/// What the board reads of the livestream page's <c>/api/live/state</c> (its names: the live monitor's MonitorStore). What it says of a jackpot
/// is taken as raw JSON and read apart (<see cref="LiveBoardClient"/>): a value of another kind there must never lose the page's rounds.
/// </summary>
internal sealed record LiveBoardState(
    [property: JsonPropertyName("checkedAt")] DateTimeOffset CheckedAt,
    [property: JsonPropertyName("games")] IReadOnlyList<LiveBoardTile>? Games);

/// <summary>
/// One tile of the page: its feed's life, the round it is at, its last results, and its jackpot — <c>{amount, at, popsAt, pops[]}</c>, null
/// until the table told one; each of <c>pops</c> <c>{sessionId, gate, amount, at, …}</c>, the operator's own list, read again
/// with each connection of the monitor: a pop comes minutes after its round's <c>popped</c>.
/// </summary>
internal sealed record LiveBoardTile(
    [property: JsonPropertyName("gameId")] int GameId,
    [property: JsonPropertyName("feedConnected")] bool FeedConnected,
    [property: JsonPropertyName("lastFrameAt")] DateTimeOffset? LastFrameAt,
    [property: JsonPropertyName("round")] LiveBoardRound? Round,
    [property: JsonPropertyName("lastResult")] LiveBoardResult? LastResult,
    [property: JsonPropertyName("history")] IReadOnlyList<LiveBoardResult>? History,
    [property: JsonPropertyName("jackpot")] JsonElement? Jackpot);

/// <summary>The round a tile is at: betting (1) or settled (2).</summary>
internal sealed record LiveBoardRound(
    [property: JsonPropertyName("sessionId")] long SessionId,
    [property: JsonPropertyName("phase")] int Phase,
    [property: JsonPropertyName("betCloseAt")] DateTimeOffset? BetCloseAt,
    [property: JsonPropertyName("timeBet")] long? TimeBet,
    [property: JsonPropertyName("dealer")] string? Dealer);

/// <summary>
/// One result of a tile: its moment comes with the last one alone, its jackpot — <c>{amount, popped, gate}</c>, null for a round the monitor did
/// not watch live — with the history's.
/// </summary>
internal sealed record LiveBoardResult(
    [property: JsonPropertyName("sessionId")] long SessionId,
    [property: JsonPropertyName("resultRaw")] string? ResultRaw,
    [property: JsonPropertyName("at")] DateTimeOffset? At,
    [property: JsonPropertyName("jackpot")] JsonElement? Jackpot);
