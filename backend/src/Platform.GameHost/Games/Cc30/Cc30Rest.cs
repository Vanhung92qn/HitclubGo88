using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// One cc30 game's answers to the two history calls every cc30 bundle sends to the same paths, told apart by their
/// <c>gameId</c> ("ktrng_" + GAME_ID: PopupAnalytic3979.ts:259, PopupHistory3979.ts:373, PopupHistory3971.ts:372).
/// </summary>
internal interface ICc30History
{
    /// <summary>The <c>gameId</c> the game's popups send.</summary>
    string GameId { get; }

    /// <summary><c>history/getLastResult</c>, the reply's body (<c>{data: …}</c>).</summary>
    Task<object> LastResultsAsync(HttpRequest request, Session player, CancellationToken cancellationToken);

    /// <summary><c>history/getUserHistory</c>, the reply's body (<c>{data: …}</c>).</summary>
    Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken);
}

/// <summary>
/// The REST calls of the cc30 framework under <see cref="Prefix"/> that are no game's own (docs/HOP-DONG-SICBO.md §1–2,
/// docs/THIET-KE-BACCARAT.md §3.1): the remote configuration the client replaces its own with, the token login that comes
/// before its socket, and the two history paths every bundle shares, each game's by its <c>gameId</c>
/// (<see cref="ICc30History"/>). Client sources are cited from <c>Client/assets/</c>: BTC = cc-common/…/r025/BTConfig.ts,
/// SR = cc-common/…/r003/serviceRest.ts, BGS = cc-common/…/r023/BTGameState.ts, GN = _restored_scripts/_chunks_common/
/// game-network.ts.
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
/// (bt-betting-gate-manager.ts:45-47; GN:611, 615-618 apply no multiplier) and the popups print amounts as they come — the
/// /100 of EnumCurrency.ts:17-23 is the table frames' (<c>ps</c>, <c>tbd</c>…).
/// </para>
/// </remarks>
internal static partial class Cc30Rest
{
    /// <summary>Where API_URL points: the client appends BTC:243-250's paths to it.</summary>
    public const string Prefix = "/cc30/";

    /// <summary>The remote configuration (<c>mock.REMOTE_CONFIG_URL_FULL</c> of endpoints.json, docs/HOP-DONG-SICBO.md §1).</summary>
    public const string ConfigPath = Prefix + "config.json";

    /// <summary>GN:827-874: the login every cc30 client posts before its socket.</summary>
    public const string LoginPath = Prefix + "auth/token/login";

    /// <summary>BTC:243-250 LAST_RESULT: a game's last results popup.</summary>
    public const string LastResultPath = Prefix + "history/getLastResult";

    /// <summary>BTC:243-250 HISTORY: the player's own rounds of a game.</summary>
    public const string UserHistoryPath = Prefix + "history/getUserHistory";

