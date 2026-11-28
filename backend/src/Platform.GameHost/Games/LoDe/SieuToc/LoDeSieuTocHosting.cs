using System.Net.WebSockets;
using System.Threading.RateLimiting;
using Games.LoDe;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// Lô Đề Nhanh (gid 303) in the game host (docs/THIET-KE-LO-DE.md §3, §8): the family's stores, the draw driver (a drain
/// participant: it hands its lease over), the REST calls under <see cref="LoDeSieuTocRest.Prefix"/> and the chat socket at
/// <see cref="LoDeSieuTocRest.SocketPath"/>, its room this host's — and the bots that talk in it and race on the ranking
/// (§18, <see cref="LoDeSieuTocBotOptions"/>). Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the sockets' cap, the drain, the bus.
/// </summary>
internal static class LoDeSieuTocHosting
{
    /// <summary>The client's chat room (LDSTWebSocketHandler.ts:28).</summary>
    public const string ChatRoom = "lodesieutoc_new";

    /// <summary>
    /// The page's own warning: drawn red with no name (LDSTChatItemView.ts:58; LDSTChatController.ts:91, as LDSTChatView.ts:148, 157 uses
    /// it). Not "": 303 draws that as ": words".
    /// </summary>
    public const string WarningName = "SystemWarning";

    private const string AddressPolicy = "lodesieutoc-address";

    public static IServiceCollection AddLoDeSieuToc(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            // Tài Xỉu registers the one store of the switches; Lô Đề's driver reads the same.
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The family's stores, for both of its games: the game is a parameter of every call.
        services.TryAddSingleton<LoDeDrawStore>();
        services.TryAddSingleton<LoDeHistoryStore>();
        // The crowd names' split, read from the same configuration whoever registers it first (BaccaratHosting, SicboBotHosting).
        services.AddCrowdTimeline();
        // The chat room's tail: its last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        return services
            // The bots, display-only (§18): the crowd's names talk in the room and race on the ranking, each by its switch.
            .AddSingleton(LoDeSieuTocBotOptions.FromConfiguration(configuration))
            .AddKeyedSingleton(LoDeSieuTocOptions.GameId, (provider, _) => new LoDeVirtualTop(
                provider.GetRequiredService<LoDeHistoryStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                LoDeSieuTocOptions.GameId,
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<LoDeSieuTocBotOptions>().VirtualTopEnabled,
                provider.GetRequiredService<IBotKnobs>()))
            .AddSingleton(provider => new LoDeSieuTocBotChatter(
                provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeSieuTocOptions.GameId),
                provider.GetRequiredService<LoDeSieuTocBotOptions>(),
                provider.GetRequiredService<LoDeSieuTocOptions>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddHostedService<LoDeSieuTocBotChatterLoop>()
            .AddSingleton(LoDeSieuTocOptions.Production)
            .AddSingleton(provider => new LoDeSieuTocDriver(
                provider.GetRequiredService<LoDeDrawStore>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<LoDeSieuTocOptions>(),
                // The cryptographic generator (CLAUDE.md rule 15), steered by the admin's levers (§11) only while public
                // sign-up is closed — the lab gate of every game's set result.
                new LeveredSheets(new CryptoRandomSource(), IdentityOptions.RegistrationClosed(configuration)),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<LoDeSieuTocDriver>>()))
            .AddHostedService(provider => provider.GetRequiredService<LoDeSieuTocDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LoDeSieuTocDriver>())
            .AddKeyedSingleton(LoDeSieuTocOptions.GameId, (provider, _) => new LoDeChatRoom(
                ChatRoom,
                WarningName,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IClusterBus>(),
                provider.GetRequiredService<ILogger<LoDeChatRoom>>(),
                LoDeSieuTocOptions.GameId,
                provider.GetRequiredService<BotChatTails>(),
                provider.GetRequiredService<IBotKnobs>()))
            // Not AddHostedService: it registers by TryAddEnumerable, one hosted service an implementation type — 302's room
            // would never start.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeSieuTocOptions.GameId))
            // After the driver: the lease is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeSieuTocOptions.GameId))
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeSieuTocOptions.GameId))
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapLoDeSieuToc(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapLoDeSieuTocRest();
        app.Map(LoDeSieuTocRest.SocketPath, ServeChatAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// One chat socket: a WebSocket upgrade, within the host's cap and not while it drains; the login comes as its first
    /// message (<see cref="LoDeChatSocket"/>), not in the URL.
    /// </summary>
    private static async Task ServeChatAsync(
        HttpContext http,
        IIdentityService identity,
        DatabaseWork database,
        ILedgerAccounts ledger,
        SocketCapacity capacity,
        SocketDrain drain,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var room = http.RequestServices.GetRequiredKeyedService<LoDeChatRoom>(LoDeSieuTocOptions.GameId);
        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining || room.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var chat = new LoDeChatSocket(
            socket, room, identity, database, ledger, time, loggers.CreateLogger<LoDeChatSocket>(), http.RequestServices.GetService<PlayerRestrictions>());
        using var membership = room.Join(chat);
        await chat.RunAsync(http.RequestAborted);
    }
}
