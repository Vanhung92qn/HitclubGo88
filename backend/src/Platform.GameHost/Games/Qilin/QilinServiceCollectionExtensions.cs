using Games.Qilin;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Qilin;

internal static class QilinServiceCollectionExtensions
{
    /// <summary>
    /// Kỳ Lân in the game host (docs/THIET-KE-QILIN.md, docs/HOP-DONG-QILIN.md): its store and history under gid 508, the round driver (a
    /// drain participant: it hands the round over when the host stops, and ends it only with nobody to take it), the narrator, its requests,
    /// and the game itself on the gateway (<see cref="IDualGame"/>). Requires the realtime services: the database door, the balances, the
    /// jitter, the gateway. The game's switch (game-switch 508) decides whether rounds open; V290 brings it closed.
    /// <paramref name="configuration"/> is the lab gate the store reads at each close: while public sign-up is closed the admin's levers
    /// act (V292); the jackpot runs with its own switch on as well (<c>Jackpot:Games:508:Enabled</c>, <see cref="JackpotSwitch"/>, V293).
    /// </summary>
    public static IServiceCollection AddQilin(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = QilinGame.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.TryAddKeyedSingleton(GameId, QilinGame.Production);
        services.TryAddKeyedSingleton<IRandomSource>(GameId, (_, _) => new CryptoRandomSource());
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        // The crowd's places of every game (Crowd:Uses), as the other games with names register them: the first registration stands.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the room's last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        return services
            .AddSingleton<QilinMetrics>()
            .AddKeyedSingleton<IQilinRoundStore>(GameId, (provider, _) => new QilinRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                GameId,
                configuration,
                provider.GetRequiredService<ILogger<QilinRoundStore>>()))
            .AddKeyedSingleton(GameId, (provider, _) => new QilinHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), GameId))
            // The virtual table, its chat and its top (docs/THIET-KE-QILIN.md §12): display only, each with its switch (Qilin:Bots:*).
            .AddSingleton(QilinBotOptions.FromConfiguration(configuration))
            .AddSingleton<QilinCrowd>()
            .AddSingleton<QilinVirtualTable>()
            .AddSingleton<QilinBotChatter>()
            .AddSingleton<QilinVirtualTop>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new QilinJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<QilinHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<QilinVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<QilinJackpot>>()))
            .AddSingleton(provider => new QilinDriver(
                provider.GetRequiredKeyedService<IQilinRoundStore>(GameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<QilinOptions>(GameId),
                provider.GetRequiredKeyedService<IRandomSource>(GameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<QilinMetrics>(),
                provider.GetRequiredService<ILogger<QilinDriver>>(),
                provider.GetRequiredService<QilinJackpot>()))
            .AddHostedService(provider => provider.GetRequiredService<QilinDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<QilinDriver>())
            .AddSingleton<QilinNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<QilinNarrator>())
            .AddSingleton<QilinSubscribeCommand>()
            .AddSingleton<QilinUnsubscribeCommand>()
            .AddSingleton<QilinBetCommand>()
            .AddSingleton<QilinHistoryCommand>()
            .AddSingleton<QilinTopCommand>()
            .AddSingleton<QilinJackpotHistoryCommand>()
            .AddSingleton<QilinChatCommand>()
            .AddSingleton<QilinChatHistoryCommand>()
            .AddSingleton<QilinPlayersCommand>()
            .AddSingleton<IDualGame, QilinDualGame>();
    }
}
