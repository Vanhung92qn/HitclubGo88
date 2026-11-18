using Games.SunRong;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.SunRong;

internal static class SunRongServiceCollectionExtensions
{
    /// <summary>
    /// Sun Rồng in the game host (docs/THIET-KE-SUN-RONG.md, docs/HOP-DONG-SUN-RONG.md): its store and history under gid 501, the round
    /// driver (a drain participant: it hands the round over when the host stops, and ends it only with nobody to take it), the narrator,
    /// its requests, and the game itself on the gateway (<see cref="IDualGame"/>). Requires the realtime services: the database door,
    /// the balances, the jitter, the gateway. The game's switch (game-switch 501) decides whether rounds open; V230 brings it closed.
    /// The admin's levers act at the close while public sign-up is closed (<paramref name="configuration"/>: the lab gate); the jackpot
    /// runs with its own switch on as well (<c>Jackpot:Games:501:Enabled</c>, <see cref="JackpotSwitch"/>).
    /// </summary>
    public static IServiceCollection AddSunRong(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = SunRongGame.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.TryAddKeyedSingleton(GameId, SunRongGame.Production);
        services.TryAddKeyedSingleton<IRandomSource>(GameId, (_, _) => new CryptoRandomSource());
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        // The crowd's places of every game (Crowd:Uses), as the other games with names register them: the first registration stands.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the room's last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        return services
            .AddSingleton<SunRongMetrics>()
            .AddKeyedSingleton<ISunRongRoundStore>(GameId, (provider, _) => new SunRongRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                configuration,
                provider.GetRequiredService<ILogger<SunRongRoundStore>>()))
            .AddKeyedSingleton(GameId, (provider, _) => new SunRongHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), GameId))
            // The virtual table, its chat and its top (docs/THIET-KE-SUN-RONG.md §11): display only, each with its switch (SunRong:Bots:*).
            .AddSingleton(SunRongBotOptions.FromConfiguration(configuration))
            .AddSingleton<SunRongCrowd>()
            .AddSingleton<SunRongVirtualTable>()
            .AddSingleton<SunRongBotChatter>()
            .AddSingleton<SunRongVirtualTop>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new SunRongJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<SunRongHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<SunRongVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<SunRongJackpot>>()))
            .AddSingleton(provider => new SunRongDriver(
                provider.GetRequiredKeyedService<ISunRongRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<SunRongOptions>(GameId),
                provider.GetRequiredKeyedService<IRandomSource>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<SunRongMetrics>(),
                provider.GetRequiredService<ILogger<SunRongDriver>>(),
                provider.GetRequiredService<SunRongJackpot>()))
            .AddHostedService(provider => provider.GetRequiredService<SunRongDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<SunRongDriver>())
            .AddSingleton<SunRongNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<SunRongNarrator>())
            .AddSingleton<SunRongSubscribeCommand>()
            .AddSingleton<SunRongUnsubscribeCommand>()
            .AddSingleton<SunRongBetCommand>()
            .AddSingleton<SunRongHistoryCommand>()
            .AddSingleton<SunRongTopCommand>()
            .AddSingleton<SunRongJackpotHistoryCommand>()
            .AddSingleton<SunRongChatCommand>()
            .AddSingleton<SunRongChatHistoryCommand>()
            .AddSingleton<SunRongPlayersCommand>()
            .AddSingleton<IDualGame, SunRongXGame>();
    }
}
