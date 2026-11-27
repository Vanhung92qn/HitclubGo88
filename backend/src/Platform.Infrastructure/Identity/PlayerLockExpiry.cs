using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// THE LOCKS PAST THEIR TIME in the worker (V541; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.1, the owner's Q1): every <see cref="Period"/>,
/// <c>identity.lift_expired_locks()</c> lifts the locks whose until has come, as the machine, and makes each of their players active
/// again when no lock is in force (a closed account never). The player's status stays the one truth every login reads; a worker that
/// does not run leaves the lock in force longer, never shorter (CLAUDE.md rule 16). A player unlocked this way signs in again: its
/// logins ended at the lock.
/// </summary>
public sealed partial class PlayerLockExpiry(NpgsqlDataSource dataSource, ILogger<PlayerLockExpiry> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

    /// <summary>One pass: how many players came back.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var lift = new NpgsqlCommand("SELECT identity.lift_expired_locks()", connection);
        var active = await lift.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int count ? count : 0;
        if (active > 0)
        {
            Log.Lifted(logger, active);
        }

        return active;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        try
        {
            do
            {
                try
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // The locks stay until the next pass: said every time.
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Locks past their time lifted: {Players} player(s) active again")]
        public static partial void Lifted(ILogger logger, int players);

        [LoggerMessage(Level = LogLevel.Error, Message = "Locks past their time: the pass failed; the next in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class PlayerLockExpiryServiceCollectionExtensions
{
    /// <summary>The worker's lifting of the locks past their time (<see cref="PlayerLockExpiry"/>, V541). Requires <c>AddPlatformDatabase</c>.</summary>
    public static IServiceCollection AddPlayerLockExpiry(this IServiceCollection services)
    {
        services.AddSingleton<PlayerLockExpiry>();
        services.AddHostedService(provider => provider.GetRequiredService<PlayerLockExpiry>());
        return services;
    }
}
