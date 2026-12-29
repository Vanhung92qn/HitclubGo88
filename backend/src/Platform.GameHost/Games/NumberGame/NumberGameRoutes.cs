using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Microsoft.AspNetCore.Http.Features;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Number Game 609's REST under <c>numbergame.api</c> and its socket <c>numbergame.socket</c> on the game host
/// (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §4–§5), mapped once by the core (<see cref="ILiveRoutes"/>). The client POSTs every path a
/// JSON body with its session in <c>X-TOKEN</c> (§2.2): every route reads that session first. A success is HTTP 200
/// <c>{status: 200, data}</c>; a refusal its 4xx with <c>{status, message}</c>; a database that could not answer now a 503.
/// 🔴 <c>user/authenticate</c> must always carry <c>data</c> when it succeeds, or the client's loading screen never goes (defect N5).
/// </summary>
internal sealed partial class NumberGameRoutes : ILiveRoutes
{
    /// <summary>The REST's root: the profile's <c>numbergame.api</c> is it with a "/" after (the client joins the paths on with none).</summary>
    public const string Rest = "/numbergame";

    /// <summary>The socket's path: the profile's <c>numbergame.socket</c>.</summary>
    public const string Socket = "/ws/numbergame";

    /// <summary>Where the generation-B client puts its session (§2.2).</summary>
    public const string SessionHeader = "X-TOKEN";

    /// <summary>The largest body a route reads: the client's are a few dozen bytes.</summary>
    public const long MostBodyBytes = 4096;

    /// <summary>The most rows a page of <c>result</c> or <c>bet</c> is given (the client asks five).</summary>
    public const int MostRows = 100;

    /// <summary>The highest page asked for: past it no history of a day has rows, and the offset would not fit in an int.</summary>
    public const int MostPages = 100_000;

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.MapGroup(Rest).RequireRateLimiting(LiveRoutes.AddressPolicy);
        rest.MapPost("/user/authenticate", AuthenticateAsync);
        rest.MapPost("/result", ResultsAsync);
        rest.MapPost("/bet", BetsAsync);
        app.Map(Socket, ServeSocketAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    /// <summary>
    /// <c>user/authenticate</c> <c>{operator_id: 1000, data: {token}}</c> (§4.1): the session of <c>X-TOKEN</c>, the body's token the
    /// socket signature of the SAME login, the game switched on; then that same <c>X-TOKEN</c> string back as <c>session_id</c> — what
    /// every socket frame names (§2.3, proposal A) — the wallet in COINS, and the six tables.
    /// </summary>
    private static async Task<IResult> AuthenticateAsync(
        HttpContext http, IIdentityService identity, IGameSwitches switches, ILedgerAccounts ledger)
    {
        var (session, token, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body
            || !TryLong(body, "operator_id", out var operatorId)
            || operatorId != NumberGameBodies.OperatorId)
        {
            return Refuse(StatusCodes.Status400BadRequest, NumberGameBodies.Malformed);
        }

        try
        {
            var signature = body.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("token", out var given) && given.ValueKind == JsonValueKind.String
                ? given.GetString()
                : null;
            var signed = string.IsNullOrEmpty(signature) ? null : await identity.AuthenticateSocketAsync(signature, http.RequestAborted);
            if (signed is null || signed.LoginId != session.LoginId)
            {
                return Refuse(StatusCodes.Status401Unauthorized, NumberGameBodies.SessionEnded);
            }

            if (await switches.ReadAsync(NumberGameGame.GameId, http.RequestAborted) is not { Open: true })
            {
                return Refuse(StatusCodes.Status503ServiceUnavailable, NumberGameBodies.Maintenance);
            }

            var balance = await ledger.FindBalanceAsync(AccountKind.PlayerMain, session.PlayerId, http.RequestAborted) ?? 0;
            return Ok(NumberGameBodies.Authenticated(token!, session.PlayerId, balance));
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, NumberGameBodies.Busy);
        }
    }

