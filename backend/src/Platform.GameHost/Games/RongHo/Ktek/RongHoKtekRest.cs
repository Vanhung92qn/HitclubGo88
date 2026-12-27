using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.RongHo;
using Games.RongHo.Ktek;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.RongHo;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// Rồng Hổ Ktek's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-RONG-HO-3919.md §8) — the portal's
/// door rewrites the bundle's own paths there (deploy/portal/Caddyfile, <c>@genbKtekRest</c>). Five paths in all, found by grepping the
/// bundle for <c>API_URL</c> (CFG:65-70): its two popups on paths every cc30 bundle shares — the statistics and the player's own rounds
/// (<see cref="RongHoKtekHistory"/>, by <c>gameId</c> ktrng_3919) —, its top winners, its table's player list, and the history window,
/// which is the player's and not the game's, so the cc30 layer serves it (<see cref="Cc30Rest.HistorySettingsPath"/>). Answered as
/// <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// <para>
/// 🔴 This bundle's statistics popup asks the SHARED <c>history/getStatisticHistoryFull</c>, not a path of its own as Baccarat Kim Tài
/// does, so it is answered through <see cref="ICc30History.StatisticsFullAsync"/> — by <c>gameId</c>, like the other two.
/// </para>
/// Client sources are cited from <c>Client/hitclub/assets/subgames/ktek_rng_3919/scripts/</c>: CFG = T365/Config3919.js,
/// PA = T402/PopupAnalytics3919.js, STC = T402/StatisticsControl3919.js, PH = T405/PopupHistory3919.js, HI = T405/HistoryItem3919.js,
/// HM = T405/HistoryMD53919.js, CIH = T405/CardInfoHistory3919.js, TOP = T403/PopupTopWinner3919.js, TWI = T403/TopWinnerItem3919.js,
/// LIST = T401/PopupListUser3919.js, GW = T368/GameWriter3919.js, DIR = T379/BTDirector3919.js.
/// </summary>
internal static class RongHoKtekRest
{
    /// <summary>CFG:67: "action/" + GAME_ID + "/getTopWinnersInfo".</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + "action/" + RongHoKtekWire.ServiceId + "/getTopWinnersInfo";

    /// <summary>CFG:68: posted by the table's player list, which pages it by scrolling (LIST:125, 157-165).</summary>
    public const string TablePlayersPath = Cc30Rest.Prefix + "action/" + RongHoKtekWire.ServiceId + "/getTablePlayers";

    /// <summary>What the popups send as gameId (PA:95, PH:111, TOP:68).</summary>
    public const string HistoryGameId = RongHoKtekWire.HistoryGameKey;

    /// <summary>
    /// The rounds the statistics are drawn from: what the client asks for (CFG:276 ANALYTICS_SIZE 120, sent as both
    /// <c>sizes</c> and <c>latestSize</c>) — the bead plate holds 6×20 and the big road 6×29 (CFG:291-297).
    /// </summary>
    public const int StatisticRounds = 120;

    /// <summary>The rows the top winners popup has (CFG:226-228 TOTAL_PLAYER 10); it sends no size of its own (TOP:66-71).</summary>
    public const int TopWinners = 10;

    /// <summary>The most rounds or rows one answer holds, whatever is asked for.</summary>
    public const int PageLimit = 200;

    /// <summary>The page the player list asks for (DIR:908-918, CFG's API_PARAM.DEFAULT_NUMBER_PLAYER_ON_LIST 15).</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The highest page number taken: far above any table's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 10_000;

