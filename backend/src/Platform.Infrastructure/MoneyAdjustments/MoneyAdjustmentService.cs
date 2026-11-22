using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>
/// THE MONEY ADJUSTMENTS in the worker (V475, V476; docs/THIET-KE-NAP-RUT.md §2, §4) — the admin's orders and the players' requests once
/// decided: every <see cref="Period"/>, the orders to carry out, oldest first, each by <see cref="MoneyAdjustmentStore.CarryOutAsync"/> —
/// done, given back, refused or stuck, the order says so; an
/// outcome nobody could tell leaves it waiting for the next pass, sent again under the same key (CLAUDE.md rule 10). The admin's
/// page asks the order again until it is answered, so a pass is short: one second, a few orders.
/// </summary>
public sealed partial class MoneyAdjustmentService(MoneyAdjustmentStore store, ILogger<MoneyAdjustmentService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>Orders a pass takes at the most: an admin's clicks are few; more wait for the next pass.</summary>
    public const int MostPerPass = 20;

    /// <summary>One pass: how many orders it answered for good (done, given back, refused, stuck).</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var answered = 0;
        foreach (var order in await store.ReadToCarryOutAsync(MostPerPass, cancellationToken).ConfigureAwait(false))
        {
            MoneyAdjustmentOutcome outcome;
            try
            {
                outcome = await store.CarryOutAsync(order, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Not known to have moved, nor known not to have: the order waits, the same key at the next pass.
                Log.NotKnown(logger, ex, order.Id);
                continue;
            }

            if (outcome is MoneyAdjustmentOutcome.Done or MoneyAdjustmentOutcome.Returned or MoneyAdjustmentOutcome.Refused or MoneyAdjustmentOutcome.Stuck)
            {
                answered++;
            }
        }

        return answered;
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
                    // The orders wait for the next pass: said every time.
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Money adjustment {OrderId}: the attempt stopped without a known outcome; the same key at the next pass")]
        public static partial void NotKnown(ILogger logger, Exception exception, long orderId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Money adjustments: the pass failed; the next in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class MoneyAdjustmentServiceCollectionExtensions
{
    /// <summary>
    /// The worker's carrying out of the admin's money adjustments (<see cref="MoneyAdjustmentService"/>, V475). Requires
    /// <c>AddPlatformDatabase</c> and <see cref="LedgerServiceCollectionExtensions.AddPlatformLedger"/>.
    /// </summary>
    public static IServiceCollection AddMoneyAdjustments(this IServiceCollection services)
    {
        services.AddSingleton<MoneyAdjustmentStore>();
        services.AddHostedService<MoneyAdjustmentService>();
        return services;
    }
}
