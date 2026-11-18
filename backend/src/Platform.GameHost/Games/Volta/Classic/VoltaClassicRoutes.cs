using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Classic;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page's REST and match socket on the game host (docs/THIET-KE-VOLTA.md §B.5.6; wire: docs/HOP-DONG-VOLTA.md §3–§5), mapped once
/// by the core (<see cref="ILiveRoutes"/>). Every answer about money comes from the database after its COMMIT: a bet goes through the live
/// money's desk (<see cref="ILiveBetDesk"/>), its fate is read back by the desk's own round and request ids. Every REST body is a 200 — any
/// other status makes the page log in again 10 s later (r004/VoltaHttpManager.ts:582-606) — except where that is the point: a ticket that
/// stands for nobody (401: the page logs in again, and a login that ended goes back to the lobby) and the setting of a game in maintenance
/// (the one error the page reads, r004/VoltaHttpManager.ts:87-94).
/// </summary>
internal sealed partial class VoltaClassicRoutes : ILiveRoutes
{
    /// <summary>The page locks its bet buttons 2 s before the start it is told (r006/VoltaPopup.ts:1347-1353).</summary>
    public static readonly TimeSpan ClientLock = TimeSpan.FromSeconds(2);

    private const short Game = VoltaClassicRules.Id;

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.MapGroup(VoltaClassicPaths.Rest).RequireRateLimiting(LiveRoutes.AddressPolicy);
        rest.MapGet("/setting", Setting);
        rest.MapGet("/sbconfig", () => Json(VoltaClassicBodies.SbConfig()));
        rest.MapGet("/user/getUserByToken", UserAsync);
        rest.MapGet("/user/getBalanceUser", UserAsync);
        rest.MapGet("/volta", Matches);
        rest.MapGet("/volta/statistics", Statistics);
        rest.MapGet("/volta/statistics/player", PlayerStatisticsAsync);
        rest.MapGet("/volta/statistics/{league}/{eventId}", MatchStatistics);
        rest.MapGet("/volta/history", History);
        rest.MapGet("/volta/bet/groupReporting", BetReportingAsync);
        rest.MapPost("/volta/place-bet", PlaceBetAsync);
        rest.MapGet("/bet/getStatusByTicketId", TicketStatusAsync);
        rest.MapGet("/streaming/get-live-link/{eventId}", LiveLink);
        rest.MapGet("/ranking", RankingAsync);
        rest.MapGet("/player", Player);
        app.Map(VoltaClassicPaths.Socket, ServeSocketAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    /// <summary>The page's setting; 418 while the feed is silent (no frame for three minutes: the game is in maintenance).</summary>
    private static IResult Setting(HttpContext http, VoltaBoard board, TimeProvider time) =>
        board.IsSilent(Game, time.GetUtcNow())
            ? Json(VoltaClassicBodies.Maintenance(), StatusCodes.Status503ServiceUnavailable)
            : Json(VoltaClassicBodies.Setting(VoltaClassicUrls.On(http.Request.Host.ToUriComponent())));

    /// <summary><c>/user/getUserByToken</c>, <c>/user/getBalanceUser</c>: the player, the balance read from the ledger (display only).</summary>
    private static async Task<IResult> UserAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, ILedgerAccounts ledger, TimeProvider time, ILoggerFactory loggers)
    {
        if (await PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        // No main account is no balance to show, never a 0 (CLAUDE.md rule 20): a 503, and the page asks again.
        var balance = await ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, http.RequestAborted);
        return balance is { } coins
            ? Json(VoltaClassicBodies.User(player.PlayerId, player.DisplayName, coins))
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary><c>/volta</c>: the leagues with the match shown, as the socket tells them (a plain array).</summary>
    private static IResult Matches(VoltaBoard board, VoltaVirtualTable guests, TimeProvider time) =>
        Json(VoltaClassicFrames.Leagues(Shown(board.ReadOf(Game), guests, time.GetUtcNow()), time.GetUtcNow()));

    private static IResult Statistics(VoltaBoard board) => Text(VoltaClassicBodies.Statistics(ResultsOf(board.ReadOf(Game))));

    private static IResult MatchStatistics(long eventId, VoltaBoard board)
    {
        var read = board.ReadOf(Game);
        var match = read.Matches.FirstOrDefault(row => row.EventId == eventId);
        var decided = read.View is { } view && VoltaMatches.WinnerOf(eventId, view.Table, view.Results) is not null;
        return Text(VoltaClassicBodies.MatchStatistics(match, decided, ResultsOf(read)));
    }

    /// <summary><c>/volta/statistics/player?eventId=</c>: what the player holds on the match, when our round is on it.</summary>
    private static async Task<IResult> PlayerStatisticsAsync(
        long eventId, HttpContext http, VoltaBoard board, ILiveBetDesk desk, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time,
        ILoggerFactory loggers)
    {
        if (await PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var round = board.ReadOf(Game).View?.Table.Round;
        var stakes = round is not null && round.SessionId == eventId
            ? (await desk.StandingAsync(round.Id, player.PlayerId, http.RequestAborted)).Stakes
            : null;
        return Text(VoltaClassicBodies.PlayerStatistics(eventId, stakes));
    }

    private static IResult History(VoltaBoard board)
    {
        var read = board.ReadOf(Game);
        var rows = new List<(VoltaResult, VoltaMatchRow?)>();
        foreach (var result in read.View?.Results ?? [])
        {
            if (VoltaResult.TryRead(result.ResultRaw) is { } decided)
            {
                rows.Add((decided, read.Matches.FirstOrDefault(row => row.EventId == result.SessionId)));
            }
        }

        return Text(VoltaClassicBodies.History(rows));
    }

    /// <summary><c>/volta/bet/groupReporting</c>: the player's settled rounds, newest first.</summary>
    private static async Task<IResult> BetReportingAsync(
        HttpContext http, ILiveBetDesk desk, BusinessCalendar calendar, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time,
        ILoggerFactory loggers)
    {
        if (await PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var rounds = await desk.ReadPlayerRoundsAsync(Game, player.PlayerId, 0, VoltaClassicBodies.MostTickets, inPlayToo: false, http.RequestAborted);
        return Json(VoltaClassicBodies.BetReporting(rounds.Rounds, calendar));
    }

    /// <summary>
    /// <c>/volta/place-bet</c> <c>{displayOdds, selectionId, stake, winnings}</c> (r006/VoltaBetting.ts:112-117). The selection names the match
    /// and the gate; a bet on any match but the one our open round is on is refused before the desk. The page's odds and winnings are not
    /// read: the money pays the version's rate. The answer is the desk's, after its COMMIT: taken ⇒ a ticket and "Active"; refused or not
    /// sent ⇒ no ticket ("Đặt cược thất bại!"); its fate unknown ⇒ a ticket the page asks about, never "Declined".
    /// </summary>
    private static async Task<IResult> PlaceBetAsync(
        HttpContext http, ILiveBetDesk desk, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (await PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (await ReadBetAsync(http) is not var (eventId, side, stake))
        {
            return Json(VoltaClassicBodies.BetRefused());
        }

        if (desk.TableOf(Game)?.Table.Round is not { Status: LiveBetRoundStatus.Open } round || round.SessionId != eventId)
        {
            return Json(VoltaClassicBodies.BetRefused());
        }

        LiveDeskAnswer answer;
        try
        {
            answer = await desk.BetAsync(Game, player.PlayerId, player.LoginId, [new LiveBetLine(VoltaGates.IdOf(side), stake)], http.RequestAborted);
        }
        catch (LiveBetCanceledException)
        {
            // The page went while its bet was on its way: nobody to answer. The bet may yet be taken; its balance and history will say.
            return Results.Empty;
        }

        if (answer.RoundId is not { } roundId || answer.NoRound)
        {
            return Json(VoltaClassicBodies.BetRefused());
        }

        var ticket = VoltaClassicTickets.Of(roundId, answer.RequestId);
        if (answer.Placement.MayBeTaken)
        {
            return Json(VoltaClassicBodies.BetPending(ticket, stake));
        }

        return answer.Placement.Answer?.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken
            ? Json(VoltaClassicBodies.BetTaken(ticket, stake))
            : Json(VoltaClassicBodies.BetRefused());
    }

    /// <summary>
    /// <c>/bet/getStatusByTicketId?ticketId=</c>: the fate of a bet whose answer was "Pending", read by the desk's own round and request and
    /// the session's player. Unknown — or a read that failed — is "Pending" again: the page asks once more in 3 s, never told "Declined".
    /// </summary>
    private static async Task<IResult> TicketStatusAsync(
        string? ticketId, HttpContext http, ILiveBetDesk desk, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (await PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (!VoltaClassicTickets.TryRead(ticketId, out var roundId, out var requestId))
        {
            return Results.Text(VoltaClassicBodies.TicketStatus(null), "text/plain");
        }

        LiveRequestFate fate;
        try
        {
            fate = await desk.ReadRequestAsync(Game, player.PlayerId, roundId, requestId, http.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fate = LiveRequestFate.Unknown;
        }

        bool? taken = fate switch
        {
            LiveRequestFate.Taken => true,
            LiveRequestFate.NotTaken => false,
            _ => null,
        };
        return Results.Text(VoltaClassicBodies.TicketStatus(taken), "text/plain");
    }

    private static IResult LiveLink(long eventId, VoltaBoard board) =>
        Json(VoltaClassicBodies.LiveLink(board.ReadOf(Game).Matches.FirstOrDefault(row => row.EventId == eventId)?.VideoLink));

    /// <summary>
    /// The ranking popup: today's top winners of 313 — the core's (test accounts and the crowd left out) and the virtual top's racers beside them
    /// while it is on — the page's <see cref="RankingRows"/>.
    /// </summary>
    private static async Task<IResult> RankingAsync(
        HttpContext http, ILiveBetDesk desk, VoltaVirtualTop top, BusinessCalendar calendar, TimeProvider time)
    {
        var real = await desk.ReadTopWinnersAsync(Game, RankingRows, http.RequestAborted);
        var now = time.GetUtcNow();
        return Json(VoltaClassicBodies.Ranking(VoltaVirtualTop.Ranked(real, top.StandingsAt(Game, calendar.BusinessDayOf(now), now), RankingRows)));
    }

    /// <summary>The rows the page asks (endpoints.json <c>voltaStaticsTopPerfomance</c>: <c>size=10</c>).</summary>
    public const int RankingRows = 10;

    /// <summary>
    /// <c>/volta/player</c>: the page's iframe sent on, query and all, to the provider's own player page (its setting's urlVideoJS, as the feed
    /// last read it). The clip plays there as the provider serves it — nothing is fetched, kept or relayed here (docs/THIET-KE-VOLTA.md §B.3.9).
    /// </summary>
    private static IResult Player(HttpContext http, VoltaBoard board) =>
        board.ReadOf(Game).Feed?.VideoBase is { Length: > 0 } video
            ? Results.Redirect(video.TrimEnd('/') + "/" + http.Request.QueryString.Value)
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    /// <summary>
    /// The match socket (<c>/ws/volta?token=</c>): told the board's frame once a second, its pings answered. Its ticket is read before the
    /// upgrade: one that stands for nobody is 401 (the page logs in again; a login that ended goes back to the lobby).
    /// </summary>
    private static async Task ServeSocketAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, SocketCapacity capacity, SocketDrain drain, C5LiveSockets sockets,
        VoltaBoard board, VoltaVirtualTable guests, TimeProvider time, ILoggerFactory loggers)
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

        var (read, player) = await ResolveAsync(http, http.Request.Query["token"].ToString(), tickets, gate, time, loggers);
        if (!read)
        {
            return;
        }

        if (player is null)
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var page = new VoltaSocket(
            socket, player, Game,
            () => VoltaClassicFrames.Current(Shown(board.ReadOf(Game), guests, time.GetUtcNow()), time.GetUtcNow()),
            text => VoltaClassicFrames.PingOf(text) is { } n ? VoltaClassicFrames.Pong(n) : null,
            time, loggers.CreateLogger<VoltaSocket>());
        using var membership = sockets.Join(page);
        await page.RunAsync(http.RequestAborted);
    }

    /// <summary>The match a read shows, the virtual table's guests on our round with our players.</summary>
    private static VoltaMatchShown? Shown(VoltaBoardRead read, VoltaVirtualTable guests, DateTimeOffset now) =>
        read.View is { } view
            ? VoltaMatches.Current(read.Matches, view.Table, view.Results, guests.TotalsOf(Game, view.Table.Round, now), ClientLock)
            : null;

    /// <summary>The mirror's results the rules read, newest first.</summary>
    private static List<VoltaResult> ResultsOf(VoltaBoardRead read) =>
        [.. (read.View?.Results ?? []).Select(result => VoltaResult.TryRead(result.ResultRaw)).OfType<VoltaResult>()];

    /// <summary>A bet's body read: the selection's match and gate, a whole positive stake; null when it is not one.</summary>
    private static async Task<(long EventId, VoltaGate Side, long Stake)?> ReadBetAsync(HttpContext http)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            var root = body.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("selectionId", out var selection) && selection.ValueKind == JsonValueKind.String
                && VoltaClassicMarket.TryReadSelection(selection.GetString(), out var eventId, out var side)
                && root.TryGetProperty("stake", out var amount) && amount.ValueKind == JsonValueKind.Number && amount.TryGetInt64(out var stake) && stake > 0)
            {
                return (eventId, side, stake);
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    /// <summary>The session behind the page's ticket: the <c>token</c> header, else the <c>token</c> query; null for none or nobody.</summary>
    private static async Task<Session?> PlayerAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        var ticket = http.Request.Headers["token"].ToString();
        if (ticket.Length == 0)
        {
            ticket = http.Request.Query["token"].ToString();
        }

        var (read, player) = await ResolveAsync(http, ticket, tickets, gate, time, loggers);
        if (!read)
        {
            throw new BadHttpRequestException("The ticket could not be read.", StatusCodes.Status503ServiceUnavailable);
        }

        return player;
    }

    /// <summary>
    /// Who <paramref name="ticket"/> stands for, read through the host's database door within the admission budget: null for nobody. Read false
    /// when it could not be read (503 written for a socket; a REST call throws it).
    /// </summary>
    private static async Task<(bool Read, Session? Player)> ResolveAsync(
        HttpContext http, string ticket, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        using var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token);
        try
        {
            return (true, ticket.Length == 0 ? null : await gate.RunAsync(t => tickets.ResolveAsync(ticket, t), bounded.Token));
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            Log.AdmissionFailed(loggers.CreateLogger(typeof(VoltaClassicRoutes).FullName!), ex, http.Request.Path.Value);
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return (false, null);
        }
    }

    private static IResult Json(JsonNode body, int status = StatusCodes.Status200OK) =>
        Results.Text(body.ToJsonString(), "application/json", statusCode: status);

    private static IResult Text(string json) => Results.Text(json, "application/json");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta 313 ({Path}): refused with 503 — its ticket could not be read")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception, string? path);
    }
}