    /// <summary>The most bytes of a page's body read: the client's is about forty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>
    /// Rồng Hổ Ktek's history reads, under 2507. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the
    /// clock and the business calendar), <c>AddPlatformIdentity</c> and the realtime services (<see cref="DatabaseWork"/>). The store is
    /// keyed by the game id: the family's other versions read the same tables with their own board.
    /// </summary>
    public static IServiceCollection AddRongHoKtekRest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddKeyedSingleton(RongHoKtekHosting.GameId, (provider, _) => new RongHoHistoryStore(
                provider.GetRequiredService<NpgsqlDataSource>(), RongHoKtekHosting.GameId, RongHoKtekBoard.Instance))
            .AddKeyedSingleton(RongHoKtekHosting.GameId, (provider, _) => new RongHoKtekVirtualTop(
                provider.GetRequiredKeyedService<RongHoHistoryStore>(RongHoKtekHosting.GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<RongHoOptions>(RongHoKtekHosting.GameId),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetRequiredKeyedService<RongHoKtekBotOptions>(RongHoKtekHosting.GameId)))
            .AddSingleton<ICc30History>(provider => new RongHoKtekHistory(
                provider.GetRequiredKeyedService<RongHoHistoryStore>(RongHoKtekHosting.GameId),
                provider.GetRequiredService<DatabaseWork>()));
    }

