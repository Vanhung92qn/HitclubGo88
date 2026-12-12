using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// The worker's driver of the maintenance schedule (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): a pass of
/// <see cref="MaintenanceWindowStore"/> every <see cref="Period"/>. A pass that fails is said and made again at the next tick: a game stays
/// closed longer, never opens early, and the sign-in refuses through a window of the site on its own.
/// </summary>
public sealed partial class MaintenanceWindowService(MaintenanceWindowStore store, ILogger<MaintenanceWindowService> logger, TimeProvider time)
    : BackgroundService
{
    /// <summary>How often the schedule is read: a game closes and a login ends within this of its time.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        try
        {
            do
            {
                try
                {
                    var pass = await store.PassAsync(stoppingToken).ConfigureAwait(false);
                    if (pass.DidAnything)
                    {
                        Log.Passed(logger, pass.Closed, pass.FoundClosed, pass.Reopened, pass.LeftAlone, pass.SiteBegun, pass.SiteEnded, pass.Missed, pass.Revoked);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.Failed(logger, ex, Period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Maintenance schedule: {Closed} game(s) closed, {FoundClosed} found closed, {Reopened} reopened, "
            + "{LeftAlone} left as they are; site windows {SiteBegun} begun, {SiteEnded} ended; {Missed} missed; {Revoked} login(s) revoked")]
        public static partial void Passed(
            ILogger logger, int closed, int foundClosed, int reopened, int leftAlone, int siteBegun, int siteEnded, int missed, int revoked);

        [LoggerMessage(Level = LogLevel.Error, Message = "Maintenance schedule: the pass failed; the next in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class MaintenanceWindowServiceCollectionExtensions
{
    /// <summary>The worker's maintenance schedule (<see cref="MaintenanceWindowService"/>, V561). Requires <c>AddPlatformDatabase</c> and the cluster bus.</summary>
    public static IServiceCollection AddMaintenanceWindows(this IServiceCollection services)
    {
        services.AddSingleton<MaintenanceWindowStore>();
        services.AddSingleton<MaintenanceWindowService>();
        services.AddHostedService(provider => provider.GetRequiredService<MaintenanceWindowService>());
        return services;
    }
}
