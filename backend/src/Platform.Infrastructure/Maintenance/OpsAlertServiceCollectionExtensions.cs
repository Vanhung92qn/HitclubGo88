using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Maintenance;

/// <summary>The operations alerts (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17): Telegram and healthchecks.io, from the worker.</summary>
public static class OpsAlertServiceCollectionExtensions
{
    /// <summary>healthchecks.io's origin (<see cref="OpsPings.Origin"/> unless a test points it at its own server).</summary>
    public const string PingBaseKey = "OpsAlerts:PingBase";

    /// <summary>The bot's lock source: the platform's connection string with no pool, so closing the lock's connection ends its session.</summary>
    private const string LockSource = "ops-alert-lock";

    /// <summary>
    /// The operations bot, judging and telling (one worker per database holds its lock). Requires AddPlatformDefaults and
    /// AddPhoneVerification (the key's options and the Bot API client, whose HttpClient has no logger). healthchecks.io's client has no
    /// logger either: the ping URL is a key. Without TELEGRAM_BOT_KEY nothing is opened — no alert, no ping (closed).
    /// </summary>
    public static IServiceCollection AddOpsAlerts(this IServiceCollection services, IConfiguration configuration, OpsAlertTimings? timings = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var pingBase = PingBaseOf(configuration[PingBaseKey]);
        services.TryAddSingleton<OpsSecrets>();
        services.AddSingleton<OpsBotStore>();
        services.AddSingleton<OpsAlertStore>();
        services
            .AddHttpClient(OpsHeartbeat.ClientName, client => client.Timeout = Timeout.InfiniteTimeSpan) // each ping has its own limit
            .RemoveAllLoggers();
        services.AddSingleton(provider => new OpsHeartbeat(provider.GetRequiredService<IHttpClientFactory>(), pingBase));
        services.AddKeyedSingleton(LockSource, (provider, _) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(
            DatabaseServiceCollectionExtensions.WithPlatformDefaults(
                provider.GetRequiredService<IConfiguration>().GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.")))
        {
            Pooling = false,
            CommandTimeout = 5,
            ApplicationName = LockSource,
        }.ConnectionString));
        services.AddHostedService(provider =>
        {
            var dataSource = provider.GetRequiredService<NpgsqlDataSource>();
            return new OpsAlertService(
                provider.GetRequiredService<OpsBotStore>(),
                provider.GetRequiredService<OpsAlertStore>(),
                provider.GetRequiredService<OpsSecrets>(),
                provider.GetRequiredService<TelegramBotApi>(),
                provider.GetRequiredService<OpsHeartbeat>(),
                new MaintenanceAdmin(dataSource),
                new ServerAdmin(dataSource),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredKeyedService<NpgsqlDataSource>(LockSource),
                provider.GetRequiredService<TelegramOptions>(),
                timings ?? OpsAlertTimings.Production,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<OpsAlertService>>());
        });
        return services;
    }

    /// <summary>The origin pings go to: an absolute http(s) URI ending in "/", or <see cref="OpsPings.Origin"/>.</summary>
    internal static Uri PingBaseOf(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return new Uri(OpsPings.Origin);
        }

        var text = configured.EndsWith('/') ? configured : configured + "/";
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? uri
            : throw new InvalidOperationException($"{PingBaseKey} is not an http(s) URL.");
    }
}
