using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Balance;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta.Balance;

/// <summary>
/// The 325 page's REST, video page and two sockets on the game host (docs/THIET-KE-VOLTA.md §B.5.7; wire: docs/HOP-DONG-VOLTA.md §6–§9),
/// mapped once by the core (<see cref="ILiveRoutes"/>). Every answer about money comes from the database after its COMMIT: a bet — on the bet
/// socket, or over HTTP when that socket is not open — goes through the live money's desk (<see cref="ILiveBetDesk"/>). Every REST body is a
/// 200 — any other status makes the page log in again 10 s later (r003/JVoltaHttpManager.ts:270-296) — except where that is the point: a ticket
/// that stands for nobody (401) and the settings of a game in maintenance (503 with <c>{"errorCode":418}</c>, the one error the page reads).
/// </summary>
internal sealed partial class VoltaBalanceRoutes : ILiveRoutes
{
    private const short Game = VoltaBalanceRules.Id;

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.MapGroup(VoltaBalancePaths.Rest).RequireRateLimiting(LiveRoutes.AddressPolicy);
        rest.MapGet("/agents/{agent}/settings", Settings);
        // "/user/?token=" and "/user?token=" are one route (ASP.NET matches both): one body reads right both ways (VoltaBalanceBodies.User).
        rest.MapGet("/user", UserAsync);
        rest.MapGet("/user/balance", UserAsync);
        rest.MapGet("/user/bet-history", BetHistoryAsync);
        rest.MapGet("/jackpot", Jackpot);
        rest.MapGet("/jackpot/history", () => Json(VoltaBalanceBodies.JackpotHistory()));
        rest.MapGet("/jackpot/history/{jackpot}/player", () => Json(VoltaBalanceBodies.JackpotWinners()));
        rest.MapGet("/statistics", Statistics);
        rest.MapGet("/statistics/player", PlayerStatisticsAsync);
        rest.MapGet("/events", Events);
        rest.MapPost("/volta-balance-bet", PlaceBetAsync);
        rest.MapGet("/ranking", RankingAsync);
        rest.MapGet("/player", Player);
        app.Map(VoltaBalancePaths.HomeSocket, ServeHomeAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
        app.Map(VoltaBalancePaths.BetSocket, ServeBetAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    /// <summary>The page's settings; 418 (in a 503) while the feed is silent — no frame for three minutes: the game is in maintenance.</summary>
    private static IResult Settings(HttpContext http, VoltaBoard board, TimeProvider time) =>
        board.IsSilent(Game, time.GetUtcNow())
            ? Json(VoltaBalanceBodies.Maintenance(), StatusCodes.Status503ServiceUnavailable)
            : Json(VoltaBalanceBodies.Settings(VoltaBalanceUrls.On(http.Request.Host.ToUriComponent())));

    /// <summary><c>/user/?token=</c>, <c>/user?token=</c>, <c>/user/balance</c>: the player and the ledger's balance (display only).</summary>
    private static async Task<IResult> UserAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, ILedgerAccounts ledger, TimeProvider time, ILoggerFactory loggers)
    {
        if (await VoltaPages.PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        // No main account is no balance to show, never a 0 (CLAUDE.md rule 20): a 503, and the page asks again.
        var balance = await ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, http.RequestAborted);
        return balance is { } coins
            ? Json(VoltaBalanceBodies.User(player.PlayerId, player.DisplayName, coins))
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary><c>/jackpot?gameId=3</c>: the provider's jackpot as the feed last saw it (display only, Q-V7).</summary>
    private static IResult Jackpot(VoltaBoard board)
    {
        var read = board.ReadOf(Game);
        return Json(VoltaBalanceFrames.JackpotOf(VoltaBalanceJackpot.Of(read.Feed, read.Matches.Count > 0 ? read.Matches[0].EventId : 0)));
    }

    /// <summary><c>/statistics</c>: the results strip (an object; the page parses a string too).</summary>
    private static IResult Statistics(VoltaBoard board) =>
        Json(VoltaBalanceFrames.StripOf(board.ReadOf(Game).View is { } view ? VoltaBalanceNarration.ResultsOf(view) : []));

    /// <summary><c>/statistics/player</c>: the player's stakes on the match shown, when our round is on it.</summary>
    private static async Task<IResult> PlayerStatisticsAsync(
        HttpContext http, VoltaBoard board, ILiveBetDesk desk, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (await VoltaPages.PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var read = board.ReadOf(Game);
        var round = read.View?.Table.Round;
        var stakes = round is not null && read.Matches.Count > 0 && round.SessionId == read.Matches[0].EventId
            ? (await desk.StandingAsync(round.Id, player.PlayerId, http.RequestAborted)).Stakes
            : null;
        return Json(VoltaBalanceBodies.PlayerStatistics(stakes));
    }

    /// <summary><c>/events</c>: the match shown, as type 1 tells it.</summary>
    private static IResult Events(VoltaBoard board, VoltaVirtualTable guests, TimeProvider time)
    {
        var now = time.GetUtcNow();
        return Json(VoltaBalanceBodies.Events(Shown(board.ReadOf(Game), guests, now), now));
    }

    /// <summary><c>/user/bet-history?page=&amp;size=</c>: the player's ended rounds, newest first, a page at a time.</summary>
    private static async Task<IResult> BetHistoryAsync(
        int? page, int? size, HttpContext http, ILiveBetDesk desk, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (await VoltaPages.PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var rows = Math.Clamp(size ?? VoltaBalanceBodies.MostHistory, 1, VoltaBalanceBodies.MostHistory);
        var skip = Math.Clamp(page ?? 0, 0, 10_000) * rows;
        var rounds = await desk.ReadPlayerRoundsAsync(Game, player.PlayerId, skip, rows, inPlayToo: false, http.RequestAborted);
        return Json(VoltaBalanceBodies.BetHistory(rounds));
    }

    /// <summary>
    /// <c>/volta-balance-bet</c> <c>{"stake","selection":"Home"|"Away","sessionId"}</c> (r008/JVoltaTeamView.ts:125-139): the page's bet when its
    /// bet socket is not open. Answered as the socket answers — the desk's word after its COMMIT, never "Declined" for a bet that may be taken.
    /// </summary>
    private static async Task<IResult> PlaceBetAsync(
        HttpContext http, ILiveBetDesk desk, VoltaBoard board, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (await VoltaPages.PlayerAsync(http, tickets, gate, time, loggers) is not { } player)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (await ReadHttpBetAsync(http) is not { } bet)
        {
            return Json(new JsonObject { ["status"] = VoltaBalanceFrames.Declined, ["stake"] = 0, ["winning"] = 0 });
        }

        var outcome = await BetAsync(player, bet, desk, board, time, loggers, http.RequestAborted);
        return outcome switch
        {
            VoltaBalanceBetOutcome.Gone => Results.Empty,
            VoltaBalanceBetOutcome.Maintenance => Json(VoltaBalanceFrames.BetData(bet.Side, VoltaBalanceFrames.Declined, bet.Amount)),
            _ => Json(VoltaBalanceFrames.BetData(bet.Side, StatusOf(outcome), bet.Amount)),
        };
    }

    /// <summary>The ranking popup: today's top winners of 325 — the core's and the virtual top's racers beside them while it is on.</summary>
    private static async Task<IResult> RankingAsync(HttpContext http, ILiveBetDesk desk, VoltaVirtualTop top, BusinessCalendar calendar, TimeProvider time)
    {
        var real = await desk.ReadTopWinnersAsync(Game, VoltaBalanceBodies.RankingRows, http.RequestAborted);
        var now = time.GetUtcNow();
        return Json(VoltaBalanceBodies.Ranking(VoltaVirtualTop.Ranked(real, top.StandingsAt(Game, calendar.BusinessDayOf(now), now), VoltaBalanceBodies.RankingRows)));
    }

    /// <summary>
    /// <c>/volta-s/player</c> (endpoints.json <c>volta_balance.getWebviewLink_4</c>): the page's iframe sent on, query and all, to the provider's
    /// own player page as the 325 feed last read it. The clip plays there — nothing is fetched, kept or relayed here.
    /// </summary>
    private static IResult Player(HttpContext http, VoltaBoard board) =>
        board.ReadOf(Game).Feed?.VideoBase is { Length: > 0 } video
            ? Results.Redirect(video.TrimEnd('/') + "/" + http.Request.QueryString.Value)
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    /// <summary>
    /// The home socket (<c>/ws/volta-s/?token=&amp;playerId=</c>; one a player): told what is due each second (<see cref="VoltaBalanceNarration"/>),
    /// its pings answered. Its ticket is read before the upgrade: one that stands for nobody is 401. The page's <c>playerId</c> is not read: the
    /// ticket says who the player is.
    /// </summary>
    private static async Task ServeHomeAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, SocketCapacity capacity, SocketDrain drain, C5LiveSockets sockets,
        VoltaBoard board, VoltaVirtualTable guests, ILiveBetDesk desk, TimeProvider time, ILoggerFactory loggers)
    {
        if (await AcceptAsync(http, tickets, gate, capacity, drain, time, loggers) is not { } accepted)
        {
            return;
        }

        var (place, player, socket) = accepted;

        using (place)
        using (socket)
        {
            var narration = new VoltaBalanceNarration(player.PlayerId, desk, loggers.CreateLogger<VoltaBalanceNarration>());
            var page = new VoltaSocket(
                socket, player, Game,
                stop =>
                {
                    var read = board.ReadOf(Game);
                    var now = time.GetUtcNow();
                    return narration.NextAsync(read, guests.TotalsOf(Game, read.View?.Table.Round, now), now, stop);
                },
                (text, _) => ValueTask.FromResult(VoltaClassicFrames.PingOf(text) is { } n ? VoltaClassicFrames.Pong(n) : null),
                time, loggers.CreateLogger<VoltaSocket>());
            using var membership = sockets.Join(page);
            await page.RunAsync(http.RequestAborted);
        }
    }

    /// <summary>
    /// The bet socket (<c>/ws/volta-s-bet/?token=&amp;playerId=</c> first, <c>/ws/volta-s-bet?token=</c> on a reconnect: both read): its pings
    /// answered, its bets taken one at a time in the order sent, each answered after the desk's COMMIT (<see cref="BetAsync"/>).
    /// </summary>
    private static async Task ServeBetAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, SocketCapacity capacity, SocketDrain drain, C5LiveSockets sockets,
        VoltaBoard board, ILiveBetDesk desk, TimeProvider time, ILoggerFactory loggers)
    {
        if (await AcceptAsync(http, tickets, gate, capacity, drain, time, loggers) is not { } accepted)
        {
            return;
        }

        var (place, player, socket) = accepted;

        using (place)
        using (socket)
        {
            var page = new VoltaSocket(
                socket, player, Game, frames: null,
                async (text, stop) => VoltaBalanceFrames.ReadUp(text) switch
                {
                    VoltaBalanceUp.Ping ping => VoltaBalanceFrames.Pong(ping.N),
                    VoltaBalanceUp.Bet bet => (await BetAsync(player, bet, desk, board, time, loggers, stop).ConfigureAwait(false)) switch
                    {
                        VoltaBalanceBetOutcome.Gone => null,
                        VoltaBalanceBetOutcome.Maintenance => VoltaBalanceFrames.Maintenance(),
                        var outcome => VoltaBalanceFrames.BetAnswer(bet.Side, StatusOf(outcome), bet.Amount),
                    },
                    _ => (string?)null,
                },
                time, loggers.CreateLogger<VoltaSocket>());
            using var membership = sockets.Join(page);
            await page.RunAsync(http.RequestAborted);
        }
    }

    /// <summary>
    /// One bet of the page through the desk. A bet on any match but the one our open round is on is declined before the desk; a game in
    /// maintenance is told so. Taken (or taken before, the same request) ⇒ "Active"; refused or not sent ⇒ "Declined"; its fate unknown — or the
    /// desk failed past its sending — ⇒ "Pending": the page shows it as waiting and never claims it lost.
    /// </summary>
    private static async Task<VoltaBalanceBetOutcome> BetAsync(
        Session player, VoltaBalanceUp.Bet bet, ILiveBetDesk desk, VoltaBoard board, TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (board.IsSilent(Game, time.GetUtcNow()))
        {
            return VoltaBalanceBetOutcome.Maintenance;
        }

        if (desk.TableOf(Game)?.Table.Round is not { Status: LiveBetRoundStatus.Open } round || round.SessionId != bet.EventId)
        {
            return VoltaBalanceBetOutcome.Declined;
        }

        LiveDeskAnswer answer;
        try
        {
            answer = await desk.BetAsync(Game, player.PlayerId, player.LoginId, [new LiveBetLine(VoltaGates.IdOf(bet.Side), bet.Amount)], cancellationToken);
        }
        catch (LiveBetCanceledException)
        {
            // The page went while its bet was on its way: nobody to answer. The bet may yet be taken; its balance and history will say.
            return VoltaBalanceBetOutcome.Gone;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.BetFailed(loggers.CreateLogger(typeof(VoltaBalanceRoutes).FullName!), ex, player.PlayerId);
            return VoltaBalanceBetOutcome.Pending;
        }

        if (answer.RoundId is null || answer.NoRound)
        {
            return VoltaBalanceBetOutcome.Declined;
        }

        if (answer.Placement.MayBeTaken)
        {
            return VoltaBalanceBetOutcome.Pending;
        }

        return answer.Placement.Answer?.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken ? VoltaBalanceBetOutcome.Taken : VoltaBalanceBetOutcome.Declined;
    }

    private static string StatusOf(VoltaBalanceBetOutcome outcome) => outcome switch
    {
        VoltaBalanceBetOutcome.Taken => VoltaBalanceFrames.Taken,
        VoltaBalanceBetOutcome.Pending => VoltaBalanceFrames.Pending,
        _ => VoltaBalanceFrames.Declined,
    };

    /// <summary>A socket's ticket read and its upgrade accepted, or null when it is refused (the status written).</summary>
    private static async Task<(IDisposable Place, Session Player, System.Net.WebSockets.WebSocket Socket)?> AcceptAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, SocketCapacity capacity, SocketDrain drain, TimeProvider time, ILoggerFactory loggers)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return null;
        }

