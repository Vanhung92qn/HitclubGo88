using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.AspNetCore.Http.Features;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415's REST under <c>urlKeno</c> and its socket <c>kenoSocket</c> on the game host (docs/cong/go88/HOP-DONG-KENO.md §4–§5), mapped
/// once by the core (<see cref="ILiveRoutes"/>). The client POSTs every path a JSON body with its session in <c>X-TOKEN</c> (GHM:233-238):
/// every route reads that session first (§2.3, A). A success is HTTP 200 <c>{status: 200, data}</c>; a refusal its 4xx with
/// <c>{status, message}</c> (the client shows <c>message</c>: GHM:193-211); a database that could not answer now a 503. The paths the client
/// names and this game does not serve (<c>member/getBalance</c>, <c>member/changeBalance</c> — never: no client changes a balance —,
/// <c>bet/getBetResult</c>, <c>history/bet</c>) are not mapped: 404. Every answer about money is read from the database after its COMMIT.
/// </summary>
internal sealed partial class KenoTwentyOfEightyRoutes : ILiveRoutes
{
    /// <summary>The REST's root: the profile's <c>urlKeno</c> is it with a "/" after (the client joins the paths on with none before).</summary>
    public const string Rest = "/keno";

    /// <summary>The socket's path: the profile's <c>kenoSocket</c>.</summary>
    public const string Socket = "/ws/keno";

    /// <summary>Where the generation-B client puts its session (GHM:233-238).</summary>
    public const string SessionHeader = "X-TOKEN";

    /// <summary>The largest body a route reads: the client's are a few dozen bytes.</summary>
    public const long MostBodyBytes = 4096;

    /// <summary>The most rows a page of <c>result</c>, <c>bet/ofday</c> or <c>bet/detail</c> is given (the client asks 20 at most).</summary>
    public const int MostRows = 100;

    /// <summary>How many times one bet is sent — with the SAME request id — when the database could not answer (CLAUDE.md rule 10).</summary>
    public const int BetAttempts = 3;

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.MapGroup(Rest).RequireRateLimiting(LiveRoutes.AddressPolicy);
        rest.MapPost("/user/auth", AuthAsync);
        rest.MapPost("/odds", OddsAsync);
        rest.MapPost("/bet", BetAsync);
        rest.MapPost("/result/get", ResultAsync);
        rest.MapPost("/result", ResultsAsync);
        rest.MapPost("/bet/ofday", BetDaysAsync);
        rest.MapPost("/bet/detail/{id}", BetDetailAsync);
        app.Map(Socket, ServeSocketAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    /// <summary>
    /// <c>user/auth</c> <c>{operator_id, token}</c>: the session of <c>X-TOKEN</c>, the body's token the socket signature of the SAME login
    /// (the client's accessToken: HOP-DONG-DANG-NHAP.md §2.7), the game switched on; then the login's id as the session the later calls name,
    /// the wallet in whole K, the table.
    /// </summary>
    private static async Task<IResult> AuthAsync(
        HttpContext http, IIdentityService identity, IGameSwitches switches, ILedgerAccounts ledger, KenoTwentyOfEightyHistoryStore history,
        BusinessCalendar calendar)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || !TryLong(body, "operator_id", out var operatorId))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        if (operatorId != KenoTwentyOfEightyBodies.OperatorId)
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        try
        {
            var token = body.TryGetProperty("token", out var given) && given.ValueKind == JsonValueKind.String ? given.GetString() : null;
            var signed = string.IsNullOrEmpty(token) ? null : await identity.AuthenticateSocketAsync(token, http.RequestAborted);
            if (signed is null || signed.LoginId != session.LoginId)
            {
                return Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded);
            }

