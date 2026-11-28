using System.Threading.RateLimiting;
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
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề (gid 302) in the game host (docs/THIET-KE-LO-DE.md §5.2, §8): the family's stores and the game's own (stations,
/// kept sheets), the two sources over HTTP, the draw driver (a drain participant: it hands its lease over), the bots —
/// the chat room's names and the ranking's virtual top (§19, <see cref="LoDeClassicBotOptions"/>) —, the REST calls
/// under <see cref="LoDeClassicRest.Prefix"/>, the chat socket at <see cref="LoDeClassicRest.SocketPath"/> (its room "lode",
/// this host's) and the live board's at <see cref="LoDeClassicRest.LivePath"/>. Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the sockets' cap, the drain, the bus.
/// </summary>
internal static class LoDeClassicHosting
{
    /// <summary>The client's chat room (Define2.ts:111). Its tickets' room, "lode_ticket", the client keeps and never shows: not served.</summary>
    public const string ChatRoom = "lode";

    /// <summary>
    /// The page's own warning: from no one, drawn red with no name (ChatController.ts:116 — the button the scene wires, LoDe.scene:521228 —
    /// LoDeChatItem.ts:66-69). Not "SystemWarning": 302 draws that one green (LoDeChatItem.ts:58).
    /// </summary>
    public const string WarningName = "";

    private const string AddressPolicy = "lode-address";

    public static IServiceCollection AddLoDeClassic(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.TryAddSingleton<LoDeDrawStore>();
        services.TryAddSingleton<LoDeHistoryStore>();
        services.TryAddSingleton<LoDeClassicStore>();
        services.AddCrowdTimeline();
        // The chat room's tail: its last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        services.AddHttpClient(LoDeSheetSources.ClientName, client =>
        {
            client.Timeout = LoDeSheetSources.Timeout;
            client.DefaultRequestHeaders.UserAgent.ParseAdd(LoDeSheetSources.UserAgent);
        });
        services.AddHttpClient(LoDeLiveFeeds.ClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd(LoDeLiveFeeds.UserAgent);
        });
        return services
            .AddSingleton(LoDeClassicOptions.Production)
            .AddSingleton(LoDeClassicBotOptions.FromConfiguration(configuration))
            .AddSingleton(provider => new LoDeClassicVirtualTop(
                provider.GetRequiredService<LoDeHistoryStore>(),
                provider.GetRequiredService<LoDeClassicStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<LoDeClassicBotOptions>().VirtualTopEnabled,
                provider.GetRequiredService<IBotKnobs>()))
            .AddSingleton<ILoDeSheetSources, LoDeSheetSources>()
            .AddSingleton(provider => new LoDeClassicDriver(
                provider.GetRequiredService<LoDeDrawStore>(),
                provider.GetRequiredService<LoDeClassicStore>(),
                provider.GetRequiredService<ILoDeSheetSources>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<LoDeClassicOptions>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<LoDeClassicDriver>>()))
            .AddHostedService(provider => provider.GetRequiredService<LoDeClassicDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LoDeClassicDriver>())
            .AddSingleton<ILoDeLiveFeeds, LoDeLiveFeeds>()
            .AddSingleton<LoDeLiveDrawing>()
            .AddHostedService(provider => provider.GetRequiredService<LoDeLiveDrawing>())
            .AddKeyedSingleton(LoDeClassicOptions.GameId, (provider, _) => new LoDeChatRoom(
                ChatRoom,
                WarningName,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IClusterBus>(),
                provider.GetRequiredService<ILogger<LoDeChatRoom>>(),
                LoDeClassicOptions.GameId,
                provider.GetRequiredService<BotChatTails>(),
                provider.GetRequiredService<IBotKnobs>()))
            // Not AddHostedService: one hosted service an implementation type, and 303's room is a LoDeChatRoom too.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeClassicOptions.GameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeClassicOptions.GameId))
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeClassicOptions.GameId))
            .AddSingleton(provider => new LoDeClassicBotChatter(
                provider.GetRequiredKeyedService<LoDeChatRoom>(LoDeClassicOptions.GameId),
                provider.GetRequiredService<LoDeClassicBotOptions>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddHostedService<LoDeClassicBotChatterLoop>()
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapLoDeClassic(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapLoDeClassicRest();
        app.Map(LoDeClassicRest.SocketPath, ServeChatAsync).RequireRateLimiting(AddressPolicy);
        app.Map(LoDeClassicRest.LivePath, ServeLiveAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>One chat socket, as Lô Đề Nhanh's: its login the first message, its room this host's "lode".</summary>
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

        var room = http.RequestServices.GetRequiredKeyedService<LoDeChatRoom>(LoDeClassicOptions.GameId);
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

    /// <summary>One socket of the live board: no login (the client sends none), within the host's cap and not while it drains.</summary>
    private static async Task ServeLiveAsync(
        HttpContext http,
        LoDeClassicStore classic,
        LoDeLiveDrawing drawing,
        DatabaseWork database,
        BusinessCalendar calendar,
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

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        using var viewer = drawing.Watch();
        using var live = new LoDeClassicLiveSocket(socket, classic, drawing, database, calendar, drain, time, loggers.CreateLogger<LoDeClassicLiveSocket>());
        await live.RunAsync(http.RequestAborted);
    }
}
