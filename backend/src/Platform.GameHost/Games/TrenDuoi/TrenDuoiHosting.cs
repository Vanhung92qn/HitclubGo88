using Games.TrenDuoi;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.TrenDuoi.Bots;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>
/// Trên Dưới on a game host: its store, the commands the zone table declares, the narrator and the sweep; its bots (§16), driven
/// by the one host of a database that holds their lock.
/// </summary>
internal static class TrenDuoiHosting
{
    /// <summary>The bots' lock source: the platform's connection string with no pool, so closing the lock's connection ends its session.</summary>
    private const string BotLockSource = "trenduoi-bots-lock";

    public static IServiceCollection AddTrenDuoi(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(new TrenDuoiOptions());
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.TryAddSingleton(new TrenDuoiTimings());
        // The levers only while public sign-up is closed: the key the api closes it with (a missing key means open).
        services.TryAddSingleton<ITrenDuoiCardLever>(provider => new TrenDuoiCardLever(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<IRandomSource>(),
            IdentityOptions.RegistrationClosed(configuration),
            provider.GetRequiredService<ILogger<TrenDuoiCardLever>>()));
        services.TryAddSingleton<TrenDuoiSessionStore>();
        return services
            .AddSingleton<TrenDuoiNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TrenDuoiNarrator>())
            .AddHostedService<TrenDuoiSweeper>()
            .AddSingleton<TrenDuoiCommands>()
            .AddKeyedSingleton(BotLockSource, (provider, _) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(
                DatabaseServiceCollectionExtensions.WithPlatformDefaults(
                    configuration.GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
                    ?? throw new InvalidOperationException($"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.")))
            {
                Pooling = false,
                CommandTimeout = 5,
                ApplicationName = BotLockSource,
            }.ConnectionString))
            .AddSingleton(provider => new TrenDuoiBotDriver(
                provider.GetRequiredService<TrenDuoiSessionStore>(),
                new CardBotReserveStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()),
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredKeyedService<NpgsqlDataSource>(BotLockSource),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                configuration,
                provider.GetRequiredService<ILogger<TrenDuoiBotDriver>>()))
            .AddHostedService(provider => provider.GetRequiredService<TrenDuoiBotDriver>());
    }
}
