using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The mails of finished deposit and withdrawal requests (News &amp; Mail lane, Phase 3; V484) in the worker: every <see cref="Period"/>
/// it mails each player request that ended since the last pass (<see cref="LobbyMoneyMailStore"/>) — exactly once by its marker. No switch:
/// the result of a player's own request is owed, as the Nạp/Rút lane's mail of a deposit done is.
/// </summary>
public sealed partial class LobbyMoneyMailService(LobbyMoneyMailStore store, TimeProvider time, ILogger<LobbyMoneyMailService> logger) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    /// <summary>One pass: how many mails it sent.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var sent = 0;
        foreach (var request in await store.ReadDueAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await store.SendAsync(request, cancellationToken).ConfigureAwait(false))
            {
                sent++;
                Log.Mailed(logger, request.Id, request.PlayerId, request.Status);
            }
        }

        return sent;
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
                    // A mail not sent is sent at a later pass (its marker is written only with it): nothing is lost by waiting.
                    Log.PassFailed(logger, ex, Period);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Money mail: request {RequestId} of player {PlayerId} (status {Status}) mailed")]
        public static partial void Mailed(ILogger logger, long requestId, long playerId, short status);

        [LoggerMessage(Level = LogLevel.Error, Message = "Money mail: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class LobbyMoneyMailServiceCollectionExtensions
{
    /// <summary>
    /// The worker's mails of finished deposit and withdrawal requests (<see cref="LobbyMoneyMailService"/>, V484). Requires
    /// <c>AddPlatformDefaults</c> (NpgsqlDataSource, TimeProvider).
    /// </summary>
    public static IServiceCollection AddLobbyMoneyMail(this IServiceCollection services)
    {
        services.AddSingleton<LobbyMoneyMailStore>();
        services.AddHostedService<LobbyMoneyMailService>();
        return services;
    }
}
