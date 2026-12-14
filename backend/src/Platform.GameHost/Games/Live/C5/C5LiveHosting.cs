using System.Collections.Frozen;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 live pages' two sockets in the game host (docs/THIET-KE-LIVE.md §6.2, C3b steps 3–4) — the game's at <see cref="SocketPath"/>,
/// the chat's at <see cref="ChatPath"/>, both reached through Caddy's <c>/ws/*</c> — their registry, their drain and their bus. Each game lane registers its table as an
/// <see cref="IC5LiveGame"/>. Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>: the database door,
/// the sockets' cap and the drain, and the game socket's wire on the host's portal, <see cref="IC5Dialect"/>, registered with the socket
/// dialect) and the live money (<see cref="LiveHosting.AddLiveMoney"/>: the tables; its round drivers drain first).
/// </summary>
internal static partial class C5LiveHosting
{
    /// <summary>The game socket every C5 bundle opens; its own parameters after it (<c>?token=&amp;tableId=&amp;gameId=</c>, in its own order).</summary>
    public const string SocketPath = C5Paths.GameSocket;

    /// <summary>The chat socket every C5 bundle opens beside it (<c>?access_token=&amp;room_id=</c>, the token its agent ticket: C5BCLConfig.ts:65-67).</summary>
    public const string ChatPath = C5Paths.ChatSocket;

    private const string AddressPolicy = LiveRoutes.AddressPolicy;

