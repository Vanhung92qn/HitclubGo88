using Games.Aviator;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Aviator;

internal static class AviatorServiceCollectionExtensions
{
    /// <summary>
    /// Aviator in the game host (docs/THIET-KE-AVIATOR.md, docs/HOP-DONG-AVIATOR.md): its store and history under gid 506, the round driver (a drain participant: it
    /// hands the round over when the host stops, and refunds it only with nobody to take it), the narrator, its requests, and the game itself on the gateway
    /// (<see cref="IDualGame"/>). Requires the realtime services: the database door, the balances, the jitter, the gateway. The game's switch (game-switch 506) decides
    /// whether rounds open. The virtual table, its chat and top are display-only, each off unless set (<see cref="AviatorSunPhungBotOptions"/>).
    /// </summary>
    public static IServiceCollection AddAviator(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = AviatorSunPhungGame.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.TryAddKeyedSingleton(GameId, AviatorSunPhungGame.Production);
        services.TryAddKeyedSingleton<IRandomSource>(GameId, (_, _) => new CryptoRandomSource());
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        // The crowd's places of every game and the bot settings (the first registration stands), and the chat rooms' tails: the room's last
        // lines kept across a deploy (with the bot settings in the database).
        services.AddCrowdTimeline();
        services.AddBotChatTails();
        return services
            .AddSingleton<AviatorMetrics>()
            .AddKeyedSingleton<IAviatorRoundStore>(GameId, (provider, _) => new AviatorRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                provider.GetRequiredKeyedService<AviatorOptions>(GameId).Version,
                configuration,
                provider.GetRequiredService<ILogger<AviatorRoundStore>>()))
            .AddKeyedSingleton(GameId, (provider, _) => new AviatorHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), GameId))
            .AddSingleton(provider => new AviatorDriver(
                provider.GetRequiredKeyedService<IAviatorRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<AviatorOptions>(GameId),
                provider.GetRequiredKeyedService<IRandomSource>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<AviatorMetrics>(),
                provider.GetRequiredService<ILogger<AviatorDriver>>(),
                provider.GetRequiredService<AviatorSunPhungJackpot>()))
            .AddHostedService(provider => provider.GetRequiredService<AviatorDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<AviatorDriver>())
            .AddSingleton(AviatorSunPhungBotOptions.FromConfiguration(configuration))
            .AddSingleton<AviatorSunPhungCrowd>()
            .AddSingleton<AviatorSunPhungVirtualTable>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new AviatorSunPhungJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<AviatorHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<AviatorSunPhungVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<AviatorSunPhungJackpot>>()))
            .AddSingleton<AviatorSunPhungBotChatter>()
            .AddSingleton<AviatorSunPhungVirtualTop>()
            .AddSingleton<AviatorSunPhungNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<AviatorSunPhungNarrator>())
            .AddSingleton<AviatorSunPhungSubscribeCommand>()
            .AddSingleton<AviatorSunPhungUnsubscribeCommand>()
            .AddSingleton<AviatorSunPhungBetCommand>()
            .AddSingleton<AviatorSunPhungCashOutCommand>()
            .AddSingleton<AviatorSunPhungAutoCashOutCommand>()
            .AddSingleton<AviatorSunPhungHistoryCommand>()
            .AddSingleton<AviatorSunPhungTopCommand>()
            .AddSingleton<AviatorSunPhungJackpotHistoryCommand>()
            .AddSingleton<AviatorSunPhungChatCommand>()
            .AddSingleton<AviatorSunPhungBragCommand>()
            .AddSingleton<AviatorSunPhungChatHistoryCommand>()
            .AddSingleton<AviatorSunPhungPlayersCommand>()
            .AddSingleton<IDualGame, AviatorSunPhungXGame>();
    }
}
