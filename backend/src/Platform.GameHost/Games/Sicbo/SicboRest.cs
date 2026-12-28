using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.Sicbo;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Sicbo's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-SICBO.md §2, docs/THIET-KE-SICBO.md §4.7):
/// its two history popups on the paths every cc30 bundle shares (<see cref="SicboHistory"/>, by gameId), its top winners and
/// its table's players. Answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body). Client sources are cited from
/// <c>Client/assets/</c>: BTC = cc-common/…/r025/BTConfig.ts, SR = cc-common/…/r003/serviceRest.ts, PA/PH/PTW =
/// cc30-sicbo-taiphu-3979/…/PopupAnalytic3979.ts, PopupHistory3979.ts, PopupTopWiner3979.ts.
/// </summary>
internal static class SicboRest
{
    /// <summary>BTC:248: "action/" + gameID, which Config3979.ts:36 sets to "3979".</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + "action/3979/getTopWinnersInfo";

    /// <summary>BTC:249, posted by the table's players list (BTPopupListUser.ts:150-170 → BGS:1744-1762).</summary>
    public const string TablePlayersPath = Cc30Rest.Prefix + "action/3979/getTablePlayers";

    /// <summary>The page the players list asks for (BTPopupListUser.ts:153, 165): fifteen rows.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>What the history popups send as gameId: "ktrng_" + GAME_ID (PA:259, PH:373).</summary>
    public const string HistoryGameId = "ktrng_3979";

    /// <summary>The most rounds or players one answer holds: the most the client asks for anywhere (BTC:252 STATISTIC_SIZE, PTW via BTPopupTopWinner.ts:89).</summary>
    public const int PageLimit = 100;

    /// <summary>The highest page number taken: far above any table's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 10_000;

    /// <summary>The most bytes of a page's body read: the client's is about forty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>The faces as the player history's dice are drawn: PH:525-546 maps these names, and nothing else, to a sprite.</summary>
    internal static readonly string[] FaceNames = ["NHAT", "NHI", "TAM", "TU", "NGU", "LUC"];

    /// <summary>
    /// Sicbo's history reads. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the clock and
    /// the business calendar), <c>AddPlatformIdentity</c> and the realtime services (<see cref="DatabaseWork"/>).
    /// </summary>
    public static IServiceCollection AddSicboRest(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new SicboHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), SicboVariants.TaiPhuGameId))
            .AddSingleton(provider => new SicboVirtualTop(
                provider.GetRequiredService<SicboHistoryStore>(),
                SicboVariants.TaiPhuGameId,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetService<SicboBotOptions>()))
            .AddSingleton<ICc30History, SicboHistory>();

    public static WebApplication MapSicboRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredService<SicboHistoryStore>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<SicboRoom>(),
            // The virtual top: with the virtual table on (SicboBotOptions, registered with Sicbo's bots); its own switch — the bot
            // settings' TopOn, or the option — at each answer (SicboVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetService<SicboBotOptions>() is { Enabled: true } ? app.Services.GetRequiredService<SicboVirtualTop>() : null);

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
    /// BTPopupTopWinner.ts:87-99, 136-157 (params size 100, c): data.winners[] of {rank, displayName, winAmount, avt}, best
    /// first; the popup has ten rows (BTPopupTopWinner.ts:71) and hides one whose amount is below 0
    /// (TopWinnerItem3979.ts:106). The net winnings of today's business day (as Tài Xỉu's ranking, docs/HOP-DONG-TAI-XIU.md
    /// §5), above 0 only — with the virtual top on (<see cref="SicboBotOptions.VirtualTopEnabled"/>), ranked by amount among its
    /// racers (<see cref="SicboVirtualTop"/>), each real winner with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => AuthenticatedAsync(http, rest, async (_, cancellationToken) =>
    {
        var count = Parameter(http.Request, "size", PageLimit, 1, PageLimit);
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
    /// The table's players list — the button by the seats, shown above seven players (BTPlayerManager.ts:310-321): a page of
    /// everybody at the table, the richest first (<see cref="SicboRoom.Everybody"/>), under data {currPage, totalPage,
    /// players}. A player is written as a seat is in <c>ps</c>, its money in hundredths: the client reads it with the table's
    /// multiplier (BTPlayerWriter.ts:71-88, 140-162), and drops itself and the seated. The page asked for is answered, at
    /// least 1 — the client shows nothing for a currPage of 0. Without this call the list's spinner never stopped (owner's
    /// web test, 2026-10-13).
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => AuthenticatedAsync(http, rest, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        var shown = page > pages ? [] : everybody.Skip((page - 1) * size).Take(size);
        return new Reply<TablePlayersData>(new TablePlayersData(page, pages, SicboFrames.Seats(shown)));
    });

    /// <summary>
    /// The page a players list asks for: the JSON body {currPage, pageSize} (SR:150-180 posts JSON). A few bytes: a body longer
    /// than <see cref="PageBodyLimit"/> is not the client's and is not read through; anything missing or not a whole number is
    /// the first page of <see cref="PlayersPageSize"/>.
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

    private static Task AuthenticatedAsync(HttpContext http, Rest rest, Func<Session, CancellationToken, Task<object>> answer) =>
        Cc30Rest.AuthenticatedAsync(http, rest.Common, answer);

    private static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        Cc30Rest.Parameter(request, name, fallback, min, max);

    /// <summary>Config3979.ts:61-65 TYPE_RESULT, PA:407-416: 3 Tài (11–17), 4 Xỉu (4–10), 11 Bão (a triple, whatever its total).</summary>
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

    internal sealed record LastResultsData([property: JsonPropertyName("resultList")] IReadOnlyList<LastResult> ResultList);

    /// <summary>In the order of the live item.</summary>
    internal sealed record LastResult(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("facesList")] IReadOnlyList<int> FacesList,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("keyR")] string KeyR,
        [property: JsonPropertyName("keyS")] string KeyS,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("prevBonusResults")] IReadOnlyList<BonusResult> PrevBonusResults,
        [property: JsonPropertyName("lastBonusCount")] long LastBonusCount,
        [property: JsonPropertyName("timeMilli")] long TimeMilli);

    internal sealed record BonusResult(
        [property: JsonPropertyName("gate")] int Gate,
        [property: JsonPropertyName("multiple")] int Multiple);

    internal sealed record UserHistoryData(
        [property: JsonPropertyName("resultList")] IReadOnlyList<UserRound> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    internal sealed record UserRound(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("result")] IReadOnlyList<UserDice> Result,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items,
        [property: JsonPropertyName("gain")] long Gain);

    internal sealed record UserDice(
        [property: JsonPropertyName("facesList")] IReadOnlyList<string> FacesList,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("keyR")] string KeyR,
        [property: JsonPropertyName("keyS")] string KeyS,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("bonusResults")] IReadOnlyList<BonusResult> BonusResults);

    internal sealed record UserGate(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("value")] long Value,
        [property: JsonPropertyName("gain")] long Gain);

    private sealed record TopWinnersData([property: JsonPropertyName("winners")] IReadOnlyList<Winner> Winners);

    /// <summary>BTPlayerWriter.ts:140-162: data.currPage (≥ 1), data.totalPage, data.players "id:name:avatar:hundredths:,…".</summary>
    private sealed record TablePlayersData(
        [property: JsonPropertyName("currPage")] int CurrPage,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("players")] string Players);

    private sealed record Winner(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("winAmount")] long WinAmount,
        [property: JsonPropertyName("avt")] string Avt);
}

