using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415 in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-KENO.md): its round store, the round driver (a drain
/// participant: it hands the round over when the host stops), the history its REST reads, the narrator that tells the pages' sockets (a drain
/// participant too: their sockets go with 1012), and its REST and socket (<see cref="KenoTwentyOfEightyRoutes"/>, mapped by the core as a live
/// lane's: <see cref="ILiveRoutes"/>), and its chat on the minigame socket (<see cref="KenoTwentyOfEightyChat"/>, its commands declared by the
/// dialect: ZoneCommands.ForGenerationB) — a room of the core's live chat. Its guests (<see cref="KenoTwentyOfEightyGuests"/>, off unless
/// <c>Keno:TwentyOfEighty:Bots:Enabled</c>) are shown placing tickets on the page's board and talking in its chat: told and nothing else.
/// Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 2415.
/// </summary>
internal static class KenoTwentyOfEightyHosting
{
    public static IServiceCollection AddKenoTwentyOfEighty(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        return services
            .AddCrowdTimeline()
            .AddSingleton(KenoTwentyOfEightyBotOptions.From(configuration))
            .AddSingleton(provider => new KenoTwentyOfEightyCrowd(
                provider.GetRequiredService<KenoTwentyOfEightyBotOptions>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddHostedService<KenoTwentyOfEightyGuests>()
            .AddSingleton<KenoTwentyOfEightyMetrics>()
            .AddSingleton<IKenoTwentyOfEightyRoundStore>(provider => new KenoTwentyOfEightyRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<KenoTwentyOfEightyRoundStore>>()))
            .AddSingleton(provider => new KenoTwentyOfEightyHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton<KenoTwentyOfEightyDriver>()
            .AddHostedService(provider => provider.GetRequiredService<KenoTwentyOfEightyDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<KenoTwentyOfEightyDriver>())
            .AddSingleton<KenoTwentyOfEightyNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<KenoTwentyOfEightyNarrator>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<KenoTwentyOfEightyNarrator>())
            .AddSingleton<ILiveRoutes, KenoTwentyOfEightyRoutes>()
            .AddSingleton(new LivestreamChatRoom(KenoTwentyOfEightyChat.Game, C5RoomId: null, KenoTwentyOfEightyChat.Rules))
            .AddSingleton<KenoTwentyOfEightyChat>();
    }
}
