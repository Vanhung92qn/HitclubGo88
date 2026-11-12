using System.Collections.Frozen;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 live pages' game socket in the game host (docs/THIET-KE-LIVE.md §6.2, C3b step 3): <see cref="SocketPath"/>, reached through
/// Caddy's <c>/ws/*</c>; its sockets' registry, its drain and its bus. Each game lane registers its table as an
/// <see cref="IC5LiveGame"/>. Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>: the database door,
/// the sockets' cap and the drain) and the live money (<see cref="LiveHosting.AddLiveMoney"/>: the tables; its round drivers drain
/// first).
/// </summary>
internal static partial class C5LiveHosting
{
    /// <summary>The game socket every C5 bundle opens; its own parameters after it (<c>?token=&amp;tableId=&amp;gameId=</c>, in its own order).</summary>
    public const string SocketPath = "/ws/c5-live";

    private const string AddressPolicy = "c5-live-address";

    /// <summary>After <see cref="LiveHosting.AddLiveMoney"/>: the round drivers drain before the sockets are told to go.</summary>
    public static IServiceCollection AddC5Live(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        services.TryAddSingleton<LiveAgentTickets>();
        return services
            .AddSingleton<C5LiveSockets>()
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<C5LiveSockets>())
            .AddHostedService<C5LiveBus>()
            .AddSingleton(provider => Games(provider.GetServices<IC5LiveGame>(), provider.GetRequiredService<LiveTables>()))
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapC5Live(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Resolved here: a host whose games collide, or name a table it does not read, does not start.
        _ = app.Services.GetRequiredService<C5LiveGames>();
        app.Map(SocketPath, ServeAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// The games by the <c>gameId</c> of their URL. Two of one wire id, or one whose table this host does not read (no rules given: it
    /// opens no round and nothing could be told of it), are a configuration error, refused at start.
    /// </summary>
    internal static C5LiveGames Games(IEnumerable<IC5LiveGame> games, LiveTables tables)
    {
        var byWire = new Dictionary<string, IC5LiveGame>(StringComparer.Ordinal);
        foreach (var game in games)
        {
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
    /// C5XDLConfig.ts:72-74, C5_RHLDefine.ts:207-209): <c>gameId</c> names the game (none of ours ⇒ 404), <c>token</c> is the page's agent
    /// ticket (<see cref="LiveAgentTickets"/>), read through the host's database door BEFORE the upgrade (it could not be read ⇒ 503: it
    /// may be good, and the page opens the same URL again). A ticket that stands for nobody is told so on the socket
    /// (<see cref="C5LiveSocket.TellTicketEndedAsync"/>) — a 401 before the upgrade is read by no page: Sicbo and Rồng Hổ would open the
    /// same URL with it again and again (C5SBL_GameController.ts:864-869, C5_RHLViewController.ts:772-778). The host's cap and its drain
    /// hold as for every socket.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        LiveAgentTickets tickets,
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
        if (!games.ByWireGameId.TryGetValue(query["gameId"].ToString(), out var game))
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

        var ticket = query["token"].ToString();
        Session? player;
        using (var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time))
        using (var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token))
        {
            try
            {
                player = ticket.Length == 0 ? null : await gate.RunAsync(t => tickets.ResolveAsync(ticket, t), bounded.Token);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                Log.AdmissionFailed(loggers.CreateLogger(typeof(C5LiveHosting).FullName!), ex, game.GameId);
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        if (player is null)
        {
            await C5LiveSocket.TellTicketEndedAsync(socket, time, http.RequestAborted);
            return;
        }

        var page = new C5LiveSocket(socket, player, game, tables, time, loggers.CreateLogger<C5LiveSocket>());
        using var membership = sockets.Join(page);
        await page.RunAsync(http.RequestAborted);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C5 live socket of game {GameId} was refused with 503: its ticket could not be read")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception, short gameId);
    }
}

/// <summary>The host's C5 live games by the <c>gameId</c> of their URL (<see cref="C5LiveHosting.Games"/>).</summary>
internal sealed record C5LiveGames(FrozenDictionary<string, IC5LiveGame> ByWireGameId);