    /// <summary>After <see cref="LiveHosting.AddLiveMoney"/>: the round drivers drain before the sockets are told to go.</summary>
    public static IServiceCollection AddC5Live(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        services.TryAddSingleton<LiveAgentTickets>();
        return services
            .AddSingleton<C5LiveSockets>()
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<C5LiveSockets>())
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredService<C5LiveSockets>())
            .AddHostedService<C5LiveBus>()
            .AddSingleton(provider => Games(provider.GetServices<IC5LiveGame>(), provider.GetRequiredService<LiveTables>()))
            .AddLiveAddressLimit(realtime);
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapC5Live(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Resolved here: a host whose games collide, or name a table it does not read, does not start.
        _ = app.Services.GetRequiredService<C5LiveGames>();
        app.Map(SocketPath, ServeAsync).RequireRateLimiting(AddressPolicy);
        app.Map(ChatPath, ServeChatAsync).RequireRateLimiting(AddressPolicy);
        // The pages' win ranking: this host's, for the lanes' racers live here (Caddy routes this one path of /api100/* here; live-core-7).
        app.MapGet(C5Paths.Ranking, C5Ranking.ServeAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// The games by the <c>gameId</c> of their URL. Two of one wire id, one whose table this host does not read (no rules given: it
    /// opens no round and nothing could be told of it), or one whose message budget is not sound, are a configuration error, refused at start.
    /// </summary>
    internal static C5LiveGames Games(IEnumerable<IC5LiveGame> games, LiveTables tables)
    {
        var byWire = new Dictionary<string, IC5LiveGame>(StringComparer.Ordinal);
        foreach (var game in games)
        {
            if (!game.MessageBudget.IsSound)
            {
                throw new InvalidOperationException($"The C5 live game {game.GameId} ({game.WireGameId}) names a message budget no page could be served under: {game.MessageBudget}.");
            }

            if (!tables.Games.Contains(game.GameId))
            {
                throw new InvalidOperationException($"The C5 live game {game.GameId} ({game.WireGameId}) has no rules on this host: its table is not read.");
            }

            if (!byWire.TryAdd(game.WireGameId, game))
            {
                throw new InvalidOperationException($"Two C5 live games answer to the wire game id {game.WireGameId}.");
            }
        }

        return new C5LiveGames(byWire.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>
    /// One C5 game socket. Its parameters are read by name — the families write them in different orders (C5BCLConfig.ts:69-71,
    /// C5XDLConfig.ts:72-74, C5_RHLDefine.ts:207-209): <c>gameId</c> names the game as the host's wire spells it
    /// (<see cref="IC5Dialect.WireGameIdOf"/>; none of ours ⇒ 404), <c>token</c> is who the page is on that wire — Sunwin's agent ticket, the
    /// generation-B lobby's socket signature (<see cref="IC5Dialect.AdmitAsync"/>) —, read through the host's database door BEFORE the
    /// upgrade (it could not be read ⇒ 503: it may be good, and the page opens the same URL again). A token that stands for nobody is told
    /// so on the socket, in its wire's frame (<see cref="C5LiveSocket.TellTicketEndedAsync"/>) — a 401 before the upgrade is read by no
    /// page: Sicbo and Rồng Hổ would open the same URL with it again and again (C5SBL_GameController.ts:864-869,
    /// C5_RHLViewController.ts:772-778). The host's cap and its drain hold as for every socket.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        IC5Dialect dialect,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        C5LiveSockets sockets,
        C5LiveGames games,
        LiveTables tables,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var query = http.Request.Query;
        if (dialect.WireGameIdOf(query["gameId"].ToString()) is not { } wireGameId || !games.ByWireGameId.TryGetValue(wireGameId, out var game))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var (read, admission) = await AdmitAsync(http, query["token"].ToString(), dialect, gate, time, loggers);
        if (!read)
        {
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        if (admission.Player is not { } player)
        {
            await C5LiveSocket.TellTicketEndedAsync(socket, admission.Refusal, time, http.RequestAborted);
            return;
        }

        var page = new C5LiveSocket(
            socket, player, game, query["gameId"].ToString(), dialect.LoginEndedFrame, tables, time, loggers.CreateLogger<C5LiveSocket>());
        using var membership = sockets.Join(page);
        await page.RunAsync(http.RequestAborted);
    }

    /// <summary>
    /// One C5 chat socket (<see cref="C5ChatSocket"/>, C3b step 4). Its <c>access_token</c> is the page's agent ticket in all three families
    /// (C5BCLConfig.ts:65-67, C5SBL_ChatController.ts:62-64, 87, C5_RHLDefine.ts:211-213), read as the game socket's is. A ticket that stands for
    /// nobody is refused with 401: no family has a branch for a chat that refuses, the game socket tells the page (its 400), and the page's
    /// next reconnect opens both with a new ticket (C5BCLGameController.ts:95-106). <c>room_id</c> names its room — if a lane registered one
    /// (<see cref="ILivestreamChat"/>, live-core-3); else the chat is mute.
    /// </summary>
    private static async Task ServeChatAsync(
        HttpContext http,
        LiveAgentTickets tickets,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        C5LiveSockets sockets,
        ILivestreamChat livestreamChat,
        TimeProvider time,
        ILoggerFactory loggers)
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

        var (read, player) = await ResolveAsync(http, http.Request.Query["access_token"].ToString(), tickets, gate, time, loggers);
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
        var chat = new C5ChatSocket(socket, player, livestreamChat, http.Request.Query["room_id"].ToString(), time, loggers.CreateLogger<C5ChatSocket>());
        using var membership = sockets.Join(chat);
        await chat.RunAsync(http.RequestAborted);
    }

    /// <summary>
    /// The game socket's admission on the host's wire: who <paramref name="token"/> stands for, read through the host's database door
    /// within the admission budget — or the frame it is told (an empty token too, read nowhere). Read false when it could not be read —
    /// 503 written: the token may be good, and the page opens the same URL again.
    /// </summary>
    private static async Task<(bool Read, C5Admission Admission)> AdmitAsync(
        HttpContext http, string token, IC5Dialect dialect, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        if (token.Length == 0)
        {
            return (true, C5Admission.Refused(dialect.NobodyFrame));
        }

        using var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token);
        try
        {
            return (true, await gate.RunAsync(t => dialect.AdmitAsync(token, t), bounded.Token));
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            Log.AdmissionFailed(loggers.CreateLogger(typeof(C5LiveHosting).FullName!), ex, http.Request.Path.Value);
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return (false, C5Admission.Refused(dialect.NobodyFrame));
        }
    }

    /// <summary>
    /// Who the chat's <paramref name="ticket"/> stands for, read through the host's database door within the admission budget: null for
    /// nobody (an empty ticket too). Read false when it could not be read — 503 written: the ticket may be good, and the page opens the same
    /// URL again.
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
            Log.AdmissionFailed(loggers.CreateLogger(typeof(C5LiveHosting).FullName!), ex, http.Request.Path.Value);
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return (false, null);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C5 live socket ({Path}) was refused with 503: its ticket could not be read")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception, string? path);
    }
}

/// <summary>The host's C5 live games by the <c>gameId</c> of their URL (<see cref="C5LiveHosting.Games"/>).</summary>
internal sealed record C5LiveGames(FrozenDictionary<string, IC5LiveGame> ByWireGameId);
