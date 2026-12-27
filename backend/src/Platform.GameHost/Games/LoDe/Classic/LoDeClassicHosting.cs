using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề (gid 302) in the game host (docs/THIET-KE-LO-DE.md §5.2, §8): the family's stores and the game's own (stations,
/// kept sheets), the two sources over HTTP, the draw driver (a drain participant: it hands its lease over), the chat room's
/// names (§19, <see cref="LoDeClassicBotOptions"/>), and the REST calls under <see cref="LoDeClassicRest.Prefix"/> — the
/// generation-B wire the Go88 and Hitclub clients read (docs/cong/go88/HOP-DONG-LO-DE.md §3), and its chat on the minigame socket
/// (<see cref="LoDeClassicChat"/>, §9; its commands declared by the dialect: ZoneCommands.ForGenerationB) — a room of the core's live
/// chat, where the crowd's names talk while the switch is on (<see cref="LoDeClassicBotChatter"/>). Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the sockets' cap, the drain, the bus.
/// </summary>
internal static class LoDeClassicHosting
{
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
        return services
            .AddSingleton(LoDeClassicOptions.Production)
            .AddSingleton(LoDeClassicBotOptions.FromConfiguration(configuration))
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
            .AddSingleton(new LivestreamChatRoom(LoDeClassicChat.Game, C5RoomId: null, LoDeClassicChat.Rules))
            .AddSingleton<LoDeClassicChat>()
            .AddSingleton(provider => new LoDeClassicBotChatter(
                provider.GetRequiredService<LoDeClassicChat>(),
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
        return app;
    }
}
