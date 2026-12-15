using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Core.Identity;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Realtime;

internal static partial class RealtimeEndpoints
{
    /// <summary>Sends a WebSocket ping this often, and drops a client whose pong does not come back in as long.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The admission query's time, the wait for a permit of the <see cref="DatabaseGate"/> included. Past it, or when the
    /// database fails, the opening is refused with 503.
    /// </summary>
    public static readonly TimeSpan AdmissionBudget = TimeSpan.FromSeconds(5);

    private const string AddressPolicy = "realtime-address";

    /// <summary>
    /// The realtime frame: what every socket of the host shares (<see cref="RealtimeModule"/>, the host's first block). The games inside it
    /// come next as blocks of their own, then its second half (<see cref="AddRealtimeGateways"/>). Reads <see cref="RealtimeOptions"/>
    /// NOW: a host with an invalid setting dies at startup.
    /// </summary>
    public static IServiceCollection AddRealtimeEndpoints(this IServiceCollection services, IConfiguration configuration)
    {
        var options = RealtimeOptions.FromConfiguration(configuration);
        return services
            .AddMetrics()
            .AddSingleton(options)
            .AddSingleton<SocketRegistry>()
            .AddSingleton<SocketCapacity>()
            // What every socket of the host shares: one wire, the portal's (its dialect, with the table of zone requests and the paths
            // of house rooms reachable on it), one database door, one set of meters, one directory of the lobbies and one ticker board.
            .AddSocketDialect(configuration)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            // The balances the lobbies ask for together, read together; it reads through the drain, to the host's end.
            .AddSingleton<BalanceReader>()
            .AddHostedService(provider => provider.GetRequiredService<BalanceReader>())
            .AddSingleton(_ => RetryJitter.Random())
            .AddSingleton<LobbyDirectory>()
            .AddSingleton<TickerBoard>()
            // The lobby ticker's source (News & Mail lane, "Notify"): the admin's lines (game.lobby_notify_line, V483), read per host at
            // startup and every few seconds, DOMAIN.COM put as Platform:PublicOrigin's host, pushed to every lobby only when they changed.
            .AddSingleton((configuration.GetSection("LobbyTicker").Get<Platform.Infrastructure.Lobby.LobbyTickerOptions>() ?? new Platform.Infrastructure.Lobby.LobbyTickerOptions())
                with { Domain = Platform.Infrastructure.Lobby.LobbyTickerLines.DomainOf(configuration[Platform.Infrastructure.Hosting.PublicOrigin.ConfigurationKey]) })
            .AddSingleton<Platform.Infrastructure.Lobby.LobbyTickerStore>()
            .AddSingleton<LobbyTickerPump>()
            .AddHostedService(provider => provider.GetRequiredService<LobbyTickerPump>())
            // The lobbies' bells and news marks (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): read after a LogIn's reply, on the
            // background lane, through the queue LobbyPush drains.
            .AddSingleton<ILobbyBadges, LobbyBadges>()
            .AddSingleton<BadgeQueue>()
            .AddSingleton<PlayerBudgets>()
            .AddSingleton<AdmissionLog>()
            // SIGTERM drains (docs/THIET-KE-P4.md §4.7.1). Services stop together: Kestrel stops listening at the start of the
            // drain, not after the other services, and the host gives the connections 75 s to end — below Compose's
            // stop_grace_period of 90 s, past which Docker kills it.
            .AddSingleton<SocketDrain>()
            .AddHostedService(provider => provider.GetRequiredService<SocketDrain>())
            .Configure<HostOptions>(host =>
            {
                host.ServicesStopConcurrently = true;
                host.ShutdownTimeout = SocketDrain.ShutdownTimeout;
            })
            .AddHostedService<RealtimeMetricsLog>();
    }

    /// <summary>
    /// The lobby's side of the card tables (steps P6.L and P6.6): the table list, the tiles and the new tables of slot
    /// <paramref name="slot"/>. What it reads through — the games, the slots, the rooms and the slot's door — is what
    /// CardTableHosting.AddCardTables registers: both come with the card tables' block, under the tables' one switch (Tables:Slot,
    /// read where the host's blocks are listed: CardTableModules.Of).
    /// </summary>
    public static IServiceCollection AddLobbyTables(this IServiceCollection services, int slot) =>
        services.AddSingleton(provider => new LobbyTables(
            slot,
            provider.GetRequiredService<Platform.Infrastructure.Tables.ITableSlots>(),
            provider.GetRequiredService<RoomServices>(),
            provider.GetServices<Tables.ITableGame>(),
            provider.GetRequiredService<DatabaseWork>(),
            provider.GetRequiredService<RealtimeMetrics>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<LobbyTables>(),
            provider.GetRequiredService<TableWireTable>()));

