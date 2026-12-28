using System.Globalization;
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
using Platform.Protocol.Sicbo.Dragon;

namespace Platform.GameHost.Games.Sicbo.Dragon;

/// <summary>
/// Sicbo Dragon's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §10) — the portal's door
/// rewrites the bundle's own paths there (deploy/portal/Caddyfile, <c>@genbKtekRest</c>). Five paths in all, found by grepping the bundle for
/// <c>url:</c>: its two history popups on the paths every cc30 bundle shares (<see cref="SicboDragonHistory"/>, by <c>gameId</c>
/// ktrng_3998), its top winners, its table's player list, and the history window — which is the player's, not the game's, so the cc30 layer
/// serves it (<see cref="Cc30Rest.HistorySettingsPath"/>). Answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// <para>
/// Two shapes differ from Tài Phú's, both read from this bundle:
/// </para>
/// <list type="bullet">
/// <item>the player history's <c>items[].code</c> is a gate NAME, not a gate id (HistoryPopup3998.js:344-525 switches on "EVEN", "PAIR_3",
///   "NUMBERS_45", "SUM_11"…; <see cref="CodeOf"/>);</item>
/// <item>its <c>result[0].key</c> is ONE string — the whole hashed string — which the popup splits itself at seven characters
///   (HistoryPopup3998.js:551-559, <see cref="SicboDragonFrames.HistoryKey"/>), so the copy button yields what the commitment hashed.</item>
/// </list>
/// Client sources are cited from <c>Client/hitclub/assets/</c>: HP = subgames/ktek_rng_3998/scripts/T413/HistoryPopup3998.js,
/// TOP = …/T413/TopWinners3998.js, LIST = …/T414/ListUserPopupController3998.js, GL = …/T411/GameLayer3998.js,
/// SP = …/T411/StatisticPanel3998.js.
/// </summary>
internal static class SicboDragonRest
{
    /// <summary>TOP:144-146: "action/" + GAME_ID + "/getTopWinnersInfo".</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + "action/" + SicboDragonWire.ServiceId + "/getTopWinnersInfo";

    /// <summary>LIST:61, 95: posted by the table's player list, which pages it by scrolling.</summary>
    public const string TablePlayersPath = Cc30Rest.Prefix + "action/" + SicboDragonWire.ServiceId + "/getTablePlayers";

    /// <summary>What the history popups send as gameId (DIR:1226, RV:180).</summary>
    public const string HistoryGameId = SicboDragonWire.HistoryGameKey;

    /// <summary>The page the player list asks for (LIST:66-69, 99-103): fifteen rows.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The most rounds or winners one answer holds: the most the client asks for anywhere (GL:499-507 size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The highest page number taken: far above any table's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 10_000;

    /// <summary>The most bytes of a page's body read: the client's is about sixty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>The faces as the player history's dice are drawn: HP:620-645 maps these names, and nothing else, to a sprite.</summary>
    internal static readonly string[] FaceNames = ["NHAT", "NHI", "TAM", "TU", "NGU", "LUC"];