    public static WebApplication MapRongHoKtekRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<RongHoHistoryStore>(RongHoKtekHosting.GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredKeyedService<RongHoKtekRoom>(RongHoKtekHosting.GameId),
            // The virtual top: with this version's virtual table on; its own switch is asked at each answer (RongHoKtekVirtualTop.Shows).
            app.Services.GetRequiredKeyedService<RongHoKtekBotOptions>(RongHoKtekHosting.GameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<RongHoKtekVirtualTop>(RongHoKtekHosting.GameId)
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
    /// TOP:60-79, 82-89: <c>data.winners[]</c> of {rank, displayName, winAmount, isCU}, best first — the popup has ten rows
    /// (TOP:30-36) and shows an icon for the first three (TWI:37-41). The net winnings of today's business day, above 0 only, with this
    /// version's virtual racers among them while its virtual top is on (<see cref="RongHoKtekVirtualTop"/>). <c>isCU</c> highlights the
    /// caller's own row (TWI:35, 50-54), so the row is marked by player id and not by name.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (session, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", TopWinners, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<RongHoWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.Store.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return new Reply<TopWinnersData>(new TopWinnersData(
            [.. winners.Select((winner, index) => new Winner(index + 1, winner.DisplayName, winner.Net, winner.PlayerId == session.PlayerId))]));
    });

    /// <summary>
    /// The table's player list (LIST:157-183, GW:1289-1317): a page of everybody at the table, the richest first
    /// (<see cref="Cc30Table.Everybody"/>), under data {currPage, totalPage, players}. A row is written as a seat is in <c>ps</c> —
    /// id, name, avatar, money (GW:1361-1369 reads the first four fields) — and its money in WHOLE coins: the popup prints it as it
    /// comes. It drops the rows it already shows, its own and the seated. The page asked for is answered, at least 1: the client reads
    /// nothing for a currPage of 0 (GW:1292).
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        var shown = page > pages ? [] : everybody.Skip((page - 1) * size).Take(size);
        return new Reply<TablePlayersData>(new TablePlayersData(page, pages, RongHoKtekFrames.Seats(shown)));
    });

    /// <summary>
    /// The page a player list asks for: the JSON body {currPage, pageSize} (DIR:908-918 posts JSON). A few bytes: a body longer than
    /// <see cref="PageBodyLimit"/> is not the client's and is not read through; anything missing or not a whole number is the first page
    /// of <see cref="PlayersPageSize"/>.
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

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        Cc30RestServices Common,
        RongHoHistoryStore Store,
        BusinessCalendar Calendar,
        TimeProvider Time,
        RongHoKtekRoom Room,
        RongHoKtekVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// PA:68-90, 114-118 and STC:28-44 read data {latestList, totalItems, dts} — FLAT, with no block of its own around the counters:
    /// PA:80 hands <c>data</c> itself to the statistics control, which reads <c>totalItems</c> and <c>dts</c> off it.
    /// </summary>
    internal sealed record StatisticData(
        [property: JsonPropertyName("latestList")] IReadOnlyList<StatisticRound> LatestList,
        [property: JsonPropertyName("totalItems")] int TotalItems,
        [property: JsonPropertyName("dts")] IReadOnlyList<StatisticGate> Dts);

    /// <summary>
    /// One round of the roads. 🔴 Only <c>rs</c> is read of it — 1 Dragon, 2 Tiger, 3 Tie (GameDefine3919.js:10-14) — by every road
    /// (BigRoadItem3919.js:33-35, DishRoadItem3919.js:30, PA:72-79).
    /// </summary>
    internal sealed record StatisticRound([property: JsonPropertyName("rs")] int Rs);

    /// <summary>STC:34-42: one counter a result type — its type (1/2/3), how many rounds it won, and that as a percent.</summary>
    internal sealed record StatisticGate(
        [property: JsonPropertyName("type")] int Type,
        [property: JsonPropertyName("cWin")] int CWin,
        [property: JsonPropertyName("per")] int Per);

    internal sealed record UserHistoryData(
        [property: JsonPropertyName("resultList")] IReadOnlyList<UserRound> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    /// <summary>PH:123-134, 136-153: one settled round — its number, its time, its one result row and the player's gates.</summary>
    internal sealed record UserRound(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("result")] IReadOnlyList<UserCoup> Result,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items);

    /// <summary>
    /// PH:154-170 reads dragonCard / dragonScore / tigerCard / tigerScore, the two cards as OBJECTS it writes the outcome onto
    /// (CIH:19-30 then takes their <c>id</c>, the card's number in this bundle's own order); HM:128-157 reads md5, key, keyI, keyR off the
    /// same row. 🔴 <c>keyR</c> is made from the round's cards AS THEY STAND: a steered round reveals a key that no longer opens the hash
    /// it published, which is what the lever costs (contract §7, V1075 <c>steered</c>).
    /// </summary>
    internal sealed record UserCoup(
        [property: JsonPropertyName("dragonCard")] UserCard DragonCard,
        [property: JsonPropertyName("dragonScore")] int DragonScore,
        [property: JsonPropertyName("tigerCard")] UserCard TigerCard,
        [property: JsonPropertyName("tigerScore")] int TigerScore,
        [property: JsonPropertyName("md5")] string? Md5,
        [property: JsonPropertyName("key")] string? Key,
        [property: JsonPropertyName("keyI")] int KeyI,
        [property: JsonPropertyName("keyR")] string KeyR);

    /// <summary>CIH:22-27: the sprite frame of the popup's card atlas, named by the card's number (0 to 51).</summary>
    internal sealed record UserCard([property: JsonPropertyName("id")] int Id);

    /// <summary>
    /// HI:1-12: the gate by its ID — a number, not a name (PH:186-196 does <c>Number(t.code)</c> and looks it up in
    /// CFG:234-235 LEFT_CODE / RIGHT_CODE, the nineteen gates split between the popup's two columns) —, its stake in whole coins and what
    /// it netted, signed.
    /// </summary>
    internal sealed record UserGate(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("value")] long Value,
        [property: JsonPropertyName("gain")] long Gain);

    private sealed record TopWinnersData([property: JsonPropertyName("winners")] IReadOnlyList<Winner> Winners);

    /// <summary>TWI:22-35: no avatar of its own — the row is a rank, a name, an amount, and whether it is the caller's.</summary>
    private sealed record Winner(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("winAmount")] long WinAmount,
        [property: JsonPropertyName("isCU")] bool IsCu);

    /// <summary>GW:1292-1309: data.currPage (≥ 1), data.totalPage, data.players "id:name:avatar:coins,…".</summary>
    private sealed record TablePlayersData(
        [property: JsonPropertyName("currPage")] int CurrPage,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("players")] string Players);
}