    /// <summary>
    /// <c>result</c> <c>{operator_id, data: {table_id, page, limit, reverse, date}}</c> (§4.2): the table's finished rounds of that day,
    /// newest first, and how many there are. A table the game does not have answers with an empty page.
    /// </summary>
    private static async Task<IResult> ResultsAsync(
        HttpContext http, IIdentityService identity, NumberGameHistoryStore history, BusinessCalendar calendar)
    {
        var (session, _, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || Asked(body) is not { } asked)
        {
            return Refuse(StatusCodes.Status400BadRequest, NumberGameBodies.Malformed);
        }

        if (NumberGameTable.Find(asked.TableId) is null)
        {
            return Ok(new JsonArray(), 0);
        }

        try
        {
            var (rounds, total) = await history.ReadFinishedAsync(
                asked.TableId, asked.Day, ZoneOf(calendar), asked.Offset, asked.Limit, http.RequestAborted);
            var rows = new JsonArray();
            foreach (var round in rounds)
            {
                rows.Add(NumberGameBodies.FinishedRound(round, calendar));
            }

            return Ok(rows, total);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, NumberGameBodies.Busy);
        }
    }

    /// <summary>
    /// <c>bet</c> <c>{session_id, data: {table_id, page, limit, reverse, date}}</c> (§4.3): the player's bets at that table on that day,
    /// newest first. Its <c>session_id</c> is checked against <c>X-TOKEN</c>: the same string, the same login (§2.3).
    /// </summary>
    private static async Task<IResult> BetsAsync(
        HttpContext http, IIdentityService identity, NumberGameHistoryStore history, BusinessCalendar calendar)
    {
        var (session, token, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || Asked(body) is not { } asked)
        {
            return Refuse(StatusCodes.Status400BadRequest, NumberGameBodies.Malformed);
        }

        if (!Names(body, token!))
        {
            return Refuse(StatusCodes.Status401Unauthorized, NumberGameBodies.SessionEnded);
        }

        if (NumberGameTable.Find(asked.TableId) is null)
        {
            return Ok(new JsonArray(), 0);
        }

        try
        {
            var (bets, total) = await history.ReadBetsAsync(
                session.PlayerId, asked.TableId, asked.Day, ZoneOf(calendar), asked.Offset, asked.Limit, http.RequestAborted);
            var rows = new JsonArray();
            foreach (var bet in bets)
            {
                rows.Add(NumberGameBodies.PlayerBet(bet, calendar));
            }

            return Ok(rows, total);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, NumberGameBodies.Busy);
        }
    }

    /// <summary>
    /// The page's socket (§5): one connection, request and response. Every frame is answered by
    /// <see cref="NumberGameSocketSession"/>; a frame this game does not serve is passed over and the socket stays open.
    /// </summary>
    private static async Task ServeSocketAsync(
        HttpContext http,
        SocketCapacity capacity,
        SocketDrain drain,
        INumberGameRoundStore store,
        NumberGameHistoryStore history,
        IIdentityService identity,
        NumberGameChat chat,
        NumberGameMetrics metrics,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger<NumberGameSocket> logger)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var page = new NumberGameSocket(socket, time, logger);
        var session = new NumberGameSocketSession(
            store,
            history,
            identity,
            chat,
            metrics,
            calendar,
            time,
            player => GameGate.RefusalOf(http.RequestServices, player, NumberGameGame.GameId),
            logger);
        await page.RunAsync(session.AnswerAsync, http.RequestAborted);
    }

    /// <summary>What a page of <c>result</c> or <c>bet</c> asks for (§4.2, §4.3): the client counts pages from 1.</summary>
    private readonly record struct Page(short TableId, DateOnly Day, int Offset, int Limit);

    /// <summary>
    /// The <c>data</c> of a history body. <c>date</c> comes as <c>"YYYY-M-D"</c> with one or two digits in either place (§2.4); missing,
    /// it is today in the business zone. <c>reverse</c> is read and ignored: the client always wants the newest first.
    /// </summary>
    private static Page? Asked(JsonElement body)
    {
        if (!body.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !TryLong(data, "table_id", out var tableId) || tableId is < 1 or > short.MaxValue)
        {
            return null;
        }

        // Bounded before it is multiplied: the client counts pages from 1, and a page number no history could reach would overflow.
        var page = TryLong(data, "page", out var asked) && asked > 0 ? Math.Min(asked, MostPages) : 1;
        var limit = TryLong(data, "limit", out var rows) && rows > 0 ? Math.Min(rows, MostRows) : 5;
        if (!TryDay(data, out var day))
        {
            return null;
        }

        return new Page((short)tableId, day, checked((int)((page - 1) * limit)), (int)limit);
    }

    /// <summary>The <c>date</c> member as a day: <c>"YYYY-M-D"</c> to <c>"YYYY-MM-DD"</c>. Absent or empty is no error.</summary>
    private static bool TryDay(JsonElement data, out DateOnly day)
    {
        day = default;
        if (!data.TryGetProperty("date", out var given) || given.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        var text = given.GetString();
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        return DateOnly.TryParseExact(
            text, ["yyyy-M-d", "yyyy-M-dd", "yyyy-MM-d", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    /// <summary>The session of <c>X-TOKEN</c> and that same string, or the answer instead: 401 for none, 503 when it could not be read.</summary>
    private static async Task<(Session? Session, string? Token, IResult? Refused)> SessionAsync(HttpContext http, IIdentityService identity)
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var token = http.Request.Headers[SessionHeader].ToString();
            var session = token.Length == 0 ? null : await identity.AuthenticateSessionAsync(token, http.RequestAborted);
            return session is null
                ? (null, null, Refuse(StatusCodes.Status401Unauthorized, NumberGameBodies.SessionEnded))
                : (session, token, null);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return (null, null, Refuse(StatusCodes.Status503ServiceUnavailable, NumberGameBodies.Busy));
        }
    }

    /// <summary>The body names the very session token of the header as its <c>session_id</c> (§2.3): the string, never a login id.</summary>
    private static bool Names(JsonElement body, string token) =>
        body.TryGetProperty("session_id", out var named)
        && named.ValueKind == JsonValueKind.String
        && string.Equals(named.GetString(), token, StringComparison.Ordinal);

    /// <summary>The body, a JSON object of <see cref="MostBodyBytes"/> at most; null when it is not one.</summary>
    private static async Task<JsonElement?> BodyAsync(HttpContext http)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MostBodyBytes;
        }

        try
        {
            using var body = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            return body.RootElement.ValueKind == JsonValueKind.Object ? body.RootElement.Clone() : null;
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            return null;
        }
    }

    /// <summary>A whole number member of an object (not a string, not a fraction).</summary>
    private static bool TryLong(JsonElement body, string name, out long value)
    {
        value = 0;
        return body.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.Number && member.TryGetInt64(out value);
    }

    /// <summary>The business calendar's zone as the database names it (IANA): the one zone the days are cut in (CLAUDE.md rule 14).</summary>
    private static string ZoneOf(BusinessCalendar calendar) =>
        calendar.TimeZone.HasIanaId ? calendar.TimeZone.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(calendar.TimeZone.Id, out var iana) ? iana
        : throw new InvalidOperationException($"The business time zone {calendar.TimeZone.Id} has no IANA name for the database.");

    private static IResult Ok(JsonNode? data, long? total = null) => Json(NumberGameBodies.Ok(data, total), StatusCodes.Status200OK);

    private static IResult Refuse(int status, string message) => Json(NumberGameBodies.Refusal(status, message), status);

    private static IResult Json(JsonObject body, int status) => Results.Text(body.ToJsonString(), "application/json", statusCode: status);
}
