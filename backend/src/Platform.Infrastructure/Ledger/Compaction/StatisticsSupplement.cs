using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>A rolled-up day whose table-stack rounds were added to its statistics: the rows added (null: another had just added them).</summary>
public sealed record SupplementedDay(DateOnly Day, int? Rows);

/// <summary>
/// The card tables' TABLE-STACK rounds in the statistics (V505, docs/THIET-KE-P7B-BAN-BAI.md): report.roll_up_day counts the hold
/// model's rounds and every other game's; report.supplement_day adds a rolled-up day's table-stack rounds and marks the day
/// (report.rollup_supplement). This release rolls up a day and supplements it in ONE transaction (<see cref="LedgerCompactor"/>);
/// <see cref="RunAsync"/> supplements every rolled-up day still without its mark — oldest first, one day a transaction — those the
/// release before this one rolled up included, up to the deploy that replaced it. It runs when the worker starts, before the
/// reconciliation's first run (<see cref="StatisticsSupplementAtStart"/>), and at the start of every compaction run, before its
/// reconciliation: a day left without its mark stops a run (RolledUpDayHasItsTableStacks), so the run heals it first.
/// </summary>
public static partial class StatisticsSupplement
{
    /// <summary>A day's supplement groups one day of table-stack seats; the compactor's limit for one of its statements.</summary>
    private const int CommandTimeoutSeconds = 120;

    private const string SupplementDaySql = "SELECT report.supplement_day($1, $2)";

    /// <summary>The rolled-up days without their supplement, oldest first.</summary>
    internal const string MissingDaysSql = """
        SELECT d.business_day
          FROM report.rollup_day AS d
         WHERE NOT EXISTS (SELECT 1 FROM report.rollup_supplement AS s WHERE s.business_day = d.business_day)
         ORDER BY d.business_day
        """;

    /// <summary>
    /// Supplements every rolled-up day without its mark, oldest first, each in a transaction of its own; the first that fails stops
    /// the rest (they stay without their mark, and the reconciliation names them). What was supplemented, in order.
    /// </summary>
    /// <param name="by">Who asks: written with each day's mark.</param>
    /// <exception cref="NpgsqlException">The database could not be asked, or refused a day; the days before it stay supplemented.</exception>
    public static async Task<IReadOnlyList<SupplementedDay>> RunAsync(
        NpgsqlDataSource dataSource, string by, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        ArgumentNullException.ThrowIfNull(logger);

        var days = await MissingDaysAsync(dataSource, cancellationToken).ConfigureAwait(false);
        var done = new List<SupplementedDay>(days.Count);
        foreach (var day in days)
        {
            await using var command = dataSource.CreateCommand(SupplementDaySql);
            var rows = await SupplementAsync(command, day, by, cancellationToken).ConfigureAwait(false);
            done.Add(new SupplementedDay(day, rows));
            if (rows is { } added)
            {
                Log.Supplemented(logger, day, added);
            }
            else
            {
                Log.SupplementedBefore(logger, day);
            }
        }

        return done;
    }

    /// <summary>The rolled-up days without their supplement, oldest first: what <see cref="RunAsync"/> would supplement.</summary>
    public static async Task<IReadOnlyList<DateOnly>> MissingDaysAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        var days = new List<DateOnly>();
        await using var command = dataSource.CreateCommand(MissingDaysSql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            days.Add(reader.GetFieldValue<DateOnly>(0));
        }

        return days;
    }

    /// <summary>
    /// report.supplement_day in the caller's transaction: the compactor rolls up a day and supplements it in one. The rows it added,
    /// null when the day had its mark already.
    /// </summary>
    internal static async Task<int?> SupplementAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly day, string by, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(SupplementDaySql, connection, transaction);
        return await SupplementAsync(command, day, by, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int?> SupplementAsync(NpgsqlCommand command, DateOnly day, string by, CancellationToken cancellationToken)
    {
        command.CommandTimeout = CommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int rows ? rows : null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Statistics: day {Day:yyyy-MM-dd}'s table-stack rounds added to its statistics: {Rows} rows")]
        public static partial void Supplemented(ILogger logger, DateOnly day, int rows);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Statistics: day {Day:yyyy-MM-dd}'s table-stack rounds were in its statistics already: another had just added them")]
        public static partial void SupplementedBefore(ILogger logger, DateOnly day);
    }
}