        var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            place?.Dispose();
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return null;
        }

        var (read, player) = await VoltaPages.ResolveAsync(http, http.Request.Query["token"].ToString(), tickets, gate, time, loggers);
        if (!read || player is null)
        {
            place.Dispose();
            if (read)
            {
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }

            return null;
        }

        var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        return (place, player, socket);
    }

    /// <summary>The match a read shows, the virtual table's guests on our round with our players.</summary>
    private static VoltaBalanceMatchShown? Shown(VoltaBoardRead read, VoltaVirtualTable guests, DateTimeOffset now) =>
        read.View is { } view
            ? VoltaBalanceMatches.Current(read.Matches, view.Table, view.Results, guests.TotalsOf(Game, view.Table.Round, now), now)
            : null;

    /// <summary>The HTTP bet's body read: its side, a whole positive stake, its match; null when it is not one.</summary>
    private static async Task<VoltaBalanceUp.Bet?> ReadHttpBetAsync(HttpContext http)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            var root = body.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("selection", out var selection) && selection.ValueKind == JsonValueKind.String
                && selection.GetString() switch { "Home" => VoltaGate.Home, "Away" => VoltaGate.Away, _ => (VoltaGate?)null } is { } side
                && root.TryGetProperty("stake", out var amount) && amount.ValueKind == JsonValueKind.Number && amount.TryGetInt64(out var stake) && stake > 0
                && root.TryGetProperty("sessionId", out var match) && match.ValueKind == JsonValueKind.Number && match.TryGetInt64(out var eventId))
            {
                return new VoltaBalanceUp.Bet(side, stake, eventId);
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static IResult Json(JsonNode body, int status = StatusCodes.Status200OK) =>
        Results.Text(body.ToJsonString(), "application/json", statusCode: status);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S: a bet of player {PlayerId} failed past its sending; answered Pending (its balance tells)")]
        public static partial void BetFailed(ILogger logger, Exception exception, long playerId);
    }
}

/// <summary>What became of one bet of the 325 page.</summary>
internal enum VoltaBalanceBetOutcome
{
    Taken,
    Declined,
    Pending,
    Maintenance,

    /// <summary>The page went while its bet was on its way: nobody to answer.</summary>
    Gone,
}