    /// <summary>
    /// The realtime frame's second half (<see cref="RealtimeGatewaysModule"/>), after the games inside the frame (Tài Xỉu, the mini
    /// slots): the gateways whose requests the games register from their own folders, the sweeps and pushes every socket shares, and
    /// the openings' rate limit. Reads <see cref="RealtimeOptions"/> as <see cref="AddRealtimeEndpoints"/> does: the same values.
    /// </summary>
    public static IServiceCollection AddRealtimeGateways(this IServiceCollection services, IConfiguration configuration)
    {
        var options = RealtimeOptions.FromConfiguration(configuration);
        return services
            // The Dual socket's gateway (docs/HOP-DONG-DUAL.md): the requests of the games each registers from its own folder.
            .AddDualGateway()
            // The house-banked games' rooms on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md), each game from its own folder.
            .AddHouseRooms()
            // Ended logins reach their sockets: the bus fast, the sweep surely (docs/THIET-KE-P4.md §4.5.3-4.5.4).
            .AddSingleton<LoginSweep>()
            .AddHostedService(provider => provider.GetRequiredService<LoginSweep>())
            // The admin's game bans as this host reads them: what every gate of a new command asks (part B2 of
            // docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.2), read every 2 s and on player.restricted, closed past 10 s without a read.
            .AddSingleton<Platform.Infrastructure.Identity.IPlayerRestrictionStore, Platform.Infrastructure.Identity.PlayerRestrictionStore>()
            .AddSingleton<PlayerRestrictions>()
            .AddHostedService(provider => provider.GetRequiredService<PlayerRestrictions>())
            // The ledger's balances and the ticker reach the lobbies: pushed from the bus (docs/THIET-KE-P4.md §4.6).
            .AddSingleton<LobbyPush>()
            .AddHostedService(provider => provider.GetRequiredService<LobbyPush>())
            .AddRateLimiter(limiter =>
            {
                limiter.AddPolicy(AddressPolicy, http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => OpeningsBucket(options)));
                limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                limiter.OnRejected = (context, _) =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<RealtimeMetrics>().Admission(AdmissionOutcome.RateLimited);
                    return ValueTask.CompletedTask;
                };
            });
    }

    public static WebApplication MapRealtimeEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Built NOW: a table that refuses a declaration (ZoneCommands) stops the host here. Built at the first socket, it let
        // a host start, report healthy — and answer every opening with 500 (review P4.6 round 5). So are the house paths'.
        app.Services.GetRequiredService<ZoneCommands>();
        app.Services.GetRequiredService<HouseSocketPaths>();
        app.UseRateLimiter();
        app.UseWebSockets();
        app.Map("/ws/{endpoint}", ServeAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// Each client address's bucket of openings (docs/THIET-KE-P4.md §4.7.1, §12.2): <see cref="RealtimeOptions.OpeningsBurst"/> at
    /// once — a reconnection wave after a drain spends it — and <see cref="RealtimeOptions.OpeningsPerMinute"/> more each
    /// minute, what page loads spread over time take.
    /// </summary>
    internal static TokenBucketRateLimiterOptions OpeningsBucket(RealtimeOptions options) => new()
    {
        TokenLimit = options.OpeningsBurst,
        TokensPerPeriod = options.OpeningsPerMinute,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    private static async Task ServeAsync(
        HttpContext http,
        string endpoint,
        IIdentityService identity,
        TimeProvider time,
        SocketRegistry registry,
        SocketServices services,
        SocketDrain drain,
        DatabaseGate gate,
        SocketCapacity capacity,
        AdmissionLog admissionLog,
        ILoggerFactory loggers)
    {
        var metrics = services.Metrics;
        var dialect = services.Dialect;
        var slot = services.Rooms is not null ? dialect.SlotOf(endpoint) : null;
        var housePath = services.HousePaths.Of(endpoint);
        if (slot is null && housePath is null && !dialect.Serves(endpoint))
        {
            metrics.Admission(AdmissionOutcome.NotServed);
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!http.WebSockets.IsWebSocketRequest)
        {
            metrics.Admission(AdmissionOutcome.NotWebSocket);
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // The host's cap before anything is spent on the opening, the admission query included; its place is held until
        // the socket ends, or given back at once by a refusal below.
        using var place = capacity.TryTake();
        if (place is null)
        {
            metrics.Admission(AdmissionOutcome.Full);
            if (admissionLog.Full.TryWrite(out var heldBack))
            {
                var log = loggers.CreateLogger(typeof(RealtimeEndpoints).FullName!);
                if (heldBack == 0)
                {
                    AdmissionFull(log, capacity.Max);
                }
                else
                {
                    AdmissionFullAgain(log, capacity.Max, heldBack);
                }
            }

            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        // Admission: the handle the dialect reads (Sunwin: ?token=, the wsToken) must name a login, live or ended (§4.5.6): the
        // LogIn of an ended one says why, where a 401 told the client nothing (C10). It is a handle, not a credential — the
        // LogIn frame's credential proves who is there — so this only turns away sockets of no login. Never logged.
        var handle = dialect.HandleOf(http.Request);
        bool known;
        using (var budget = new CancellationTokenSource(AdmissionBudget, time))
        using (var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token))
        {
            try
            {
                // Through the gate, as every query a socket causes: a storm of openings waits there, not in the pool.
                known = await gate.RunAsync(token => identity.IsKnownHandleAsync(handle, token), bounded.Token);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                var log = loggers.CreateLogger(typeof(RealtimeEndpoints).FullName!);
                if (ex is OperationCanceledException || DatabaseErrors.IsTransient(ex))
                {
                    // One line per window, no stack trace: in a reconnect storm on a slow database every opening is refused
                    // (review round 3, P4 entry condition 6). The client retries on its own schedule.
                    metrics.Admission(AdmissionOutcome.Unavailable);
                    if (admissionLog.Unavailable.TryWrite(out var heldBack))
                    {
                        var failure = ex is OperationCanceledException ? "no answer within the admission budget" : DatabaseErrors.Describe(ex);
                        if (heldBack == 0)
                        {
                            AdmissionUnavailable(log, failure);
                        }
                        else
                        {
                            AdmissionUnavailableAgain(log, failure, heldBack);
                        }
                    }
                }
                else
                {
                    // Not a slow database: a rotated password, a missing migration, a bug. To the browser a 503 looks like
                    // a 401 or a 429 (an error event, then 1006), so this line is the only trace of it (review round 4).
                    metrics.Admission(AdmissionOutcome.Failed);
                    if (admissionLog.Failed.TryWrite(out var heldBack))
                    {
                        if (heldBack == 0)
                        {
                            AdmissionFailed(log, ex);
                        }
                        else
                        {
                            AdmissionFailedAgain(log, heldBack, ex);
                        }
                    }
                }

                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
        }

        if (!known)
        {
            metrics.Admission(AdmissionOutcome.NoLogin);
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { SubProtocol = dialect.SubProtocolOf(http.Request), KeepAliveInterval = KeepAlive, KeepAliveTimeout = KeepAlive });
        metrics.Admission(AdmissionOutcome.Accepted);
        metrics.SocketOpened(endpoint);
        try
        {
            var session = new SocketSession(socket, identity, registry, time, loggers.CreateLogger<SocketSession>(), services, slot, housePath);
            using var draining = drain.Join(session);
            await session.RunAsync(http.RequestAborted);
        }
        finally
        {
            metrics.SocketEnded(endpoint);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Socket opening refused with 503: the database is unavailable ({Failure})")]
    private static partial void AdmissionUnavailable(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Socket opening refused with 503: the database is unavailable ({Failure}); {HeldBack} more refused for it since the last line")]
    private static partial void AdmissionUnavailableAgain(ILogger logger, string failure, long heldBack);

    [LoggerMessage(Level = LogLevel.Error, Message = "Socket opening refused with 503: the admission query failed for a reason other than the database being unavailable")]
    private static partial void AdmissionFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Socket opening refused with 503: the admission query failed for a reason other than the database being unavailable; {HeldBack} more refused for it since the last line")]
    private static partial void AdmissionFailedAgain(ILogger logger, long heldBack, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Socket opening refused with 503: this host serves its maximum of {Max} sockets")]
    private static partial void AdmissionFull(ILogger logger, int max);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Socket opening refused with 503: this host serves its maximum of {Max} sockets; {HeldBack} more refused for it since the last line")]
    private static partial void AdmissionFullAgain(ILogger logger, int max, long heldBack);
}

/// <summary>How a socket opening ended: the outcome tag of realtime.admissions.</summary>
internal static class AdmissionOutcome
{
    /// <summary>Upgraded: a socket.</summary>
    public const string Accepted = "accepted";

    /// <summary>429: its address's bucket of openings empty (<see cref="RealtimeEndpoints.OpeningsBucket"/>), before any query.</summary>
    public const string RateLimited = "rate-limited";

    /// <summary>401: the handle names no login, live or ended.</summary>
    public const string NoLogin = "no-login";

    /// <summary>503: the database slow or down.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>503: the admission query failed for another reason — a rotated password, a missing migration, a bug.</summary>
    public const string Failed = "failed";

    /// <summary>503: the host serves its maximum of sockets (<see cref="RealtimeOptions.MaxSockets"/>), before any query.</summary>
    public const string Full = "full";

    /// <summary>404: a socket this phase does not serve.</summary>
    public const string NotServed = "not-served";

    /// <summary>400: no WebSocket upgrade.</summary>
    public const string NotWebSocket = "not-websocket";
}
