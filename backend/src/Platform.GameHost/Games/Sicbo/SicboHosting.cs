using System.Threading.RateLimiting;
using Games.Sicbo;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Sicbo in the game host (docs/THIET-KE-SICBO.md §4): its store, the round driver (a drain participant), the bet writer,
/// the table and its narrator, and the cc30 socket at <c>/socket.io/</c> the client opens (GN:1223-1253). Requires the
/// realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the jitter, the sockets'
/// cap and the drain.
/// </summary>
internal static partial class SicboHosting
{
    /// <summary>The path socket.io-client 2 opens by default (the client sets no other, GN:1223-1253).</summary>
    public const string SocketPath = "/socket.io/";

    private const string AddressPolicy = "sicbo-address";

    public static IServiceCollection AddSicbo(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        return services
            .AddSingleton(SicboOptions.Production)
            .AddSingleton<SicboMetrics>()
            .AddSingleton<IRandomSource, CryptoRandomSource>()
            .AddSingleton<ISicboRoundStore, SicboRoundStore>()
            .TryAddGameSwitches()
            .AddSingleton<SicboClock>()
            .AddSingleton<SicboRoom>()
            // Their SicboBotOptions come from AddSicboBots.
            .AddSingleton<SicboCrowd>()
            .AddSingleton<SicboVirtualTable>()
            .AddSingleton<SicboBotChatter>()
            .AddSingleton<SicboDriver>()
            .AddHostedService(provider => provider.GetRequiredService<SicboDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<SicboDriver>())
            .AddSingleton<SicboSockets>()
            .AddHostedService(provider => provider.GetRequiredService<SicboSockets>())
            // After the driver: the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<SicboSockets>())
            .AddSingleton<SicboBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<SicboBetWriter>())
            .AddSingleton<SicboNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<SicboNarrator>())
            .AddSingleton(provider => new SicboServices(
                provider.GetRequiredService<ISicboRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<SicboRoom>(),
                provider.GetRequiredService<SicboNarrator>(),
                provider.GetRequiredService<SicboBetWriter>(),
                provider.GetRequiredService<SicboClock>(),
                provider.GetRequiredService<SicboOptions>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IIdentityService>()))
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapSicbo(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Map(SocketPath, ServeAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    private static IServiceCollection TryAddGameSwitches(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; Sicbo's driver reads the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        return services;
    }

    /// <summary>
    /// One cc30 socket: <c>?EIO=3&amp;transport=websocket&amp;token=…</c> (GN:1213-1253); the token is the player's access
    /// token (auth/token/login hands it back unchanged), authenticated through the host's database door before the upgrade.
    /// The host's cap and its drain hold as for every socket.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        IIdentityService identity,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        SicboSockets sockets,
        SicboServices services,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        var query = http.Request.Query;
        if (query["EIO"] != "3" || query["transport"] != "websocket" || !http.WebSockets.IsWebSocketRequest)
        {
            // The client opens a WebSocket of engine.io 3 only (transports ["websocket"], GN:1224, 1244): never a poll.
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var token = query["token"].ToString();
        Session? player;
        using (var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time))
        using (var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token))
        {
            try
            {
                player = token.Length == 0 ? null : await gate.RunAsync(t => identity.AuthenticateAccessTokenAsync(token, t), bounded.Token);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                Log.AdmissionFailed(loggers.CreateLogger(typeof(SicboHosting).FullName!), ex);
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
        }

        if (player is null)
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var connection = new Cc30Connection(socket, Guid.NewGuid().ToString(), time, loggers.CreateLogger<Cc30Connection>());
        var session = new SicboSession(connection, player, token, services, loggers.CreateLogger<SicboSession>());
        using var membership = sockets.Join(session);
        await connection.RunAsync(session, http.RequestAborted);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Sicbo socket opening was refused with 503: its token could not be checked")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception);
    }
}