    /// <summary>
    /// The highest page of a player's history echoed for a <c>gameId</c> no game of the host serves: Sicbo's
    /// (SicboHistoryStore.MaxPlayerRounds), as it answered every other id before the games shared these paths.
    /// </summary>
    private const int UnknownGameMaxPage = 500;

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    /// <summary>The identity and ledger the login reads, and the database door every call goes through.</summary>
    public static IServiceCollection AddCc30Rest(this IServiceCollection services) =>
        services.AddSingleton(provider => new Cc30RestServices(
            provider.GetRequiredService<ICc30Dialect>(),
            provider.GetRequiredService<ILedgerAccounts>(),
            provider.GetRequiredService<DatabaseWork>(),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Cc30Rest))))
            // The two paths more than one game calls, each game's answer found by its id (docs/lich-su/THIET-KE-KENO.md §3.1b).
            .AddSingleton<Cc30SharedRoutes>();

    public static WebApplication MapCc30Rest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.Services.GetRequiredService<Cc30RestServices>();
        var histories = app.Services.GetServices<ICc30History>().ToList();
        var twice = histories.GroupBy(history => history.GameId, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (twice is not null)
        {
            throw new InvalidOperationException($"Two cc30 games answer the history of {twice.Key}.");
        }

        var byGame = histories.ToDictionary(history => history.GameId, StringComparer.Ordinal);
        app.MapGet(ConfigPath, ConfigAsync);
        app.MapPost(LoginPath, (HttpContext http) => LoginAsync(http, rest));
        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(LastResultPath, (HttpContext http) => LastResultsAsync(http, rest, byGame));
        app.MapGet(UserHistoryPath, (HttpContext http) => UserHistoryAsync(http, rest, byGame));
        var shared = app.Services.GetRequiredService<Cc30SharedRoutes>();
        app.MapGet(Cc30SharedRoutes.StatisticPath, (HttpContext http) => shared.StatisticsAsync(http));
        app.MapGet(Cc30SharedRoutes.JackpotHistoryPath, (HttpContext http) => shared.JackpotHistoryAsync(http));
        return app;
    }

    /// <summary>The last results of the game the gameId names; none for an id no game of the host serves.</summary>
    private static Task LastResultsAsync(HttpContext http, Cc30RestServices rest, Dictionary<string, ICc30History> byGame) =>
        AuthenticatedAsync(http, rest, (session, cancellationToken) =>
            byGame.TryGetValue(http.Request.Query["gameId"].ToString(), out var history)
                ? history.LastResultsAsync(http.Request, session, cancellationToken)
                : Task.FromResult<object>(new Reply<EmptyResults>(new EmptyResults([]))));

    /// <summary>The player's rounds of the game the gameId names; none for an id no game of the host serves.</summary>
    private static Task UserHistoryAsync(HttpContext http, Cc30RestServices rest, Dictionary<string, ICc30History> byGame) =>
        AuthenticatedAsync(http, rest, (session, cancellationToken) =>
            byGame.TryGetValue(http.Request.Query["gameId"].ToString(), out var history)
                ? history.UserHistoryAsync(http.Request, session, cancellationToken)
                : Task.FromResult<object>(new Reply<EmptyHistory>(new EmptyHistory([], 0, Parameter(http.Request, "curPage", 1, 1, UnknownGameMaxPage)))));

    /// <summary>
    /// The configuration the client REPLACES its own with (loadConfigAsync.ts:74-80): what it reads of it on a cc30 path —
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
        return WriteAsync(http, StatusCodes.Status200OK, new RemoteConfig($"https://{host}{Prefix}", $"wss://{host}", "user_token", IsProduction: true, $"wss://{host}{BanCaWire.Path}"));
    }

    /// <summary>
    /// GN:827-874 posts form fields <c>token</c> and <c>device</c> and reads <c>data</c>: userId (its presence is the
    /// success), token, displayName, and wallet / walletVersion / pWallet through parseInt (GN:848-857); the rest is the live
    /// answer's (docs/HOP-DONG-SICBO.md §2). The token is the one the portal's lobby handed its client — Sunwin's access token, the
    /// generation-B clients' socket signature (<see cref="ICc30Dialect"/>) —, answered back as it came: the client sends it on every REST
    /// call after this one (BGS:1655).
    /// </summary>
    private static Task LoginAsync(HttpContext http, Cc30RestServices rest) => RespondAsync(http, rest, async cancellationToken =>
    {
        var token = http.Request.HasFormContentType
            ? (await http.Request.ReadFormAsync(cancellationToken)).TryGetValue("token", out var value) ? value.ToString() : string.Empty
            : string.Empty;
        var session = await rest.Database.BoundedAsync(ct => rest.Dialect.AuthenticateAsync(token, ct), cancellationToken);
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

    // ---------------------------------------------------------------------------------------------------------------------
    // Answering — the games' calls answer the same way
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Authenticates the raw Authorization header (BGS:1654-1656), then answers what <paramref name="answer"/> builds.</summary>
    internal static Task AuthenticatedAsync(HttpContext http, Cc30RestServices rest, Func<Session, CancellationToken, Task<object>> answer) =>
        RespondAsync(http, rest, async cancellationToken =>
        {
            var token = http.Request.Headers.Authorization.ToString();
            var session = await rest.Database.BoundedAsync(ct => rest.Dialect.AuthenticateAsync(token, ct), cancellationToken);
            return session is null ? null : await answer(session, cancellationToken);
        });

    /// <summary>
    /// 200 with the reply; 401 without a body when there is none (the token named no live login); 503 without a body when
    /// it could not be built. The check of the token reads the database like the answer, inside the same try (as
    /// LobbyEndpoints: review P5.6 round 4, D4-7).
    /// </summary>
    internal static async Task RespondAsync(HttpContext http, Cc30RestServices rest, Func<CancellationToken, Task<object?>> reply)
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

    internal static async Task WriteAsync(HttpContext http, int status, object? body)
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
    internal static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    /// <summary>The game number as players see it (docs/HOP-DONG-SICBO.md §6 <c>gn</c>; live "#2767588").</summary>
    internal static string GameNum(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>The player's avatar by name ("avatar_NN"), the one the lobby shows it with (<see cref="Avatars.UrlFor"/>).</summary>
    internal static string AvatarOf(long playerId) => Path.GetFileNameWithoutExtension(Avatars.UrlFor(playerId));

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    private sealed record RemoteConfig(
        [property: JsonPropertyName("API_URL")] string ApiUrl,
        [property: JsonPropertyName("SOCKET_URL")] string SocketUrl,
        [property: JsonPropertyName("USER_TOKEN")] string UserToken,
        [property: JsonPropertyName("IS_PRODUCTION")] bool IsProduction,
        // Bắn Cá's lobby socket (F/r002/Config1993.ts:77, docs/HOP-DONG-BAN-CA.md §2.1): the gf frame opens it as written.
        [property: JsonPropertyName(BanCaWire.ConfigKey)] string FishLobby);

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

    /// <summary>What a history call of a <c>gameId</c> no game serves is answered: no result.</summary>
    private sealed record EmptyResults([property: JsonPropertyName("resultList")] IReadOnlyList<object> ResultList);

    private sealed record EmptyHistory(
        [property: JsonPropertyName("resultList")] IReadOnlyList<object> ResultList,
        [property: JsonPropertyName("totalPage")] int TotalPage,
        [property: JsonPropertyName("curPage")] int CurPage);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A cc30 call ({Path}) could not be answered: {Reason}")]
        public static partial void AnswerUnavailable(ILogger logger, string path, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A cc30 call ({Path}) could not be answered")]
        public static partial void AnswerFailed(ILogger logger, Exception exception, string path);
    }
}

/// <summary>Every answer of the calls is <c>{data: …}</c> (GN:847, SR:65-67 → the popups' <c>t.data</c>).</summary>
internal sealed record Reply<T>([property: JsonPropertyName("data")] T Data);

/// <summary>What the cc30 calls are answered from: the portal's door reads their tokens (<see cref="ICc30Dialect"/>).</summary>
internal sealed record Cc30RestServices(ICc30Dialect Dialect, ILedgerAccounts Ledger, DatabaseWork Database, ILogger Logger);

/// <summary>
/// The two REST paths more than one cc30 game calls (docs/lich-su/THIET-KE-KENO.md §3.1b) — the statistics popup's, whose game is its <c>gameId</c>, and the
/// jackpot history's, whose game is its <c>serviceId</c> ("ktrng_" + GAME_ID: PopupAnalytic3959.ts:141, PopupJackpotHistory3959.ts:134,
/// PopupAnalytic3995.ts:342, PopupHistoryJP3995.ts:177) — each game's answer found by that id. A game adds its answers when the host maps its
/// calls, before the host serves; the paths are mapped once (<see cref="Cc30Rest.MapCc30Rest"/>), and each answer decides its own token (Roulette's
/// statistics take none). An id no game serves is answered as no game's: no statistics, no jackpot — 200 and a body the popups read as empty.
/// Two games under one id stop the host at its start.
/// </summary>
internal sealed class Cc30SharedRoutes
{
    /// <summary>BTC API_URL statistics: Roulette's and Keno's statistics popups.</summary>
    public const string StatisticPath = Cc30Rest.Prefix + "history/getStatisticHistoryFull";

    /// <summary>BTC API_URL JP_HISTORY: Roulette's and Keno's jackpot history popups.</summary>
    public const string JackpotHistoryPath = Cc30Rest.Prefix + "jackpothistory/rng";

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<HttpContext, Task>> _statistics = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<HttpContext, Task>> _jackpotHistories = new(StringComparer.Ordinal);

    /// <summary>The statistics of the game whose popups send <paramref name="gameId"/>.</summary>
    public void Statistics(string gameId, Func<HttpContext, Task> answer) => Add(_statistics, gameId, answer, "statistics");

    /// <summary>The jackpot history of the game whose popup sends <paramref name="serviceId"/>.</summary>
    public void JackpotHistory(string serviceId, Func<HttpContext, Task> answer) => Add(_jackpotHistories, serviceId, answer, "jackpot history");

    internal Task StatisticsAsync(HttpContext http) =>
        _statistics.TryGetValue(http.Request.Query["gameId"].ToString(), out var answer)
            ? answer(http)
            : Cc30Rest.WriteAsync(http, StatusCodes.Status200OK, new System.Text.Json.Nodes.JsonObject { ["data"] = new System.Text.Json.Nodes.JsonObject() });

    internal Task JackpotHistoryAsync(HttpContext http) =>
        _jackpotHistories.TryGetValue(http.Request.Query["serviceId"].ToString(), out var answer)
            ? answer(http)
            : Cc30Rest.WriteAsync(
                http,
                StatusCodes.Status200OK,
                new System.Text.Json.Nodes.JsonObject { ["total"] = 0, ["data"] = new System.Text.Json.Nodes.JsonArray() });

    private static void Add(System.Collections.Concurrent.ConcurrentDictionary<string, Func<HttpContext, Task>> routes, string id, Func<HttpContext, Task> answer, string what)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(answer);
        if (!routes.TryAdd(id, answer))
        {
            throw new InvalidOperationException($"Two cc30 games answer the {what} of {id}.");
        }
    }
}
