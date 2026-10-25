using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.Sicbo;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// The REST calls of the cc30 framework under <see cref="Prefix"/> (docs/HOP-DONG-SICBO.md §1–2, docs/THIET-KE-SICBO.md §4.7):
/// the remote configuration the client replaces its own with, the token login that comes before its socket, and Sicbo's
/// three history popups. Client sources are cited from <c>Client/assets/</c>: BTC = cc-common/…/r025/BTConfig.ts,
/// SR = cc-common/…/r003/serviceRest.ts, BGS = cc-common/…/r023/BTGameState.ts, GN = _restored_scripts/_chunks_common/
/// game-network.ts, PA/PH/PTW = cc30-sicbo-taiphu-3979/…/PopupAnalytic3979.ts, PopupHistory3979.ts, PopupTopWiner3979.ts.
/// </summary>
/// <remarks>
/// <para>
/// Every popup call goes through BTDirector's CALL_API → BGS:1633-1659 → SR.getWithHeader with the raw access token in
/// Authorization (no "Bearer"). The client has no answer of its own for a token refused there: any status but 200 calls its
/// error callback (SR:105-106), which the popups show as "data error". So a token that names no live login is answered
/// 401 with NO body — with one, SR:105 would first hand the popup the body and then the error. A database that could not
/// answer is 503, also without a body: the same toast, and the log says which. The login reads its own: no
/// <c>data.userId</c> ⇒ "cannot authenticate" (GN:848, 860-871 → GN:749).
/// </para>
/// <para>
/// Every database query of these calls goes through the host's database door (<see cref="DatabaseWork"/>), as the sockets'
/// do. Money on these answers is in whole coins, as the client shows it: the wallet is compared with bets in coins
/// (bt-betting-gate-manager.ts:45-47; GN:611, 615-618 apply no multiplier) and the popups print amounts as they come
/// (PH:475, TopWinnerItem3979.ts:105) — the /100 of EnumCurrency.ts:17-23 is the table frames' (<c>ps</c>, <c>tbd</c>…).
/// </para>
/// </remarks>
internal static partial class SicboRest
{
    /// <summary>Where API_URL points: the client appends BTC:243-250's paths to it.</summary>
    public const string Prefix = "/cc30/";

    /// <summary>The remote configuration (loadConfigAsync.ts:37-43, read by endpoints.json's mock.REMOTE_CONFIG_URL_FULL).</summary>
    public const string ConfigPath = Prefix + "config.json";

    /// <summary>globalNetwork.ts:52: urlVerifyToken "auth/token/login", posted by GN:827-874.</summary>
    public const string LoginPath = Prefix + "auth/token/login";

    /// <summary>BTC:246.</summary>
    public const string LastResultPath = Prefix + "history/getLastResult";

    /// <summary>BTC:247.</summary>
    public const string UserHistoryPath = Prefix + "history/getUserHistory";

    /// <summary>BTC:248: "action/" + gameID, which Config3979.ts:36 sets to "3979".</summary>
    public const string TopWinnersPath = Prefix + "action/3979/getTopWinnersInfo";

    /// <summary>BTC:249, posted by the table's players list (BTPopupListUser.ts:150-170 → BGS:1744-1762).</summary>
    public const string TablePlayersPath = Prefix + "action/3979/getTablePlayers";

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

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    /// <summary>The faces as the player history's dice are drawn: PH:525-546 maps these names, and nothing else, to a sprite.</summary>
    private static readonly string[] FaceNames = ["NHAT", "NHI", "TAM", "TU", "NGU", "LUC"];

    /// <summary>
    /// Sicbo's history reads. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the clock and
    /// the business calendar), <c>AddPlatformIdentity</c> and the realtime services (<see cref="DatabaseWork"/>).
    /// </summary>
    public static IServiceCollection AddSicboRest(this IServiceCollection services) =>
        services.AddSingleton<SicboHistoryStore>().AddSingleton<SicboVirtualTop>();

