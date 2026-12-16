using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// The cc30 framework in the game host (docs/THIET-KE-BACCARAT.md §3.1): the one socket at <c>/socket.io/</c> every cc30
/// bundle opens (GN:1223-1253), its sockets' registry and drain, and the clock their messages are stamped with. Each game
/// registers itself as an <see cref="ICc30Game"/> BEFORE <see cref="AddCc30"/> — the drain hands every game's round over
/// before the sockets are told to go. Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>):
/// the database door, the sockets' cap and the drain.
/// </summary>
internal static partial class Cc30Hosting
{
    /// <summary>The path socket.io-client 2 opens by default (the client sets no other, GN:1223-1253).</summary>
    public const string SocketPath = "/socket.io/";

    private const string AddressPolicy = "cc30-address";

    /// <summary>The clock is the games' too: register it before them with <see cref="AddCc30Clock"/>.</summary>
    public static IServiceCollection AddCc30(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(ICc30Game)))
        {
            throw new InvalidOperationException("No cc30 game is registered before the cc30 socket.");
        }

        return services
            .AddCc30Clock()
            .AddSingleton<Cc30Sockets>()
            // After every game's driver: the rounds are handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<Cc30Sockets>())
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredService<Cc30Sockets>())
            // A socket of a game its player is banned from is closed at the host's next read of the bans (part B2 §4.4).
            .AddSingleton<IGameBanBook>(provider => provider.GetRequiredService<Cc30Sockets>())
            .AddHostedService<Cc30Bus>()
            .AddSingleton(provider => new Cc30Services(
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IIdentityService>(),
                provider.GetService<PlayerRestrictions>(),
                provider.GetRequiredService<ICc30Dialect>().RenewsToken))
            .AddSingleton(provider => Games(provider.GetServices<ICc30Game>()))
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>The one clock of the cc30 games and their sockets (one database).</summary>
    public static IServiceCollection AddCc30Clock(this IServiceCollection services)
    {
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(Cc30Clock)))
        {
            services.AddSingleton<Cc30Clock>();
        }

        return services;
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapCc30(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Resolved here: a host whose games collide does not start.
        _ = app.Services.GetRequiredService<Cc30Games>();
        app.Map(SocketPath, ServeAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>The games in registration order; two with one service id are a configuration error, refused at start.</summary>
    internal static Cc30Games Games(IEnumerable<ICc30Game> games)
    {
        var all = games.ToList();
        var twice = all.GroupBy(game => game.ServiceId, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (twice is not null)
        {
            throw new InvalidOperationException($"Two cc30 games serve service {twice.Key}.");
        }

        return all.Count > 0 ? new Cc30Games(all) : throw new InvalidOperationException("No cc30 game is registered.");
    }

    /// <summary>
    /// One cc30 socket: <c>?EIO=3&amp;transport=websocket&amp;token=…</c> (GN:1213-1253); the token is the one the portal's lobby
    /// handed its client (auth/token/login hands it back unchanged), authenticated as the portal's door reads it (<see cref="ICc30Dialect"/>)
    /// through the host's database door before the upgrade. The socket is handed the games the door serves alone
    /// (<see cref="ICc30Dialect.Serves"/>); a door that serves none of the host's is 404. The host's cap and its drain hold as for every socket.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        ICc30Dialect dialect,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        Cc30Sockets sockets,
        Cc30Services services,
        Cc30Games games,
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

        var served = games.All.Where(game => dialect.Serves(game.GameId)).ToList();
        if (served.Count == 0)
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

        var token = query["token"].ToString();
        Session? player;
        using (var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time))
        using (var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token))
        {
            try
            {
                player = token.Length == 0 ? null : await gate.RunAsync(t => dialect.AuthenticateAsync(token, t), bounded.Token);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                Log.AdmissionFailed(loggers.CreateLogger(typeof(Cc30Hosting).FullName!), ex);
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
        var session = new Cc30Session(connection, player, token, services, served, loggers.CreateLogger<Cc30Session>());
        using var membership = sockets.Join(session);
        await connection.RunAsync(session, http.RequestAborted);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A cc30 socket opening was refused with 503: its token could not be checked")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception);
    }
}

/// <summary>The host's cc30 games, in registration order, each service once (<see cref="Cc30Hosting.Games"/>).</summary>
internal sealed record Cc30Games(IReadOnlyList<ICc30Game> All);
