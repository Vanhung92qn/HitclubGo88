using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Retention;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// THE ORDERS OF THE PAGE "Tác vụ nền" in the worker (V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20): every <see cref="Period"/>, the orders
/// waiting longer than <see cref="BackgroundTasks.WaitLimit"/> expired, the ones whose worker went away found lost, those past
/// <see cref="BackgroundTasks.Kept"/> deleted (once an hour) — then, for each task this worker runs nothing of, its oldest waiting order
/// claimed (FOR UPDATE SKIP LOCKED, committed before it runs) and run beside the passes: a compaction of minutes never holds a retention
/// order back, nor the passes that expire and find the lost. Each run goes through the task's own door — <see cref="LedgerCompactor.RunAsync"/>,
/// <see cref="DataRetention.RunAsync"/> — written as the admin who ordered it ("admin:&lt;name&gt;"), under the task's lock: a run that meets
/// another (the schedule's, another worker's) is refused by it, and the order says so. A shutdown stops a run between two of its batches
/// (each batch whole): the order ends failed.
/// </summary>
public sealed partial class BackgroundOrderService(
    BackgroundTaskStore store,
    LedgerCompactor compactor,
    DataRetention retention,
    TimeProvider time,
    ILogger<BackgroundOrderService> logger) : BackgroundService
{
    /// <summary>How often the orders are looked at: the page asks an order again every few seconds until it ends.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    /// <summary>How often the orders past their keep are deleted.</summary>
    public static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    /// <summary>How long one attempt to end an order may take; it is tried <see cref="FinishTries"/> times, a second apart, then left to be found lost.</summary>
    public static readonly TimeSpan FinishLimit = TimeSpan.FromSeconds(10);

    public const int FinishTries = 3;

    // This worker's name on the orders it claims: its host, and a token of this life (a restarted worker is another one).
    private readonly string _worker = WorkerName();

    // The runs under way here, one a task at the most. Touched by the passes alone (one at a time); the runs only end their task.
    private readonly Dictionary<BackgroundTask, (long Id, Task Run)> _running = [];

    private DateTimeOffset _prunedAt = DateTimeOffset.MinValue;

    /// <summary>
    /// One pass: expire, find the lost, delete the old (once an hour), then start each idle task's oldest waiting order. The runs it started
    /// go on beside it (<see cref="IdleAsync"/> waits for them).
    /// </summary>
    public async Task PassAsync(CancellationToken cancellationToken)
    {
        var expired = await store.ExpireAsync(cancellationToken).ConfigureAwait(false);
        if (expired > 0)
        {
            Log.Expired(logger, expired, BackgroundTasks.WaitLimit);
        }

        var runningHere = _running.Values.Where(r => !r.Run.IsCompleted).Select(r => r.Id).ToArray();
        foreach (var id in await store.MarkLostAsync(runningHere, cancellationToken).ConfigureAwait(false))
        {
            Log.Lost(logger, id);
        }

        var now = time.GetUtcNow();
        if (now - _prunedAt >= PruneEvery)
        {
            var pruned = await store.PruneAsync(cancellationToken).ConfigureAwait(false);
            _prunedAt = now;
            if (pruned > 0)
            {
                Log.Pruned(logger, pruned, BackgroundTasks.Kept);
            }
        }

        foreach (var task in BackgroundTasks.All)
        {
            if (_running.TryGetValue(task, out var under) && !under.Run.IsCompleted)
            {
                continue;
            }

            if (await store.ClaimAsync(task, _worker, cancellationToken).ConfigureAwait(false) is not { } order)
            {
                continue;
            }

            Log.Claimed(logger, order.Id, order.Task, order.Action, order.OrderedByName);
            _running[task] = (order.Id, RunAsync(order, cancellationToken));
        }
    }

    /// <summary>Waits for the runs this worker has under way (at the end of its life; tests).</summary>
    public Task IdleAsync() => Task.WhenAll(_running.Values.Select(r => r.Run));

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
                    // Nothing claimed is lost by it: a claim is committed with its run started, or not at all. Said every time.
                    Log.PassFailed(logger, ex, Period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown: the runs stop between two batches and end their orders, failed.
        }

        await IdleAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Runs a claimed order through its task's door, then ends it — never throws: an order that cannot be ended is left running, and once
    /// its run is over and the task's lock let go, the next pass (here or in another worker) finds it lost.
    /// </summary>
    private async Task RunAsync(BackgroundOrderToRun order, CancellationToken stoppingToken)
    {
        // The pass goes on with the next task at once: the run is not begun inside it.
        await Task.Yield();
        JsonObject? outcome = null;
        string? error = null;
        try
        {
            outcome = order.Task switch
            {
                BackgroundTask.Compaction => BackgroundOutcomes.Of(await compactor.RunAsync(order.By, order.DryRun, stoppingToken).ConfigureAwait(false)),
                BackgroundTask.Retention => BackgroundOutcomes.Of(await retention.RunAsync(order.By, order.DryRun, stoppingToken).ConfigureAwait(false)),
                _ => throw new InvalidOperationException($"No task {(short)order.Task}."),
            };
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The worker is shutting down: the batches committed before stay, whole.
            error = "Stopped: the worker shut down mid-run";
            Log.Stopped(logger, order.Id);
        }
        catch (Exception ex)
        {
            error = BackgroundOutcomes.ErrorOf(ex);
            Log.RunFailed(logger, ex, order.Id, order.Task);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Not the stopping token: a run stopped by a shutdown still says so.
                using var limit = new CancellationTokenSource(FinishLimit, time);
                var verdict = outcome?["verdict"]?.GetValue<string>() ?? "—";
                if (!await store.FinishAsync(order.Id, outcome, error, limit.Token).ConfigureAwait(false))
                {
                    Log.EndedAlready(logger, order.Id);
                }
                else if (outcome is not null)
                {
                    Log.Done(logger, order.Id, verdict);
                }

                return;
            }
            catch (Exception ex)
            {
                // Not known to have ended, nor known not to have: the same update again — it ends an order running or lost, nothing else.
                if (attempt >= FinishTries)
                {
                    Log.NotEnded(logger, ex, order.Id, FinishTries);
                    return;
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), time, CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static string WorkerName()
    {
        var host = Environment.MachineName;
        var name = $"{(host.Length > 60 ? host[..60] : host)}:{Guid.NewGuid():N}";
        return name;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Background order {OrderId}: {Task} {Action} claimed, run as admin:{Admin}")]
        public static partial void Claimed(ILogger logger, long orderId, BackgroundTask task, BackgroundAction action, string admin);

        [LoggerMessage(Level = LogLevel.Information, Message = "Background order {OrderId}: done, its task says {Verdict}")]
        public static partial void Done(ILogger logger, long orderId, string verdict);

        [LoggerMessage(Level = LogLevel.Error, Message = "Background order {OrderId}: the {Task} run failed; the order ends failed")]
        public static partial void RunFailed(ILogger logger, Exception exception, long orderId, BackgroundTask task);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Background order {OrderId}: stopped by the worker's shutdown; the batches before stay, whole")]
        public static partial void Stopped(ILogger logger, long orderId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Background order {OrderId}: it had ended already when its run did (an answer lost on the way)")]
        public static partial void EndedAlready(ILogger logger, long orderId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Background order {OrderId}: could not be ended in {Tries} tries; a pass finds it lost once its task's lock is free")]
        public static partial void NotEnded(ILogger logger, Exception exception, long orderId, int tries);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Background orders: {Count} expired, waiting longer than {Limit}")]
        public static partial void Expired(ILogger logger, int count, TimeSpan limit);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Background order {OrderId}: lost — its worker went away mid-run")]
        public static partial void Lost(ILogger logger, long orderId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Background orders: {Count} older than {Kept} deleted")]
        public static partial void Pruned(ILogger logger, int count, TimeSpan kept);

        [LoggerMessage(Level = LogLevel.Error, Message = "Background orders: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class BackgroundTaskServiceCollectionExtensions
{
    /// <summary>
    /// The worker's carrying out of the page "Tác vụ nền" (<see cref="BackgroundOrderService"/>, V560). Requires <c>AddLedgerCompaction</c>
    /// and <c>AddDataRetention</c> (the tasks, and the store their schedules read the pause from).
    /// </summary>
    public static IServiceCollection AddBackgroundTasks(this IServiceCollection services)
    {
        services.TryAddSingleton<BackgroundTaskStore>();
        services.AddHostedService<BackgroundOrderService>();
        return services;
    }
}
