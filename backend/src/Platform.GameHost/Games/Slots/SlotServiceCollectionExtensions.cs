using Games.Slots;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Slots.Bots;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// The mini slots on a game host (docs/THIET-KE-MINI-SLOT.md §7): no round driver and no lease, a spin is the whole of a round.
/// Their bots (§12) are driven by the one host of a database that holds their lock.
/// </summary>
internal static class SlotServiceCollectionExtensions
{
    /// <summary>The bots' lock source: the platform's connection string with no pool, so closing the lock's connection ends its session.</summary>
    private const string BotLockSource = "slot-bots-lock";

    public static IServiceCollection AddMiniSlots(this IServiceCollection services) =>
        services
            .AddKeyedSingleton(BotLockSource, (provider, _) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(
                DatabaseServiceCollectionExtensions.WithPlatformDefaults(
                    provider.GetRequiredService<IConfiguration>().GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
                    ?? throw new InvalidOperationException($"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.")))
            {
                Pooling = false,
                CommandTimeout = 5,
                ApplicationName = BotLockSource,
            }.ConnectionString))
            .AddSingleton(provider => new SlotSpinStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>()))
            .AddSingleton(provider => new SlotGambleStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>()))
            .AddHostedService<SlotGambleSweeper>()
            .AddSingleton(provider => new SlotPoolReader(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton<SlotBoard>()
            .AddHostedService<SlotJackpotPump>()
            .AddSingleton<SlotSpinCommand>()
            .AddSingleton<SlotSubscribeCommand>()
            .AddSingleton<SlotLobbySubscribeCommand>()
            .AddSingleton<SlotTrialSessions>()
            .AddSingleton<SlotTrialCommand>()
            .AddSingleton<SlotGambleCommand>()
            .AddSingleton<SlotGambleStopCommand>()
            .AddSingleton<SlotCommands>()
            .AddSingleton(provider => new SlotBotDriver(
                provider.GetRequiredService<SlotSpinStore>(),
                new CardBotReserveStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()),
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredKeyedService<NpgsqlDataSource>(BotLockSource),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<ILogger<SlotBotDriver>>(),
                fund: provider.GetService<BotFund>() ?? new BotFund(provider.GetRequiredService<PostgresLedger>(), provider.GetRequiredService<ILogger<BotFund>>())))
            .AddHostedService(provider => provider.GetRequiredService<SlotBotDriver>());
}
