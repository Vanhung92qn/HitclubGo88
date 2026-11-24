using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Identity;

/// <summary>The players' Telegram bot and the phone verification (docs/THIET-KE-XAC-MINH-SDT.md).</summary>
public static class TelegramServiceCollectionExtensions
{
    /// <summary>The poller's lock source: the platform's connection string with no pool, so closing the lock's connection ends its session.</summary>
    private const string LockSource = "telegram-bot-lock";

    /// <summary>
    /// What the Api and the worker share: the key's options, the sealer, the bot's row, the phone store, and the Bot API client — a named
    /// HttpClient with NO logger (the token is in the URL's path; HttpClient's own lines print URLs). Requires AddPlatformDatabase and a
    /// <see cref="TimeProvider"/>. A missing or unusable key is not an error: the feature is closed.
    /// </summary>
    public static IServiceCollection AddPhoneVerification(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = TelegramOptions.FromConfiguration(configuration);
        services.AddSingleton(options);
        services.AddSingleton<TelegramTokenSealer>();
        services.AddSingleton<TelegramBotStore>();
        services.AddSingleton<PhoneStore>();
        services
            .AddHttpClient(TelegramBotApi.ClientName, client =>
            {
                client.BaseAddress = options.ApiBase;
                client.Timeout = Timeout.InfiniteTimeSpan; // each call has its own limit (TelegramBotApi)
            })
            .RemoveAllLoggers();
        services.AddSingleton<TelegramBotApi>();
        services.AddSingleton<TelegramBotGate>();
        return services;
    }

    /// <summary>The players' bot itself, polling (one host runs it: the worker). Requires <see cref="AddPhoneVerification"/>.</summary>
    public static IServiceCollection AddTelegramPlayerBot(this IServiceCollection services, TelegramPollTimings? timings = null) =>
        services
            .AddKeyedSingleton(LockSource, (provider, _) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(
                DatabaseServiceCollectionExtensions.WithPlatformDefaults(
                    provider.GetRequiredService<IConfiguration>().GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
                    ?? throw new InvalidOperationException($"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.")))
            {
                Pooling = false,
                CommandTimeout = 5,
                ApplicationName = LockSource,
            }.ConnectionString))
            .AddSingleton(provider => new TelegramPlayerBot(
                provider.GetRequiredService<PhoneStore>(),
                provider.GetRequiredService<TelegramBotApi>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<TelegramPlayerBot>>(),
                DomainOf(provider.GetRequiredService<IConfiguration>())))
            .AddHostedService(provider => new TelegramPlayerBotService(
                provider.GetRequiredService<TelegramBotStore>(),
                provider.GetRequiredService<TelegramTokenSealer>(),
                provider.GetRequiredService<TelegramBotApi>(),
                provider.GetRequiredService<TelegramPlayerBot>().HandleAsync,
                provider.GetRequiredService<PhoneStore>(),
                provider.GetRequiredKeyedService<NpgsqlDataSource>(LockSource),
                provider.GetRequiredService<TelegramOptions>(),
                timings ?? TelegramPollTimings.Production,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<TelegramPlayerBotService>>()));

    /// <summary>The site's host for the bot's welcome, when the public origin is configured (it is, on every deployed host).</summary>
    private static string? DomainOf(IConfiguration configuration) =>
        configuration[PublicOrigin.ConfigurationKey] is { Length: > 0 } origin ? PublicOrigin.Parse(origin).Host : null;
}
