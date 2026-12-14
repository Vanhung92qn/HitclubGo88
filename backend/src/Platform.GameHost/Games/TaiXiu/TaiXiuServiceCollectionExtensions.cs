using Games.TaiXiu;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

internal static class TaiXiuServiceCollectionExtensions
{
    /// <summary>
    /// Tài Xỉu in the game host (docs/THIET-KE-P5.md §4): its store, the round as this host reads it, the bet writer, the
    /// round driver (a drain participant: it hands the round over when the host stops), the narrator and the requests. Reads
    /// <see cref="TaiXiuOptions"/> NOW: a host with an invalid setting dies at startup. Requires the database, the ledger
    /// and the realtime services (<see cref="DatabaseWork"/>, <see cref="RetryJitter"/>).
    /// </summary>
    public static IServiceCollection AddTaiXiu(this IServiceCollection services, IConfiguration configuration)
    {
        // Which game takes which of the crowd's names (Crowd:Uses), for every game to inject: read NOW, so a setting that cannot
        // hold kills the host at startup.
        services.AddCrowdTimeline();
        // The bot fund is shared across games (Sicbo registers it too); first one in wins. So is the bot bet budget: ONE
        // for every game's director (Bots:BetsPerSecond).
        services.TryAddSingleton<BotFund>();
        services.TryAddSingleton<BotBetBudget>();
        return services
            .AddSingleton(TaiXiuOptions.FromConfiguration(configuration))
            .AddSingleton<TaiXiuMetrics>()
            .AddSingleton<IDieSource, CryptoDieSource>()
            .AddSingleton<ITaiXiuRoundStore>(provider => new TaiXiuRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<TaiXiuOptions>().GameId,
                provider.GetService<IConfiguration>(),
                provider.GetService<ILogger<TaiXiuRoundStore>>()))
            .AddSingleton<IGameSwitches, GameSwitchStore>()
            .AddSingleton<ITaiXiuChat>(provider => new TaiXiuChatStore(
                provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TaiXiuOptions>().GameId))
            .AddSingleton<TaiXiuRoundView>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuRoundView>())
            .AddSingleton<TaiXiuPositionReader>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuPositionReader>())
            .AddSingleton(provider => new BetWriter(
                provider.GetRequiredService<ITaiXiuRoundStore>(),
                provider.GetRequiredService<TaiXiuRoundView>(),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<TaiXiuMetrics>(),
                provider.GetRequiredService<ILogger<BetWriter>>())
            {
                // The narrator learns a bet where its batch's outcome is handed out, not in the socket that asked for it.
                Taken = provider.GetRequiredService<TaiXiuNarrator>().BetTaken,
            })
            .AddHostedService(provider => provider.GetRequiredService<BetWriter>())
            .AddSingleton(provider => new RoundDriver(
                provider.GetRequiredService<ITaiXiuRoundStore>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<TaiXiuOptions>(),
                provider.GetRequiredService<IDieSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<TaiXiuMetrics>(),
                provider.GetRequiredService<ILogger<RoundDriver>>()))
            .AddHostedService(provider => provider.GetRequiredService<RoundDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<RoundDriver>())
            .AddSingleton<WakePump>()
            .AddSingleton(provider => ActivatorUtilities.CreateInstance<TaiXiuNarrator>(
                provider, provider.GetRequiredService<TaiXiuOptions>().GameId))
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuNarrator>())
            // The bots (P7a): place bets on the lease-holder when TaiXiu:Bots:Enabled; off by default, so a host without
            // the setting runs no bots. The real BetWriter carries their bets, so the money path is unchanged. The shared
            // BotFund (above) tops a depleted bot back up from coin_issuance (owner's decision B: no loss cap). Read the
            // options NOW (like TaiXiuOptions): a host with an invalid Bots setting dies at startup, not mid-round.
            .AddSingleton(TaiXiuBotOptions.FromConfiguration(configuration))
            .AddSingleton<TaiXiuBotChatter>()
            .AddSingleton<TaiXiuClassicBotDirector>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuClassicBotDirector>())
            // The crowd (P7c): two pools betting real money in chunks shown under crowd identities — on the lease-holder only,
            // and only while game.crowd_settings says so (read every round; off by default).
            .AddSingleton(provider => new TaiXiuClassicCrowdStore(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton(provider => new CrowdSettingsStore(provider.GetRequiredService<NpgsqlDataSource>()))
            // The crowd's names chat in the face bots' place (P7d): only with TaiXiu:Bots:Enabled false and ChatEnabled true.
            .AddSingleton<TaiXiuClassicCrowdChatter>()
            .AddSingleton<TaiXiuClassicCrowdDirector>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuClassicCrowdDirector>())
            .AddSingleton<TaiXiuSubscribeCommand>()
            .AddSingleton<TaiXiuUnsubscribeCommand>()
            .AddSingleton<TaiXiuSessionDetailCommand>()
            .AddSingleton<TaiXiuClassicBetHistoryCommand>()
            .AddSingleton<TaiXiuChatCommand>()
            .AddSingleton<TaiXiuClassicJackpotHistoryCommand>()
            .AddSingleton<TaiXiuBetCommand>()
            .AddSingleton<TaiXiuClassicCommands>();
    }
}