    /// <summary>
    /// Dragon's history reads, under 2407. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the clock and
    /// the business calendar), <c>AddPlatformIdentity</c> and the realtime services (<see cref="DatabaseWork"/>).
    /// </summary>
    public static IServiceCollection AddSicboDragonRest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddKeyedSingleton(SicboDragonHosting.GameId, (provider, _) => new SicboHistoryStore(
                provider.GetRequiredService<NpgsqlDataSource>(), SicboDragonHosting.GameId))
            .AddKeyedSingleton(SicboDragonHosting.GameId, (provider, _) => new SicboVirtualTop(
                provider.GetRequiredKeyedService<SicboHistoryStore>(SicboDragonHosting.GameId),
                SicboDragonHosting.GameId,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetRequiredKeyedService<SicboBotOptions>(SicboDragonHosting.GameId)))
            .AddSingleton<ICc30History>(provider => new SicboDragonHistory(
                provider.GetRequiredKeyedService<SicboHistoryStore>(SicboDragonHosting.GameId),
                provider.GetRequiredService<DatabaseWork>()));
    }

    public static WebApplication MapSicboDragonRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<SicboHistoryStore>(SicboDragonHosting.GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredKeyedService<SicboRoom>(SicboDragonHosting.GameId),
            // The virtual top: with this version's virtual table on; its own switch is asked at each answer (SicboVirtualTop.Shows).
            app.Services.GetRequiredKeyedService<SicboBotOptions>(SicboDragonHosting.GameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<SicboVirtualTop>(SicboDragonHosting.GameId)
                : null);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// TOP:144-215 (params size 10): <c>data.winners[]</c> of {rank, displayName, winAmount}, best first — the popup has ten rows
    /// (TOP:126-137) and shows an icon for the first three. The net winnings of today's business day (as Tài Phú's), above 0 only, with this
    /// version's virtual racers among them while its virtual top is on (<see cref="SicboVirtualTop"/>).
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
    /// The table's player list (LIST:56-105): a page of everybody at the table, the richest first (<see cref="SicboRoom.Everybody"/>), under
    /// data {currPage, totalPage, players}. A row is written as a seat is in <c>ps</c> — name, avatar, money, eui — and its money in WHOLE
    /// coins: the popup prints it with convertNumberToK as it comes (UserInRoomController3998.js:36-45) and sorts on it
    /// (LIST:243-255). It drops the rows it already shows, its own and the seated. The page asked for is answered, at least 1 — the client
    /// reads nothing for a currPage of 0 (LIST:72-77).
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        var shown = page > pages ? [] : everybody.Skip((page - 1) * size).Take(size);
        return new Reply<TablePlayersData>(new TablePlayersData(
            page, pages, SicboDragonFrames.Seats(shown.Select(seat => new SicboDragonSeat(seat.PlayerId, seat.DisplayName, seat.Avatar, seat.Money)))));
    });

    /// <summary>
    /// The page a player list asks for: the JSON body {playerId, currPage, pageSize} (LIST:66-69 posts JSON). A few bytes: a body longer than
    /// <see cref="PageBodyLimit"/> is not the client's and is not read through; anything missing or not a whole number is the first page of
    /// <see cref="PlayersPageSize"/>.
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

    /// <summary>
    /// The gate as this bundle's player history names it (HP:344-525, which switches on the name and shows nothing for one it does not know):
    /// EVEN · ODD · BIG · SMALL · PAIR_&lt;face&gt; · TRIPLE_ANY · TRIPLE_&lt;face&gt; · NUMBERS_&lt;low&gt;&lt;high&gt; · NUMBER_&lt;face&gt; ·
    /// SUM_&lt;total&gt; — fifty-two names for the family's fifty-two gates, in its order (Gate.cs:68-110).
    /// </summary>
    internal static string CodeOf(Gate gate) => gate.Kind switch
    {
        GateKind.Even => "EVEN",
        GateKind.Odd => "ODD",
        GateKind.Tai => "BIG",
        GateKind.Xiu => "SMALL",
        GateKind.SpecificDouble => "PAIR_" + gate.Face.ToString(CultureInfo.InvariantCulture),
        GateKind.AnyTriple => "TRIPLE_ANY",
        GateKind.SpecificTriple => "TRIPLE_" + gate.Face.ToString(CultureInfo.InvariantCulture),
        GateKind.TwoDiceCombination => string.Create(CultureInfo.InvariantCulture, $"NUMBERS_{gate.Face}{gate.OtherFace}"),
        GateKind.SingleFace => "NUMBER_" + gate.Face.ToString(CultureInfo.InvariantCulture),
        GateKind.Total => "SUM_" + gate.Total.ToString(CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate.Kind, "Unknown gate kind."),
    };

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

    /// <summary>SP:324-361 reads data.resultList[] of {gameNum, score, resultType, facesList}, newest first.</summary>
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

    /// <summary>HP:326-342: one settled round — its number, its time, its one result row, its gates and what it netted.</summary>
    internal sealed record UserRound(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("result")] IReadOnlyList<UserDice> Result,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items,
        [property: JsonPropertyName("gain")] long Gain);

    /// <summary>HP:590-596 draws the faces by NAME; HP:536-559 shows md5 and splits the ONE key at seven characters.</summary>
    internal sealed record UserDice(
        [property: JsonPropertyName("facesList")] IReadOnlyList<string> FacesList,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("md5")] string Md5);

    /// <summary>HP:580-588: the gate by NAME (<see cref="CodeOf"/>), its stake in whole coins, and what it netted, signed.</summary>
    internal sealed record UserGate(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("value")] long Value,
        [property: JsonPropertyName("gain")] long Gain);

    private sealed record TopWinnersData([property: JsonPropertyName("winners")] IReadOnlyList<Winner> Winners);

    private sealed record Winner(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("winAmount")] long WinAmount,
        [property: JsonPropertyName("avt")] string Avt);

    /// <summary>LIST:70-78: data.currPage (≥ 1), data.totalPage, data.players "name:avatar:coins:eui,…".</summary>
    private sealed record TablePlayersData(
        [property: JsonPropertyName("currPage")] int CurrPage,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("players")] string Players);
}