/// <summary>Rồng Hổ Ktek's popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3919).</summary>
internal sealed class RongHoKtekHistory(RongHoHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => RongHoKtekRest.HistoryGameId;

    /// <summary>
    /// <c>history/getLastResult</c>: this bundle never asks it — its roads come from the statistics call below (CFG:65-70 has no
    /// LAST_RESULT path). Answered with no result, as an id no game of the host serves is.
    /// </summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new Reply<NoStatistics>(new NoStatistics([])));

    /// <summary>
    /// PA:91-105 and GameDirector3919.js:604-620 (params gameId, tableId, sizes, latestSize, and the table's <c>gn</c> from the mini
    /// panel): the roads and the gate counters of the table, from any caller — nothing in it is a player's. A round before its result
    /// phase is never among them (<see cref="RongHoHistoryStore.ReadLastResultsAsync"/>).
    /// <para>
    /// 🔴 <c>latestList</c> goes NEWEST FIRST: PA:117 reverses it before PA:72-79 draws, and the road builders read it oldest first.
    /// </para>
    /// </summary>
    public async Task<object> StatisticsFullAsync(HttpRequest request, Session? player, CancellationToken cancellationToken)
    {
        var road = Cc30Rest.Parameter(request, "latestSize", RongHoKtekRest.StatisticRounds, 1, RongHoKtekRest.PageLimit);
        var counted = Cc30Rest.Parameter(request, "sizes", RongHoKtekRest.StatisticRounds, 1, RongHoKtekRest.PageLimit);
        var results = await database.BoundedAsync(ct => store.ReadLastResultsAsync(Math.Max(road, counted), ct), cancellationToken);
        var types = results.Take(counted).CountBy(result => result.Coup.ResultCode).ToDictionary();
        var total = Math.Min(counted, results.Count);
        return new Reply<RongHoKtekRest.StatisticData>(new RongHoKtekRest.StatisticData(
            [.. results.Take(road).Select(result => new RongHoKtekRest.StatisticRound(result.Coup.ResultCode))],
            total,
            [.. new[] { RongHoKtekWire.Dragon, RongHoKtekWire.Tiger, RongHoKtekWire.Tie }.Select(type =>
                new RongHoKtekRest.StatisticGate(type, types.GetValueOrDefault(type), Percent(types.GetValueOrDefault(type), total)))]));
    }

    /// <summary>
    /// PH:106-121 (params gameId, size 1, curPage): one round a page, with its cards, its commitment and the player's gates. A player's
    /// settled rounds only: an open round has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, RongHoKtekRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, RongHoHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(
            ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return new Reply<RongHoKtekRest.UserHistoryData>(new RongHoKtekRest.UserHistoryData(
            [.. history.Rounds.Select(round => new RongHoKtekRest.UserRound(
                RongHoKtekFrames.GameNumber(round.Gn),
                round.FirstBetAt.ToUnixTimeMilliseconds(),
                [Coup(round)],
                [.. round.Gates.Select(gate => new RongHoKtekRest.UserGate(gate.Gate, gate.Stake, gate.Net))]))],
            (history.Total + size - 1) / size,
            page));
    }

    /// <summary>The round's cards and its commitment, as one row of <c>result</c>.</summary>
    private static RongHoKtekRest.UserCoup Coup(RongHoPlayerRound round) => new(
        new RongHoKtekRest.UserCard(RongHoKtekCards.Code(round.Coup.DragonCard)),
        round.Coup.DragonCard.Rank,
        new RongHoKtekRest.UserCard(RongHoKtekCards.Code(round.Coup.TigerCard)),
        round.Coup.TigerCard.Rank,
        round.Commitment?.Md5,
        round.Commitment?.Key,
        round.Commitment?.KeyIndex ?? 0,
        RongHoKtekCommitment.KeyROf(round.Coup));

    /// <summary>The share of <paramref name="total"/> that <paramref name="count"/> is, as whole per cent (STC:51-53 prints it and appends "%").</summary>
    private static int Percent(int count, int total) =>
        total == 0 ? 0 : (int)Math.Round(count * 100.0 / total, MidpointRounding.AwayFromZero);
}
