using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger.Compaction;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// How the worker rolled a business day up before V505 — LedgerCompactor.RollUpAsync as sent at 6e3663d7, its statement and
/// its parameters word for word: alone, in a transaction of its own, nothing added after it. The worker of the release before
/// V505 keeps doing exactly this on the migrated database until the deploy recreates it: a day without its table-stack rounds,
/// which StatisticsSupplement must still complete.
/// </summary>
internal static class RollUpBeforeV505
{
    public const string Statement = "SELECT report.roll_up_day($1, $2, $3, $4)";

    private const int BatchCommandTimeoutSeconds = 120;

    public static async Task<int> RollUpAsync(NpgsqlDataSource dataSource, RolledUpDay day, string by, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(Statement);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day.Day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day.From });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day.Until });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
        // NULL: rolled up already, with these bounds (a run that died after it): nothing written now.
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int rows ? rows : 0;
    }
}
