using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.Sicbo;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo.Super;

namespace Platform.GameHost.Games.Sicbo.Super;

/// <summary>
/// Sicbo Super's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-SICBO-SUPER.md §3) — the
/// portal's door rewrites the bundle's own paths there (deploy/portal/Caddyfile, <c>@genbKtekRest</c>). BCFG:187-193 names
/// six; five are served and the sixth is not asked for:
/// <list type="bullet">
/// <item><c>history/getStatisticHistory</c> and <c>history/getLastResult</c> — the chart and the last results, both the
///   same answer (<see cref="SicboSuperHistory.LastResultsAsync"/>, by <c>gameId</c> ktrng_3932);</item>
/// <item><c>history/getUserHistory</c> — the player's own rounds, ONE a page (PH:179-191 sends size 1);</item>
/// <item><c>action/3932/getTopWinnersInfo</c> and <c>action/3932/getTablePlayers</c>;</item>
/// <item><c>jackpothistory/rng</c> — this version has no jackpot and the bundle never calls it (contract §3).</item>
/// </list>
/// Two shapes differ from Tài Phú's and from Dragon's, both read from this bundle:
/// <list type="bullet">
/// <item>the player history's <c>items[].code</c> is the gate ID as a number (PH:265-272 looks the sprite up in
///   <c>MAP_GATE_SPRITE_NAME_BY_ID[code]</c>) — not Dragon's gate name;</item>
/// <item>a gate Tụ Phú Quý raised carries <c>bonusRate</c> and <c>bonusType</c> on its item (HI:31-54: the rate is shown as
///   "x&lt;rate&gt;" and the type picks the DOUBLE or TRIPLE badge, GameDefine3932.js:236-240 SINGLE 1 · DOUBLE 2 · TRIPLE 3).
///   🔴 PH:217-231 <c>_mergeBonusData</c> writes <c>multiple</c>, which NOTHING reads: the two fields have to come from
///   the server on the item itself.</item>
/// </list>
/// Client sources are cited from <c>Client/hitclub/assets/subgames/ktek_rng_3932/</c>: PH = scripts/T450/PopupHistory3932.js,
/// HI = scripts/T450/HistoryItem3932.js, PA = scripts/T448/PopupAnalytic3932.js, TOP = scripts/T435/BTPopupTopWiner3932.js,
/// LIST = scripts/T435/BTPopupListUser3932.js, DIR = scripts/T424/BTDirector3932.js, W = scripts/T453/GameWriter3932.js.
/// Answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class SicboSuperRest
{
    /// <summary>TOP:61-67, :75-81 (params size 10): "action/" + GAME_ID + "/getTopWinnersInfo" (BCFG:191).</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + "action/" + SicboSuperWire.ServiceId + "/getTopWinnersInfo";

    /// <summary>DIR:910-921, posted with {currPage, pageSize}; the popup pages it by scrolling (LIST:115-133).</summary>
    public const string TablePlayersPath = Cc30Rest.Prefix + "action/" + SicboSuperWire.ServiceId + "/getTablePlayers";

    /// <summary>What the history popups send as gameId (PH:183, PA:302).</summary>
    public const string HistoryGameId = SicboSuperWire.HistoryGameKey;

    /// <summary>BCFG:199 DEFAULT_NUMBER_PLAYER_ON_LIST: fifteen rows a page.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The most rounds or winners one answer holds: BCFG:196 STATISTIC_SIZE, the largest the client asks for.</summary>
    public const int PageLimit = 100;

    /// <summary>The highest page number taken: far above any table's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 10_000;

    /// <summary>The most bytes of a page's body read: the client's is about forty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>
    /// Super's history reads, under 3407. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger,
    /// the clock and the business calendar), <c>AddPlatformIdentity</c> and the realtime services (<see cref="DatabaseWork"/>).
    /// </summary>
    public static IServiceCollection AddSicboSuperRest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddKeyedSingleton(SicboSuperHosting.GameId, (provider, _) => new SicboHistoryStore(
                provider.GetRequiredService<NpgsqlDataSource>(), SicboSuperHosting.GameId))
            .AddKeyedSingleton(SicboSuperHosting.GameId, (provider, _) => new SicboVirtualTop(
                provider.GetRequiredKeyedService<SicboHistoryStore>(SicboSuperHosting.GameId),
                SicboSuperHosting.GameId,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetRequiredKeyedService<SicboBotOptions>(SicboSuperHosting.GameId)))
            .AddSingleton<ICc30History>(provider => new SicboSuperHistory(
                provider.GetRequiredKeyedService<SicboHistoryStore>(SicboSuperHosting.GameId),
                provider.GetRequiredKeyedService<ISicboRoundStore>(SicboSuperHosting.GameId),
                provider.GetRequiredService<DatabaseWork>()));
    }

    public static WebApplication MapSicboSuperRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<SicboHistoryStore>(SicboSuperHosting.GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredKeyedService<SicboRoom>(SicboSuperHosting.GameId),
            // The virtual top: with this version's virtual table on; its own switch is asked at each answer (SicboVirtualTop.Shows).
            app.Services.GetRequiredKeyedService<SicboBotOptions>(SicboSuperHosting.GameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<SicboVirtualTop>(SicboSuperHosting.GameId)
                : null);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// TOP:55-146 (params size 10): <c>data.winners[]</c> of {rank, displayName, winAmount, avt}, best first — the popup has
    /// ten rows. The net winnings of today's business day, above 0 only, with this version's virtual racers among them while
    /// its virtual top is on (<see cref="SicboVirtualTop"/>).
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<SicboWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.Store.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return new Reply<TopWinnersData>(new TopWinnersData(
            [.. winners.Select((winner, index) => new Winner(index + 1, winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId, winner.AvatarId)))]));
    });

    /// <summary>
    /// The table's player list (W:1299-1328 reads <c>data.data</c> {currPage, totalPage, players}): a page of everybody at the
    /// table, the richest first (<see cref="SicboRoom.Everybody"/>). 🔴 A row is written as a SEAT is —
    /// <c>externalId:displayName:avatar:coins</c> — because the same <c>_parsePlayerByStr</c> reads both (W:132-141); Dragon
    /// puts the id LAST and this version does not. Money in whole coins. The client drops the rows it already shows: its own
    /// and the seated.
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        var shown = page > pages ? [] : everybody.Skip((page - 1) * size).Take(size);
        return new Reply<TablePlayersData>(new TablePlayersData(page, pages, SicboSuperFrames.Seats(shown)));
    });

    /// <summary>
    /// The page a player list asks for: the JSON body {currPage, pageSize} (DIR:916-920 posts JSON). A few bytes: a body
    /// longer than <see cref="PageBodyLimit"/> is not the client's and is not read through; anything missing or not a whole
    /// number is the first page of <see cref="PlayersPageSize"/>.
    /// </summary>
    private static async Task<(int Page, int Size)> PageAskedAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var buffer = new byte[PageBodyLimit];
        var read = 0;
        while (read < buffer.Length && await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        JsonNode? body = null;
        if (read < buffer.Length)
        {
            try
            {
                body = JsonNode.Parse(buffer.AsSpan(0, read));
            }
            catch (JsonException)
            {
                // Not JSON: the first page.
            }
        }

        return (WholeOf(body?["currPage"], 1, 1, MaxPage), WholeOf(body?["pageSize"], PlayersPageSize, 1, PageLimit));
    }

    /// <summary>A JSON whole number within [<paramref name="min"/>, <paramref name="max"/>]; <paramref name="fallback"/> for anything else.</summary>
    private static int WholeOf(JsonNode? node, int fallback, int min, int max) =>
        node is JsonValue value && value.TryGetValue<long>(out var whole) ? (int)Math.Clamp(whole, min, max) : fallback;

    /// <summary>CFG:178-182 TYPE_RESULT: 3 Tài (11–17), 4 Xỉu (4–10), 11 Bão (a triple, whatever its total).</summary>
    internal static int ResultTypeOf(Dice dice) => dice.IsTriple ? 11 : dice.Total >= 11 ? 3 : 4;

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        Cc30RestServices Common,
        SicboHistoryStore Store,
        BusinessCalendar Calendar,
        TimeProvider Time,
        SicboRoom Room,
        SicboVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>PA:313-345 reads data.resultList[] of {gameNum, score, resultType, facesList, timeMilli}, newest first.</summary>
    internal sealed record LastResultsData([property: JsonPropertyName("resultList")] IReadOnlyList<LastResult> ResultList);

    internal sealed record LastResult(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("facesList")] IReadOnlyList<int> FacesList,
        [property: JsonPropertyName("timeMilli")] long TimeMilli);

    internal sealed record UserHistoryData(
        [property: JsonPropertyName("resultList")] IReadOnlyList<UserRound> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    /// <summary>PH:194-215: one settled round — its number, its time, its one result row, its gates and what it netted.</summary>
    internal sealed record UserRound(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("result")] IReadOnlyList<UserDice> Result,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items,
        [property: JsonPropertyName("gain")] long Gain);

    /// <summary>
    /// PH:273-283: the dice, then the commitment in the SAME three fields as the wire (<c>key</c>, <c>keyI</c>, <c>keyR</c>:
    /// the popup hands the whole row to the MD5 component, MD53932.js:125-146). 🔴 <c>keyR</c> is the round's STORED visible
    /// half, so a player who recomputes the MD5 sees a steer.
    /// </summary>
    internal sealed record UserDice(
        [property: JsonPropertyName("facesList")] IReadOnlyList<int> FacesList,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("keyI")] int KeyI,
        [property: JsonPropertyName("keyR")] string KeyR);

    /// <summary>
    /// HI:31-54: the gate by ID, its stake in whole coins, and what it netted, signed. <c>bonusRate</c> and
    /// <c>bonusType</c> only for a gate Tụ Phú Quý raised; left out, the badge and the "x…" stay hidden.
    /// </summary>
    internal sealed record UserGate(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("value")] long Value,
        [property: JsonPropertyName("gain")] long Gain,
        [property: JsonPropertyName("bonusRate")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BonusRate,
        [property: JsonPropertyName("bonusType")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BonusType);

    private sealed record TopWinnersData([property: JsonPropertyName("winners")] IReadOnlyList<Winner> Winners);

    private sealed record Winner(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("winAmount")] long WinAmount,
        [property: JsonPropertyName("avt")] string Avt);

    /// <summary>W:1302-1307: data.currPage (≥ 1), data.totalPage, data.players "externalId:name:avatar:coins,…".</summary>
    private sealed record TablePlayersData(
        [property: JsonPropertyName("currPage")] int CurrPage,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("players")] string Players);
}