            if (await switches.ReadAsync(TwentyOfEightyGame.GameId, http.RequestAborted) is not { Open: true })
            {
                return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Maintenance);
            }

            // No main account is no balance to show, never a 0 (CLAUDE.md rule 20).
            if (await ledger.FindBalanceAsync(AccountKind.PlayerMain, session.PlayerId, http.RequestAborted) is not { } coins)
            {
                return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
            }

            var read = await history.ReadTableAsync(http.RequestAborted);
            return Ok(KenoTwentyOfEightyBodies.Auth(session, coins, KenoTwentyOfEightyBodies.Table(read, calendar)));
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary><c>odds</c> <c>{operator_id, table_id}</c>: the table's newest round — open, or the one just played until the next opens — and its rates.</summary>
    private static async Task<IResult> OddsAsync(
        HttpContext http, IIdentityService identity, KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar, TimeProvider time)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || !TryLong(body, "table_id", out var table))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        if (table != TwentyOfEightyGame.TableId)
        {
            return Refuse(StatusCodes.Status404NotFound, KenoTwentyOfEightyBodies.NoTable);
        }

        try
        {
            var read = await history.ReadTableAsync(http.RequestAborted);
            return read.Latest is { } round
                ? Ok(KenoTwentyOfEightyBodies.Odds(round, read, time.GetUtcNow(), calendar))
                : Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Maintenance);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary>
    /// <c>bet</c> <c>{session_id, odds_id, round_id, amount, rate, bet_type, ip}</c> (KC:437-446): one gate, a whole number of K, on the open
    /// round, at the rate the client shows — the round's. One ledger transaction under a request id made here for this HTTP request: sent again
    /// with that SAME id while the database could not answer — by <see cref="IKenoTwentyOfEightyRoundStore.PlaceBetAgainAsync"/> once an attempt's
    /// outcome was not known, so a refusal is never told of a bet that may be taken; told taken only after its COMMIT; told "not known" when no
    /// attempt could say. A bet taken is told to the chat as its ticket (<see cref="KenoTwentyOfEightyChat.Tell"/>) after its COMMIT — taken again under its own
    /// request id is this request's bet, whose first attempt had no answer: told once. <c>odds_id</c> and <c>ip</c> are not read.
    /// </summary>
    private static async Task<IResult> BetAsync(
        HttpContext http, IIdentityService identity, IKenoTwentyOfEightyRoundStore store, KenoTwentyOfEightyChat chat,
        KenoTwentyOfEightyMetrics metrics, TimeProvider time, ILogger<KenoTwentyOfEightyRoutes> logger)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body)
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        if (!Names(body, session))
        {
            return Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded);
        }

        // A person the admin banned from this game bets nothing (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows the words.
        if (GameGate.RefusalOf(http.RequestServices, session.PlayerId, TwentyOfEightyGame.GameId) is { } banned)
        {
            metrics.Bet("banned");
            return Refuse(StatusCodes.Status403Forbidden, banned);
        }

        if (!body.TryGetProperty("bet_type", out var gate) || gate.ValueKind != JsonValueKind.String
            || !TwentyOfEightyBetTypes.TryParse(gate.GetString(), out var type))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.GateInvalid);
        }

        if (!TryLong(body, "amount", out var units))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.StakeInvalid);
        }

        if (units < TwentyOfEightyRules.LeastStakeUnits)
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.StakeTooLow);
        }

        if (units > TwentyOfEightyRules.MostStakeUnits)
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.StakeTooHigh);
        }

        if (!TryLong(body, "round_id", out var roundId))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        // The rate the client shows (a number of two decimals at most) must be the gate's: the money pays the paytable's, never the client's.
        if (!body.TryGetProperty("rate", out var shown) || shown.ValueKind != JsonValueKind.Number || !shown.TryGetDecimal(out var rate)
            || Math.Round(rate * 100, MidpointRounding.AwayFromZero) != TwentyOfEightyPaytable.RateHundredths(type))
        {
            return Refuse(StatusCodes.Status409Conflict, KenoTwentyOfEightyBodies.RateChanged);
        }

        var request = new KenoTwentyOfEightyBetRequest(
            Guid.NewGuid(), roundId, session.LoginId, session.PlayerId, type, TwentyOfEightyRules.CoinsOf(units));
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            KenoTwentyOfEightyBetOutcome outcome;
            try
            {
                // Not the request's token: a bet sent is decided whether or not the page still waits for its answer. After an attempt whose
                // outcome was not known, the ledger's key decides — a look before it could tell "closed" of a bet still committing.
                outcome = mayBeTaken
                    ? await store.PlaceBetAgainAsync(request, CancellationToken.None)
                    : await store.PlaceBetAsync(request, CancellationToken.None);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(ex))
            {
                mayBeTaken |= ex is LedgerOutcomeUnknownException;
                if (attempt < BetAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), time, CancellationToken.None);
                    continue;
                }

                Log.BetUnanswered(logger, request.RequestId, roundId, session.PlayerId, ex);
                metrics.Bet(mayBeTaken ? "unknown" : "unavailable");
                return mayBeTaken
                    ? Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.BetUnknown)
                    : Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
            }

            switch (outcome)
            {
                case { Verdict: KenoTwentyOfEightyBetVerdict.Taken or KenoTwentyOfEightyBetVerdict.AlreadyTaken, Bet: { } bet }:
                    metrics.Bet("taken");
                    chat.Tell(new KenoTwentyOfEightyTicket(bet.Id, session.DisplayName, bet.Type, bet.Amount, bet.PlacedAt));
                    return Ok(KenoTwentyOfEightyBodies.Bet(bet));
                case { Refusal: KenoTwentyOfEightyBetRefusal.NotEnoughCoins }:
                    metrics.Bet("not-enough");
                    return Refuse(StatusCodes.Status409Conflict, KenoTwentyOfEightyBodies.NotEnoughCoins);
                case { Refusal: KenoTwentyOfEightyBetRefusal.LoginNotLive }:
                    metrics.Bet("login-not-live");
                    return Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded);
                default:
                    metrics.Bet("not-open");
                    return Refuse(StatusCodes.Status409Conflict, KenoTwentyOfEightyBodies.BetsClosed);
            }
        }
    }

    /// <summary><c>result/get</c> <c>{operator_id, round_id}</c>: the round's result once published; <c>data: null</c> before (§3.4).</summary>
    private static async Task<IResult> ResultAsync(
        HttpContext http, IIdentityService identity, KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || !TryLong(body, "round_id", out var roundId))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        try
        {
            var round = await history.ReadPublishedAsync(roundId, http.RequestAborted);
            return Ok(round is null ? null : KenoTwentyOfEightyBodies.Result(round, calendar));
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary>
    /// <c>result?offset=&amp;limit=</c> <c>{operator_id, q: {table_id}, date?}</c>: the table's published results, newest first, and how many
    /// there are — of the Vietnam day <c>date</c> names when it is given. A table that does not play: none.
    /// </summary>
    private static async Task<IResult> ResultsAsync(
        HttpContext http, IIdentityService identity, KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body
            || !body.TryGetProperty("q", out var q) || q.ValueKind != JsonValueKind.Object || !TryLong(q, "table_id", out var table))
        {
            return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
        }

        if (table != TwentyOfEightyGame.TableId)
        {
            return Ok(new JsonArray(), 0);
        }

        DateTimeOffset? from = null, to = null;
        if (body.TryGetProperty("date", out var date) && date.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (date.ValueKind != JsonValueKind.String || KenoTwentyOfEightyBodies.DateOf(date.GetString()) is not { } day)
            {
                return Refuse(StatusCodes.Status400BadRequest, KenoTwentyOfEightyBodies.Malformed);
            }

            (from, to) = (calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        }

        var (offset, limit) = PageOf(http);
        try
        {
            var (rounds, total) = await history.ReadPublishedAsync(from, to, offset, limit, http.RequestAborted);
            return Ok(new JsonArray([.. rounds.Select(round => KenoTwentyOfEightyBodies.Result(round, calendar))]), total);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary>
    /// <c>bet/ofday?offset=&amp;limit=</c> <c>{session_id}</c>: the Vietnam days the player bet on, newest first, each with what was staked and
    /// the net of its settled bets (§4.6).
    /// </summary>
    private static async Task<IResult> BetDaysAsync(
        HttpContext http, IIdentityService identity, KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || !Names(body, session))
        {
            return Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded);
        }

        var (offset, limit) = PageOf(http);
        try
        {
            var days = await history.ReadBetDaysAsync(session.PlayerId, ZoneOf(calendar), offset, limit, http.RequestAborted);
            var nets = new Dictionary<DateOnly, long>();
            if (days.Count > 0)
            {
                // The page is a run of the days the player bet on: every bet between its first and last day is one of its days'.
                var bets = await history.ReadBetsAsync(
                    session.PlayerId, calendar.StartOf(days.Min(day => day.Day)), calendar.StartOf(days.Max(day => day.Day).AddDays(1)),
                    http.RequestAborted);
                foreach (var line in bets)
                {
                    var day = calendar.BusinessDayOf(line.Bet.PlacedAt);
                    nets[day] = nets.GetValueOrDefault(day) + line.Net;
                }
            }

            return Ok(new JsonArray([.. days.Select(day =>
                KenoTwentyOfEightyBodies.BetDay(day, session.PlayerId, nets.GetValueOrDefault(day.Day), calendar))]));
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary>
    /// <c>bet/detail/{id}?offset=&amp;limit=&amp;reverse=</c> <c>{session_id}</c>: the player's bets of the day <c>{id}</c> (<c>YYYYMMDD</c>),
    /// oldest first (newest first with <c>reverse=true</c>), and how many there are. A day that is none: no bet.
    /// </summary>
    private static async Task<IResult> BetDetailAsync(
        string id, HttpContext http, IIdentityService identity, KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar)
    {
        var (session, refused) = await SessionAsync(http, identity);
        if (session is null)
        {
            return refused!;
        }

        if (await BodyAsync(http) is not { } body || !Names(body, session))
        {
            return Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded);
        }

        if (KenoTwentyOfEightyBodies.DayOf(id) is not { } day)
        {
            return Ok(new JsonArray(), 0);
        }

        var (offset, limit) = PageOf(http);
        var newestFirst = string.Equals(http.Request.Query["reverse"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            var bets = await history.ReadBetsAsync(session.PlayerId, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), http.RequestAborted);
            var ordered = newestFirst ? bets.Reverse() : bets;
            return Ok(new JsonArray([.. ordered.Skip(offset).Take(limit).Select(line => KenoTwentyOfEightyBodies.BetLine(line, calendar))]), bets.Count);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy);
        }
    }

    /// <summary>
    /// The socket (§5): no login — every page is told the same frames — and drained with the host. Its keep-alive is the protocol's ping, as
    /// every socket of the host's.
    /// </summary>
    private static async Task ServeSocketAsync(
        HttpContext http, SocketCapacity capacity, SocketDrain drain, KenoTwentyOfEightyNarrator narrator, TimeProvider time,
        ILogger<KenoTwentyOfEightySocket> logger)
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
        var page = new KenoTwentyOfEightySocket(socket, time, logger);
        using var membership = narrator.Join(page);
        await page.RunAsync(http.RequestAborted);
    }

    /// <summary>The session of <c>X-TOKEN</c>, or the answer instead: 401 for none, 503 when it could not be read now.</summary>
    private static async Task<(Session? Session, IResult? Refused)> SessionAsync(HttpContext http, IIdentityService identity)
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var token = http.Request.Headers[SessionHeader].ToString();
            var session = token.Length == 0 ? null : await identity.AuthenticateSessionAsync(token, http.RequestAborted);
            return session is null ? (null, Refuse(StatusCodes.Status401Unauthorized, KenoTwentyOfEightyBodies.SessionEnded)) : (session, null);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            return (null, Refuse(StatusCodes.Status503ServiceUnavailable, KenoTwentyOfEightyBodies.Busy));
        }
    }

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

    /// <summary>The body names the session's login as its <c>session_id</c> (the id <c>user/auth</c> gave: a string; a number is read too).</summary>
    private static bool Names(JsonElement body, Session session) =>
        body.TryGetProperty("session_id", out var named)
        && (named.ValueKind == JsonValueKind.String
            ? named.GetString() == session.LoginId.ToString(CultureInfo.InvariantCulture)
            : named.ValueKind == JsonValueKind.Number && named.TryGetInt64(out var id) && id == session.LoginId);

    /// <summary>A whole number member of the body (not a string, not a fraction).</summary>
    private static bool TryLong(JsonElement body, string name, out long value)
    {
        value = 0;
        return body.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.Number && member.TryGetInt64(out value);
    }

    /// <summary>The page asked in the query: <c>offset</c> from 0, <c>limit</c> 1 to <see cref="MostRows"/> (20 when not given).</summary>
    private static (int Offset, int Limit) PageOf(HttpContext http)
    {
        var offset = int.TryParse(http.Request.Query["offset"], NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var limit = int.TryParse(http.Request.Query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out var l) && l > 0 ? l : 20;
        return (offset, Math.Min(limit, MostRows));
    }

    /// <summary>The business calendar's zone as the database names it (IANA): the one zone the days are cut in (CLAUDE.md rule 14).</summary>
    private static string ZoneOf(BusinessCalendar calendar) =>
        calendar.TimeZone.HasIanaId ? calendar.TimeZone.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(calendar.TimeZone.Id, out var iana) ? iana
        : throw new InvalidOperationException($"The business time zone {calendar.TimeZone.Id} has no IANA name for the database.");

    private static IResult Ok(JsonNode? data, long? total = null) => Json(KenoTwentyOfEightyBodies.Ok(data, total), StatusCodes.Status200OK);

    private static IResult Refuse(int status, string message) => Json(KenoTwentyOfEightyBodies.Refusal(status, message), status);

    private static IResult Json(JsonObject body, int status) => Results.Text(body.ToJsonString(), "application/json", statusCode: status);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "Keno 2415: bet {RequestId} on round {RoundId} of player {PlayerId} got no answer after every attempt; its fate is the ledger's to tell")]
        public static partial void BetUnanswered(ILogger logger, Guid requestId, long roundId, long playerId, Exception exception);
    }
}
