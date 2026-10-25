using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Outbox;

/// <summary>
/// Deletes DELIVERED outbox messages older than a retention, in bounded batches, through <c>outbox.prune_delivered</c>
/// (V015_outbox_prune.sql) — the only way the runtime role can delete one, and one that cannot reach a message not yet
/// delivered, nor one delivered less than an hour ago. Nothing reads a delivered message: the relay claims pending ones,
/// the monitor and the reconciliation count pending ones.
/// </summary>
public sealed class OutboxPruner(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Deletes every delivered message older than <paramref name="retention"/>, <paramref name="batch"/> at a time (each
    /// call its own short transaction), until a call deletes fewer; returns how many it deleted.
    /// </summary>
    public async Task<long> PruneAsync(TimeSpan retention, int batch, CancellationToken cancellationToken)
    {
        var total = 0L;
        while (true)
        {
            await using var command = dataSource.CreateCommand("SELECT outbox.prune_delivered($1, $2)");
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = retention });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = batch });
            var deleted = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            total += deleted;
            if (deleted < batch)
            {
                return total;
            }
        }
    }
}

/// <summary>When and how the worker prunes the outbox (section <c>OutboxPrune</c>).</summary>
public sealed class OutboxPruneOptions
{
    public const string SectionName = "OutboxPrune";

    /// <summary>A delivered message older than this goes (the database refuses less than an hour).</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How often the worker prunes.</summary>
    public TimeSpan Every { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Rows a call deletes at the most: one short transaction each (the database refuses more than 10,000).</summary>
    public int BatchSize { get; set; } = 5_000;

    public void Validate()
    {
        if (Retention < TimeSpan.FromHours(1) || Every <= TimeSpan.Zero || BatchSize is < 1 or > 10_000)
        {
            throw new InvalidOperationException(
                $"{SectionName}: Retention one hour at the least ({Retention}), Every above zero ({Every}), BatchSize 1 to 10000 ({BatchSize}).");
        }
    }
}

/// <summary>The worker's timer: every <see cref="OutboxPruneOptions.Every"/>, the delivered messages past the retention go.</summary>
public sealed partial class OutboxPruneService(
    OutboxPruner pruner,
    IOptions<OutboxPruneOptions> options,
    TimeProvider time,
    ILogger<OutboxPruneService> logger) : BackgroundService
{
    private readonly OutboxPruneOptions _options = Validated(options);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.Every, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var deleted = await pruner.PruneAsync(_options.Retention, _options.BatchSize, stoppingToken).ConfigureAwait(false);
                Log.Pruned(logger, deleted, _options.Retention);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // The next tick tries again: a message kept a while longer harms nothing.
                Log.Failed(logger, ex, _options.Every);
            }
        }
    }

    private static OutboxPruneOptions Validated(IOptions<OutboxPruneOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Outbox pruned: {Deleted} delivered message(s) older than {Retention} deleted")]
        public static partial void Pruned(ILogger logger, long deleted, TimeSpan retention);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox pruning failed; tried again in {Every}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan every);
    }
}