/// <summary>Sicbo's two history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3979).</summary>
internal sealed class SicboHistory(SicboHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => SicboRest.HistoryGameId;

    /// <summary>
    /// PA:246-277 (params gameId, size 100, tableId, curPage 1) and ConnectAnalytic39773.ts:200-209 read
    /// <c>data.resultList[]</c> of {gameNum, score, resultType, facesList}, newest first: the chart draws <c>score</c> as the
    /// total (PA:298) and the faces as numbers (PA:304-305). The rest is the live answer's: key, keyR, keyS, md5,
    /// prevBonusResults, lastBonusCount, timeMilli.
    /// </summary>
    public async Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken)
    {
        var count = Cc30Rest.Parameter(request, "size", SicboRest.PageLimit, 1, SicboRest.PageLimit);
        var results = await database.BoundedAsync(ct => store.ReadLastResultsAsync(count, ct), cancellationToken);
        return new Reply<SicboRest.LastResultsData>(new SicboRest.LastResultsData([.. results.Select(result => new SicboRest.LastResult(
            Cc30Rest.GameNum(result.Gn),
            result.Draw.Dice.Total,
            SicboRest.ResultTypeOf(result.Draw.Dice),
            [result.Draw.Dice.First, result.Draw.Dice.Second, result.Draw.Dice.Third],
            result.Draw.Key,
            Commitment.KeyROf(result.Draw.Dice),
            Commitment.Separator,
            result.Md5,
            result.LastBonus is { } bonus ? [new SicboRest.BonusResult(bonus.GateId, bonus.Multiplier)] : [],
            result.LastBonusCount,
            result.OpensAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>
    /// PH:365-411: params gameId, size 1, curPage; reads data.curPage, data.totalPage and data.resultList[] — one round a
    /// page — of {gameNum, timeMilli, result[0]: {facesList as face NAMES (PH:487, 525-546), score, resultType, key, keyR,
    /// keyS, md5 (PH:492-497), bonusResults [{gate, multiple}] (PH:415-425)}, items [{code: the gate, value: its stake,
    /// gain: what it won less its stake, signed (PH:468-482, 506-510)}], gain}. A player's settled rounds only: an open
    /// round has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, SicboRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, SicboHistoryStore.MaxPlayerRounds);

        var history = await database.BoundedAsync(
            ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return new Reply<SicboRest.UserHistoryData>(new SicboRest.UserHistoryData(
            [.. history.Rounds.Select(round => new SicboRest.UserRound(
                Cc30Rest.GameNum(round.Gn),
                round.OpensAt.ToUnixTimeMilliseconds(),
                [new SicboRest.UserDice(
                    [SicboRest.FaceNames[round.Draw.Dice.First - 1], SicboRest.FaceNames[round.Draw.Dice.Second - 1], SicboRest.FaceNames[round.Draw.Dice.Third - 1]],
                    round.Draw.Dice.Total,
                    SicboRest.ResultTypeOf(round.Draw.Dice),
                    round.Draw.Key,
                    Commitment.KeyROf(round.Draw.Dice),
                    Commitment.Separator,
                    round.Md5,
                    round.Draw.Bonus is { } bonus ? [new SicboRest.BonusResult(bonus.GateId, bonus.Multiplier)] : [])],
                [.. round.Gates.Select(gate => new SicboRest.UserGate(gate.GateId, gate.Stake, gate.Net))],
                round.Net))],
            (history.Total + size - 1) / size,
            page));
    }
}
