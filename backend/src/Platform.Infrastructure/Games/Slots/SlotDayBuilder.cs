using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>
/// The slot games' daily summary (docs/THIET-KE-ADMIN-SLOT.md §6, V472): at start and hourly, every business day of the raw window — the
/// <see cref="RawDays"/> days before today, over by <see cref="Grace"/> — is built again (report.build_slot_day) when it has no build yet,
/// or something of it moved after its build: a cc30 session of the day stepped (an open session's pay grows), a gamble ended. Older days
/// were reached by the compaction (cut-off: the start of the business day 30 days back, docs/THIET-KE-P7B.md) and the builder never
/// writes them again. Each day is one transaction of its own; one that fails is said in the log and tried at the next tick. ONE process
/// runs it: the worker. Nothing reads the summary to decide anything; the reconciliation holds it to the raw rows (SlotDayMatchesItsRawRows).
/// </summary>
public sealed partial class SlotDayBuilder(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time, ILogger<SlotDayBuilder> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>The days before today the builder looks at: none of them can be reached by a compaction run of today or tomorrow.</summary>
    public const int RawDays = 29;

    /// <summary>A day is built once it is over by this much: the roll-up's grace for the transactions still in flight (V472 refuses less).</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(15);

    private const string By = "worker:slot-day";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var (due, built) = await BuildDueAsync(stoppingToken).ConfigureAwait(false);
                Log.Built(logger, due, built);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A report only: said, and tried again at the next tick.
                Log.Failed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>Builds the days that are due: how many were due, and how many were written (a day the compaction reached is skipped).</summary>
    public async Task<(int Due, int Built)> BuildDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = calendar.BusinessDayOf(now);
        var days = Enumerable.Range(1, RawDays)
            .Select(back => today.AddDays(-back))
            .Where(day => calendar.StartOf(day.AddDays(1)) + Grace <= now)
            .ToArray();
        var since = days.Select(day => calendar.StartOf(day).ToUniversalTime()).ToArray();
        var until = days.Select(day => calendar.StartOf(day.AddDays(1)).ToUniversalTime()).ToArray();

        var due = new List<int>();
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var command = new NpgsqlCommand(
            """
            SELECT d.n
              FROM unnest($1::date[], $2::timestamptz[], $3::timestamptz[]) WITH ORDINALITY AS d(day, since, until, n)
              LEFT JOIN report.slot_day_build AS b ON b.business_day = d.day
             WHERE b.business_day IS NULL
                OR EXISTS (SELECT 1 FROM game.cc30_slot_session AS s WHERE s.business_day = d.day AND s.stepped_at >= b.built_at)
                OR EXISTS (SELECT 1 FROM game.slot_gamble AS g
                            WHERE g.ended_at >= d.since AND g.ended_at < d.until AND g.ended_at >= b.built_at)
             ORDER BY d.day
            """,
            connection))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = since });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = until });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                due.Add((int)reader.GetInt64(0) - 1);
            }
        }

        var built = 0;
        foreach (var i in due)
        {
            if (await BuildAsync(days[i], since[i], until[i], cancellationToken).ConfigureAwait(false) is not null)
            {
                built++;
            }
        }

        return (due.Count, built);
    }

    /// <summary>One day built again (V472): the rows written, or null when the compaction reached it.</summary>
    public async Task<int?> BuildAsync(DateOnly day, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT report.build_slot_day($1, $2, $3, $4)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = until.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = By });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int rows ? rows : null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Slot daily summary: {Due} days due, {Built} built")]
        public static partial void Built(ILogger logger, int due, int built);

        [LoggerMessage(Level = LogLevel.Error, Message = "Slot daily summary failed; retrying at the next tick")]
        public static partial void Failed(ILogger logger, Exception exception);
    }
}

public static class SlotDayBuilderServiceCollectionExtensions
{
    /// <summary>Registers the hourly <see cref="SlotDayBuilder"/>. ONE process runs it: the worker.</summary>
    public static IServiceCollection AddSlotDayBuilder(this IServiceCollection services)
    {
        services.AddHostedService<SlotDayBuilder>();
        return services;
    }
}
