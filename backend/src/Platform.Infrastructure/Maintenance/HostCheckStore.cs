using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Maintenance;

/// <summary>A night's host report as report.host_check keeps it: its id, the database's instant and the database's size (V512).</summary>
public sealed record HostCheck(long Id, DateTimeOffset CheckedAt, long DbBytes);

/// <summary>
/// Writes what the nightly maintenance saw (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14) — as the runtime role, through
/// report.record_host_check, the one thing the role may do with report.host_check (V512): the function stamps the row with the
/// database's clock and size.
/// </summary>
public sealed class HostCheckStore(NpgsqlDataSource dataSource)
{
    public async Task<HostCheck> RecordAsync(HostReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.id, r.checked_at, r.db_bytes
              FROM report.record_host_check(
                       p_dry_run => $1, p_disk_bytes => $2, p_disk_used_bytes => $3, p_disk_free_bytes => $4, p_images_bytes => $5,
                       p_containers_bytes => $6, p_volumes_bytes => $7, p_build_cache_bytes => $8, p_build_cache_reclaimable_bytes => $9,
                       p_removed => $10, p_unmeasured => $11, p_revision => $12) AS r
            """);
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = report.DryRun });
        Add(command, report.Disk?.Bytes);
        Add(command, report.Disk?.UsedBytes);
        Add(command, report.Disk?.FreeBytes);
        Add(command, report.Docker?.ImagesBytes);
        Add(command, report.Docker?.ContainersBytes);
        Add(command, report.Docker?.VolumesBytes);
        Add(command, report.Docker?.BuildCacheBytes);
        Add(command, report.Docker?.BuildCacheReclaimableBytes);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. report.Removed], NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. report.Unmeasured], NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)report.Revision ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("report.record_host_check wrote no row and said so with no error");
        }

        return new HostCheck(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2));
    }

    private static void Add(NpgsqlCommand command, long? bytes) =>
        command.Parameters.Add(new NpgsqlParameter { Value = bytes is { } value ? value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
}