/// <summary>Sicbo Dragon's two history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3998).</summary>
internal sealed class SicboDragonHistory(SicboHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => SicboDragonRest.HistoryGameId;

    /// <summary>
    /// GL:497-516 (params gameId, size 100, tableId, curPage 1) and SP:324-361 read <c>data.resultList[]</c> of
    /// {gameNum, score, resultType, facesList}, newest first: the chart draws <c>score</c> as the total and the faces as numbers.
    /// </summary>
    public async Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken)
    {
        var count = Cc30Rest.Parameter(request, "size", SicboDragonRest.PageLimit, 1, SicboDragonRest.PageLimit);
        var results = await database.BoundedAsync(ct => store.ReadLastResultsAsync(count, ct), cancellationToken);
        return new Reply<SicboDragonRest.LastResultsData>(new SicboDragonRest.LastResultsData([.. results.Select(result => new SicboDragonRest.LastResult(
            SicboDragonFrames.GameNumber(result.Gn),
            result.Draw.Dice.Total,
            SicboDragonRest.ResultTypeOf(result.Draw.Dice),
            [result.Draw.Dice.First, result.Draw.Dice.Second, result.Draw.Dice.Third],
            result.OpensAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>
    /// HP:290-342 (params gameId, size 1, curPage): one round a page, with its gates by NAME and its commitment as ONE key. A player's settled
    /// rounds only: an open round has no result, a voided one none to show. 🔴 <c>keyR</c> is the round's STORED visible half — the dice it
    /// committed to, which an admin lever may have steered away from the board's — so a player who recomputes the MD5 sees the steer
    /// (contract §7.4).
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, SicboDragonRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, SicboHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(
            ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return new Reply<SicboDragonRest.UserHistoryData>(new SicboDragonRest.UserHistoryData(
            [.. history.Rounds.Select(round => new SicboDragonRest.UserRound(
                SicboDragonFrames.GameNumber(round.Gn),
                round.OpensAt.ToUnixTimeMilliseconds(),
                [new SicboDragonRest.UserDice(
                    [.. new[] { round.Draw.Dice.First, round.Draw.Dice.Second, round.Draw.Dice.Third }.Select(face => SicboDragonRest.FaceNames[face - 1])],
                    round.Draw.Dice.Total,
                    SicboDragonRest.ResultTypeOf(round.Draw.Dice),
                    SicboDragonFrames.HistoryKey(round.Draw.KeyR, round.Draw.Key),
                    round.Md5)],
                [.. round.Gates.Select(gate => new SicboDragonRest.UserGate(SicboDragonRest.CodeOf(Gates.Of(gate.GateId)), gate.Stake, gate.Net))],
                round.Net))],
            (history.Total + size - 1) / size,
            page));
    }
}
