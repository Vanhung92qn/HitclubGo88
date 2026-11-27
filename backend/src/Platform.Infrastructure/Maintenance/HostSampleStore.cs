using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// Writes a sample of the machine (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15) — as the runtime role, through report.record_host_sample, the one
/// thing the role may do with report.host_sample (V515). The instant is the key: the same sample twice is one row, the second told it was
/// there already. No transaction of money is touched: one statement, its own.
/// </summary>
public sealed class HostSampleStore(NpgsqlDataSource dataSource)
{
    /// <summary>True when the sample is new, false when one of its instant was written before.</summary>
    /// <exception cref="PostgresException">Refused — an instant out of the last seven days (22023) or what the table's CHECKs refuse (23514):
    /// nothing written.</exception>
    public async Task<bool> RecordAsync(HostSample sample, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sample);
        await using var command = dataSource.CreateCommand(
            """
            SELECT report.record_host_sample(
                       p_taken_at => $1, p_window_ms => $2, p_cores => $3, p_cpu_milli => $4, p_memory_bytes => $5,
                       p_memory_available_bytes => $6, p_swap_bytes => $7, p_swap_free_bytes => $8, p_load1_hundredths => $9,
                       p_load5_hundredths => $10, p_load15_hundredths => $11, p_uptime_seconds => $12, p_processes => $13,
                       p_zombies => $14, p_net_interface => $15, p_net_rx_bytes_per_second => $16, p_net_tx_bytes_per_second => $17,
                       p_disk_read_bytes_per_second => $18, p_disk_write_bytes_per_second => $19, p_containers => $20, p_top => $21)
            """);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = sample.TakenAt.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.WindowMs });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = sample.Cores });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.CpuMilli });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sample.MemoryBytes });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sample.MemoryAvailableBytes });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sample.SwapBytes });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sample.SwapFreeBytes });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.Load1Hundredths });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.Load5Hundredths });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.Load15Hundredths });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sample.UptimeSeconds });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.Processes });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = sample.Zombies });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)sample.Network?.Interface ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        AddBigint(command, sample.Network?.RxBytesPerSecond);
        AddBigint(command, sample.Network?.TxBytesPerSecond);
        AddBigint(command, sample.DiskIo?.ReadBytesPerSecond);
        AddBigint(command, sample.DiskIo?.WriteBytesPerSecond);
        command.Parameters.Add(new NpgsqlParameter
        {
            Value = sample.Containers is null ? DBNull.Value : ContainersJson(sample.Containers),
            NpgsqlDbType = NpgsqlDbType.Jsonb,
        });
        command.Parameters.Add(new NpgsqlParameter { Value = TopJson(sample.Top), NpgsqlDbType = NpgsqlDbType.Jsonb });

        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                      ?? throw new InvalidOperationException("report.record_host_sample said nothing and no error"));
    }

    /// <summary>The containers as report.host_sample keeps them: the script's own words.</summary>
    public static string ContainersJson(IReadOnlyList<HostSampleContainer> containers)
    {
        ArgumentNullException.ThrowIfNull(containers);
        var list = new JsonArray();
        foreach (var c in containers)
        {
            list.Add(new JsonObject { ["name"] = c.Name, ["state"] = c.State, ["cpu_milli"] = c.CpuMilli, ["memory_bytes"] = c.MemoryBytes });
        }

        return list.ToJsonString();
    }

    /// <summary>The busiest processes as report.host_sample keeps them: the script's own words.</summary>
    public static string TopJson(IReadOnlyList<HostSampleProcess> top)
    {
        ArgumentNullException.ThrowIfNull(top);
        var list = new JsonArray();
        foreach (var p in top)
        {
            list.Add(new JsonObject
            {
                ["name"] = p.Name, ["container"] = p.Container, ["count"] = p.Count, ["cpu_milli"] = p.CpuMilli, ["memory_bytes"] = p.MemoryBytes,
            });
        }

        return list.ToJsonString();
    }

    private static void AddBigint(NpgsqlCommand command, long? value) =>
        command.Parameters.Add(new NpgsqlParameter { Value = value is { } v ? v : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
}