/// <summary>Sicbo Super's history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3932).</summary>
internal sealed class SicboSuperHistory(SicboHistoryStore store, ISicboRoundStore rounds, DatabaseWork database) : ICc30History
{
    public string GameId => SicboSuperRest.HistoryGameId;

    /// <summary>
    /// PA:300-345 (params gameId, size 100, tableId, curPage) reads <c>data.resultList[]</c> of
    /// {gameNum, score, resultType, facesList, timeMilli}, newest first: the chart draws <c>score</c> as the total and each
    /// face as its own line. The statistic path answers the same (BCFG:188-189, both popups read the same shape).
    /// </summary>
    public async Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken)
    {
        var count = Cc30Rest.Parameter(request, "size", SicboSuperRest.PageLimit, 1, SicboSuperRest.PageLimit);
        var results = await database.BoundedAsync(ct => store.ReadLastResultsAsync(count, ct), cancellationToken);
        return new Reply<SicboSuperRest.LastResultsData>(new SicboSuperRest.LastResultsData(
            [.. results.Select(result => new SicboSuperRest.LastResult(
                SicboSuperFrames.GameNumber(result.Gn),
                result.Draw.Dice.Total,
                SicboSuperRest.ResultTypeOf(result.Draw.Dice),
                [result.Draw.Dice.First, result.Draw.Dice.Second, result.Draw.Dice.Third],
                result.OpensAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>
    /// PH:179-231 (params gameId, size 1, curPage): one round a page, its gates by ID, its commitment in three fields, and
    /// for each gate Tụ Phú Quý raised the rate it paid and the badge it wore. A player's settled rounds only: an open round
    /// has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        var size = Cc30Rest.Parameter(request, "size", 1, 1, SicboSuperRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, SicboHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(
            ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        var shown = new List<SicboSuperRest.UserRound>(history.Rounds.Count);
        foreach (var round in history.Rounds)
        {
            // One read a round, and a page is one round (PH:183 sends size 1): the raised gates of the round shown.
            var raised = (await database.BoundedAsync(ct => rounds.ReadRichGatesAsync(round.RoundId, ct), cancellationToken))
                .ToDictionary(gate => gate.GateId);
            var dice = round.Draw.Dice;
            shown.Add(new SicboSuperRest.UserRound(
                SicboSuperFrames.GameNumber(round.Gn),
                round.OpensAt.ToUnixTimeMilliseconds(),
                [new SicboSuperRest.UserDice(
                    [dice.First, dice.Second, dice.Third],
                    dice.Total,
                    SicboSuperRest.ResultTypeOf(dice),
                    round.Md5,
                    SicboSuperFrames.WireKey(round.Draw.Key),
                    SicboSuperFrames.KeyInsertAt,
                    round.Draw.KeyR)],
                [.. round.Gates.Select(gate => new SicboSuperRest.UserGate(
                    gate.GateId,
                    gate.Stake,
                    gate.Net,
                    raised.TryGetValue(gate.GateId, out var rich) ? rich.Payout : null,
                    raised.TryGetValue(gate.GateId, out var badge) ? (int)badge.Badge : null))],
                round.Net));
        }

        return new Reply<SicboSuperRest.UserHistoryData>(new SicboSuperRest.UserHistoryData(
            shown,
            (history.Total + size - 1) / size,
            page));
    }
}