    public static WebApplication MapSicboRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rest = new Rest(
            app.Services.GetRequiredService<IIdentityService>(),
            app.Services.GetRequiredService<ILedgerAccounts>(),
            app.Services.GetRequiredService<SicboHistoryStore>(),
            app.Services.GetRequiredService<DatabaseWork>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<SicboRoom>(),
            // The virtual top: with the virtual table on and its own switch (SicboBotOptions, registered with Sicbo's bots).
            app.Services.GetService<SicboBotOptions>() is { Enabled: true, VirtualTopEnabled: true } ? app.Services.GetRequiredService<SicboVirtualTop>() : null,
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SicboRest)));

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(ConfigPath, ConfigAsync);
        app.MapPost(LoginPath, (HttpContext http) => LoginAsync(http, rest));
        app.MapGet(LastResultPath, (HttpContext http) => LastResultsAsync(http, rest));
        app.MapGet(UserHistoryPath, (HttpContext http) => UserHistoryAsync(http, rest));
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The configuration the client REPLACES its own with (loadConfigAsync.ts:74-80): what it reads of it on Sicbo's path —
    /// API_URL and SOCKET_URL (globalNetwork.ts:38-40), USER_TOKEN, the localStorage key of the token (connectNetwork.ts:20-25)
    /// and IS_PRODUCTION (gameCommonUtils.ts:113-118: back to the lobby through the integration's event, as the bundled
    /// appConfig.ts:16-18 says). Plain: decoded only with IS_DECODE (loadConfigAsync.ts:90-96). Every other key it reads is
    /// read for its absence (LOGIN_IFRAME, DEV_ENV, ENABLE_BGM/SFX: connectNetwork.ts:21-25, 52; SoundPlayerImpl.ts:271-274).
    /// SOCKET_URL is the host alone: the client opens SOCKET_URL + "/?token=…" (GN:1223), so socket.io's /socket.io/ is
    /// at the root.
    /// </summary>
    private static Task ConfigAsync(HttpContext http)
    {
        var host = http.Request.Host.ToUriComponent();
        return WriteAsync(http, StatusCodes.Status200OK, new RemoteConfig($"https://{host}{Prefix}", $"wss://{host}", "user_token", IsProduction: true));
    }

    /// <summary>
    /// GN:827-874 posts form fields <c>token</c> and <c>device</c> and reads <c>data</c>: userId (its presence is the
    /// success), token, displayName, and wallet / walletVersion / pWallet through parseInt (GN:848-857); the rest is the live
    /// answer's (docs/HOP-DONG-SICBO.md §2). The token is the lobby's access token, answered back as it came: the client
    /// sends it on every REST call after this one (BGS:1655).
    /// </summary>
    private static Task LoginAsync(HttpContext http, Rest rest) => RespondAsync(http, rest, async cancellationToken =>
    {
        var token = http.Request.HasFormContentType
            ? (await http.Request.ReadFormAsync(cancellationToken)).TryGetValue("token", out var value) ? value.ToString() : string.Empty
            : string.Empty;
        var session = await rest.Database.BoundedAsync(ct => rest.Identity.AuthenticateAccessTokenAsync(token, ct), cancellationToken);
        if (session is null)
        {
            return null;
        }

        var balances = await rest.Database.BoundedAsync(ct => rest.Ledger.ReadPlayerBalancesAsync([session.PlayerId], ct), cancellationToken);
        var main = balances.Count == 1 ? balances[0] : throw new InvalidOperationException($"Player {session.PlayerId} has no ledger accounts.");
        return new Reply<LoginData>(new LoginData(
            WalletType: ["main"],
            Languages: ["en"],
            Token: token,
            DisplayName: session.DisplayName,
            // Coins, as a string (GN:850 parseInt); its version is the account's place in its history, which every later
            // balance the client is sent is compared with (GN:611: an older version is ignored).
            Wallet: main.Gold.ToString(CultureInfo.InvariantCulture),
            UserId: session.PlayerId.ToString(CultureInfo.InvariantCulture),
            WalletVersion: main.GoldSeq.ToString(CultureInfo.InvariantCulture),
            Avatar: AvatarOf(session.PlayerId),
            Type: "USER",
            PWallet: "0",
            Currency: "VND",
            Market: "vn"));
    });

    /// <summary>
    /// PA:246-277 (params gameId, size 100, tableId, curPage 1) and ConnectAnalytic39773.ts:200-209 read
    /// <c>data.resultList[]</c> of {gameNum, score, resultType, facesList}, newest first: the chart draws <c>score</c> as the
    /// total (PA:298) and the faces as numbers (PA:304-305). The rest is the live answer's: key, keyR, keyS, md5,
    /// prevBonusResults, lastBonusCount, timeMilli. Another game's id is answered with no result.
    /// </summary>
    private static Task LastResultsAsync(HttpContext http, Rest rest) => AuthenticatedAsync(http, rest, async (_, cancellationToken) =>
    {
        if (http.Request.Query["gameId"].ToString() != HistoryGameId)
        {
            return new Reply<LastResultsData>(new LastResultsData([]));
        }

        var count = Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var results = await rest.Database.BoundedAsync(ct => rest.Store.ReadLastResultsAsync(count, ct), cancellationToken);
        return new Reply<LastResultsData>(new LastResultsData([.. results.Select(result => new LastResult(
            GameNum(result.Gn),
            result.Draw.Dice.Total,
            ResultTypeOf(result.Draw.Dice),
            [result.Draw.Dice.First, result.Draw.Dice.Second, result.Draw.Dice.Third],
            result.Draw.Key,
            Commitment.KeyROf(result.Draw.Dice),
            Commitment.Separator,
            result.Draw.Md5,
            result.LastBonus is { } bonus ? [new BonusResult(bonus.GateId, bonus.Multiplier)] : [],
            result.LastBonusCount,
            result.OpensAt.ToUnixTimeMilliseconds()))]));
    });

    /// <summary>
    /// PH:365-411: params gameId, size 1, curPage; reads data.curPage, data.totalPage and data.resultList[] — one round a
    /// page — of {gameNum, timeMilli, result[0]: {facesList as face NAMES (PH:487, 525-546), score, resultType, key, keyR,
    /// keyS, md5 (PH:492-497), bonusResults [{gate, multiple}] (PH:415-425)}, items [{code: the gate, value: its stake,
    /// gain: what it won less its stake, signed (PH:468-482, 506-510)}], gain}. A player's settled rounds only: an open
    /// round has no result, a voided one none to show.
    /// </summary>
    private static Task UserHistoryAsync(HttpContext http, Rest rest) => AuthenticatedAsync(http, rest, async (session, cancellationToken) =>
    {
        var size = Parameter(http.Request, "size", 1, 1, PageLimit);
        var page = Parameter(http.Request, "curPage", 1, 1, SicboHistoryStore.MaxPlayerRounds);
        if (http.Request.Query["gameId"].ToString() != HistoryGameId)
        {
            return new Reply<UserHistoryData>(new UserHistoryData([], 0, page));
        }

        var history = await rest.Database.BoundedAsync(
            ct => rest.Store.ReadPlayerHistoryAsync(session.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return new Reply<UserHistoryData>(new UserHistoryData(
            [.. history.Rounds.Select(round => new UserRound(
                GameNum(round.Gn),
                round.OpensAt.ToUnixTimeMilliseconds(),
                [new UserDice(
                    [FaceNames[round.Draw.Dice.First - 1], FaceNames[round.Draw.Dice.Second - 1], FaceNames[round.Draw.Dice.Third - 1]],
                    round.Draw.Dice.Total,
                    ResultTypeOf(round.Draw.Dice),
                    round.Draw.Key,
                    Commitment.KeyROf(round.Draw.Dice),
                    Commitment.Separator,
                    round.Draw.Md5,
                    round.Draw.Bonus is { } bonus ? [new BonusResult(bonus.GateId, bonus.Multiplier)] : [])],
                [.. round.Gates.Select(gate => new UserGate(gate.GateId, gate.Stake, gate.Net))],
                round.Net))],
            (history.Total + size - 1) / size,
            page));
    });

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
        if (rest.Top is { } top)
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return new Reply<TopWinnersData>(new TopWinnersData(
            [.. winners.Select((winner, index) => new Winner(index + 1, winner.DisplayName, winner.Net, AvatarOf(winner.PlayerId)))]));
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

    // ---------------------------------------------------------------------------------------------------------------------
    // Answering
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Authenticates the raw Authorization header (BGS:1654-1656), then answers what <paramref name="answer"/> builds.</summary>
    private static Task AuthenticatedAsync(HttpContext http, Rest rest, Func<Session, CancellationToken, Task<object>> answer) =>
        RespondAsync(http, rest, async cancellationToken =>
        {
            var token = http.Request.Headers.Authorization.ToString();
            var session = await rest.Database.BoundedAsync(ct => rest.Identity.AuthenticateAccessTokenAsync(token, ct), cancellationToken);
            return session is null ? null : await answer(session, cancellationToken);
        });

    /// <summary>
    /// 200 with the reply; 401 without a body when there is none (the token named no live login); 503 without a body when
    /// it could not be built. The check of the token reads the database like the answer, inside the same try (as
    /// LobbyEndpoints: review P5.6 round 4, D4-7).
    /// </summary>
    private static async Task RespondAsync(HttpContext http, Rest rest, Func<CancellationToken, Task<object?>> reply)
    {
        object? body;
        int status;
        try
        {
            body = await reply(http.RequestAborted);
            status = body is null ? StatusCodes.Status401Unauthorized : StatusCodes.Status200OK;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            if (DatabaseWork.IsTransient(ex))
            {
                Log.AnswerUnavailable(rest.Logger, http.Request.Path.ToString(), DatabaseWork.Describe(ex));
            }
            else
            {
                Log.AnswerFailed(rest.Logger, ex, http.Request.Path.ToString());
            }

            body = null;
            status = StatusCodes.Status503ServiceUnavailable;
        }

        await WriteAsync(http, status, body);
    }

    private static async Task WriteAsync(HttpContext http, int status, object? body)
    {
        var response = http.Response;
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        if (body is not null)
        {
            response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(response.Body, body, body.GetType(), Json, http.RequestAborted);
        }
    }

    /// <summary>A whole-number query parameter within [<paramref name="min"/>, <paramref name="max"/>]; <paramref name="fallback"/> when absent or not a number.</summary>
    private static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    /// <summary>The game number as players see it (docs/HOP-DONG-SICBO.md §6 <c>gn</c>; live "#2767588").</summary>
    private static string GameNum(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Config3979.ts:61-65 TYPE_RESULT, PA:407-416: 3 Tài (11–17), 4 Xỉu (4–10), 11 Bão (a triple, whatever its total).</summary>
    private static int ResultTypeOf(Dice dice) => dice.IsTriple ? 11 : dice.Total >= 11 ? 3 : 4;

    /// <summary>The player's avatar by name ("avatar_NN"), the one the lobby shows it with (<see cref="Avatars.UrlFor"/>).</summary>
    private static string AvatarOf(long playerId) => Path.GetFileNameWithoutExtension(Avatars.UrlFor(playerId));

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        IIdentityService Identity,
        ILedgerAccounts Ledger,
        SicboHistoryStore Store,
        DatabaseWork Database,
        BusinessCalendar Calendar,
        TimeProvider Time,
        SicboRoom Room,
        SicboVirtualTop? Top,
        ILogger Logger);

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    private sealed record RemoteConfig(
        [property: JsonPropertyName("API_URL")] string ApiUrl,
        [property: JsonPropertyName("SOCKET_URL")] string SocketUrl,
        [property: JsonPropertyName("USER_TOKEN")] string UserToken,
        [property: JsonPropertyName("IS_PRODUCTION")] bool IsProduction);

    /// <summary>Every answer of the calls is <c>{data: …}</c> (GN:847, SR:65-67 → the popups' <c>t.data</c>).</summary>
    private sealed record Reply<T>([property: JsonPropertyName("data")] T Data);

    /// <summary>In the order of the live answer.</summary>
    private sealed record LoginData(
        [property: JsonPropertyName("walletType")] IReadOnlyList<string> WalletType,
        [property: JsonPropertyName("languages")] IReadOnlyList<string> Languages,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("wallet")] string Wallet,
        [property: JsonPropertyName("userId")] string UserId,
        [property: JsonPropertyName("walletVersion")] string WalletVersion,
        [property: JsonPropertyName("avatar")] string Avatar,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("pWallet")] string PWallet,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("market")] string Market);

    private sealed record LastResultsData([property: JsonPropertyName("resultList")] IReadOnlyList<LastResult> ResultList);

    /// <summary>In the order of the live item.</summary>
    private sealed record LastResult(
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

    private sealed record BonusResult(
        [property: JsonPropertyName("gate")] int Gate,
        [property: JsonPropertyName("multiple")] int Multiple);

    private sealed record UserHistoryData(
        [property: JsonPropertyName("resultList")] IReadOnlyList<UserRound> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    private sealed record UserRound(
        [property: JsonPropertyName("gameNum")] string GameNum,
        [property: JsonPropertyName("timeMilli")] long TimeMilli,
        [property: JsonPropertyName("result")] IReadOnlyList<UserDice> Result,
        [property: JsonPropertyName("items")] IReadOnlyList<UserGate> Items,
        [property: JsonPropertyName("gain")] long Gain);

    private sealed record UserDice(
        [property: JsonPropertyName("facesList")] IReadOnlyList<string> FacesList,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("resultType")] int ResultType,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("keyR")] string KeyR,
        [property: JsonPropertyName("keyS")] string KeyS,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("bonusResults")] IReadOnlyList<BonusResult> BonusResults);

    private sealed record UserGate(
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A cc30 call ({Path}) could not be answered: {Reason}")]
        public static partial void AnswerUnavailable(ILogger logger, string path, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A cc30 call ({Path}) could not be answered")]
        public static partial void AnswerFailed(ILogger logger, Exception exception, string path);
    }
}
