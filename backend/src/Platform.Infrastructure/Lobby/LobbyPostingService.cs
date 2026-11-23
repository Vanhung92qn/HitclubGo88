using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// Carries out the admin's news/mail posting orders (V480) in the worker: every <see cref="Period"/>, the orders to carry out,
/// oldest first, each one unit (a publish/retract fully, or one batch of a mail send; a mail send with more recipients is continued
/// at the next pass). The admin page asks the order until it is answered, so a pass is short.
/// </summary>
public sealed partial class LobbyPostingService(LobbyPostingStore store, ILogger<LobbyPostingService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>Orders a pass carries a unit of at the most.</summary>
    public const int MostPerPass = 20;

    /// <summary>One pass: how many orders it finished for good.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var finished = 0;
        foreach (var order in await store.ReadToCarryOutAsync(MostPerPass, cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (await store.CarryOutAsync(order, cancellationToken).ConfigureAwait(false) == LobbyPostResult.Finished)
                {
                    finished++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // The order stays to carry out and is tried again next pass (usually a transient database fault). Count the attempt so
                // a deterministic error does not retry forever at the head of the queue (V481, 2e): past the limit it is refused.
                Log.OrderFailed(logger, ex, order.Id);
                try
                {
                    if (await store.RecordFailureAsync(
                            order.Id, $"Đơn gặp lỗi {LobbyPostingStore.MostAttempts} lần liên tiếp nên đã dừng. Hãy soạn lại nếu cần.", cancellationToken).ConfigureAwait(false))
                    {
                        Log.OrderRefused(logger, order.Id);
                    }
                }
                catch (Exception counting) when (counting is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // The counter could not be written (the same fault): the attempt is counted at a later pass.
                }
            }
        }

        return finished;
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lobby post order {OrderId}: the attempt failed; the order waits for the next pass")]
        public static partial void OrderFailed(ILogger logger, Exception exception, long orderId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lobby post order {OrderId}: refused after too many failed attempts; it will not retry")]
        public static partial void OrderRefused(ILogger logger, long orderId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lobby posting: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

/// <summary>
/// Fires the admin's news schedules (V480) in the worker: every <see cref="Period"/>, every active schedule whose most recent due
/// slot (Asia/Ho_Chi_Minh) has not been handled is published — or recorded skipped when missed past its grace. A deploy or restart
/// loses nothing: the fire markers say what each slot already came to.
/// </summary>
public sealed partial class LobbyNewsScheduleService(LobbyPostingStore store, ILogger<LobbyNewsScheduleService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

    /// <summary>One pass: how many schedules it published or skipped.</summary>
    public Task<int> PassAsync(CancellationToken cancellationToken) => store.FireDueSchedulesAsync(time.GetUtcNow(), cancellationToken);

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
        [LoggerMessage(Level = LogLevel.Error, Message = "News schedules: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class LobbyPostingServiceCollectionExtensions
{
    /// <summary>
    /// The worker's carrying out of the admin's news/mail posting orders and news schedules (V480). The store carries them out through
    /// <see cref="LobbyNews"/>/<see cref="LobbyMailbox"/>'s static transaction overloads, so no lobby service need be registered.
    /// Requires <c>AddPlatformDefaults</c> (NpgsqlDataSource, BusinessCalendar, TimeProvider).
    /// </summary>
    public static IServiceCollection AddLobbyPosting(this IServiceCollection services)
    {
        services.AddSingleton<LobbyPostingStore>();
        services.AddHostedService<LobbyPostingService>();
        services.AddHostedService<LobbyNewsScheduleService>();
        return services;
    }
}
