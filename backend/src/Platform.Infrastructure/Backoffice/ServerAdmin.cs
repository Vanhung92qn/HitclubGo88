using System.Data;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Backoffice;

/// <summary>The span a page's charts cover, and the bucket each point stands for.</summary>
public sealed record ServerRange(string Name, TimeSpan Span, TimeSpan Bucket)
{
    public static readonly ServerRange Hour = new("hour", TimeSpan.FromHours(1), TimeSpan.FromMinutes(1));
    public static readonly ServerRange Day = new("day", TimeSpan.FromDays(1), TimeSpan.FromMinutes(5));
    public static readonly ServerRange Week = new("week", TimeSpan.FromDays(7), TimeSpan.FromMinutes(30));

    /// <summary>The range of that name (the page's words), or null.</summary>
    public static ServerRange? Of(string? name) => name switch
    {
        null or "" or "hour" => Hour,
        "day" => Day,
        "week" => Week,
        _ => null,
    };
}

/// <summary>One point of the charts: the average of the samples of its bucket (CPU's most beside it), its instant the bucket's start. A rate
/// no sample of the bucket measured is null.</summary>
public sealed record ServerPoint(
    DateTimeOffset At,
    int CpuMilli,
    int CpuMostMilli,
    long MemoryUsedBytes,
    long SwapUsedBytes,
    int Load1Hundredths,
    long? NetRxBytesPerSecond,
    long? NetTxBytesPerSecond,
    long? DiskReadBytesPerSecond,
    long? DiskWriteBytesPerSecond);

/// <summary>
/// Hệ thống › Máy chủ as the page reads it (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): the database's clock, the newest sample whole (its
/// containers, its busiest processes, what it could not measure), the average CPU of the last ten minutes, the charts of the
/// <see cref="Range"/>, the thresholds, and what <see cref="ServerVerdict.Of"/> warns of.
/// </summary>
public sealed record ServerView(
    DateTimeOffset Now,
    string Range,
    HostSample? Latest,
    IReadOnlyList<string> Unmeasured,
    int? RecentCpuMilli,
    int RecentSamples,
    IReadOnlyList<ServerPoint> Series,
    ServerThresholds Thresholds,
    IReadOnlyList<MaintenanceAlertLine> Alerts);

/// <summary>
/// The admin's page "Máy chủ": read as backoffice_app — report.host_sample (V515) — in one snapshot; every age told from the database's own
/// clock (the samples' instants are the same machine's).
/// </summary>
public sealed class ServerAdmin(NpgsqlDataSource dataSource)
{
    private const string Columns = """
        s.taken_at, s.window_ms, s.cores, s.cpu_milli, s.memory_bytes, s.memory_available_bytes, s.swap_bytes, s.swap_free_bytes,
        s.load1_hundredths, s.load5_hundredths, s.load15_hundredths, s.uptime_seconds, s.processes, s.zombies, s.net_interface,
        s.net_rx_bytes_per_second, s.net_tx_bytes_per_second, s.disk_read_bytes_per_second, s.disk_write_bytes_per_second,
        s.containers::text, s.top::text
        """;

    public async Task<ServerView> ReadAsync(ServerRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(range);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now;
        await using (var clock = new NpgsqlCommand("SELECT clock_timestamp()", connection, transaction))
        await using (var reader = await clock.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            now = reader.GetFieldValue<DateTimeOffset>(0);
        }

        // A sample dated ahead of the clock (the machine's clock set back since) is not "now": left out of all the page reads — it would
        // stand as the newest, always fresh, while the sampler might have stopped — and said (the review of §15).
        var notAfter = now + ServerVerdict.Ahead;
        double? aheadMinutes = null;
        await using (var furthest = new NpgsqlCommand("SELECT max(s.taken_at) FROM report.host_sample AS s", connection, transaction))
        await using (var reader = await furthest.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (!reader.IsDBNull(0) && reader.GetFieldValue<DateTimeOffset>(0) is var newestAt && newestAt > notAfter)
            {
                aheadMinutes = (newestAt - now).TotalMinutes;
            }
        }

        HostSample? latest = null;
        await using (var newest = new NpgsqlCommand($"SELECT {Columns} FROM report.host_sample AS s WHERE s.taken_at <= $1 ORDER BY s.taken_at DESC LIMIT 1", connection, transaction))
        {
            newest.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = notAfter });
            await using var reader = await newest.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                latest = SampleOf(reader);
            }
        }

        int? recentCpu = null;
        var recentSamples = 0;
        await using (var recent = new NpgsqlCommand(
            "SELECT round(avg(s.cpu_milli))::integer, count(*)::integer FROM report.host_sample AS s WHERE s.taken_at > $1 AND s.taken_at <= $2",
            connection, transaction))
        {
            recent.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now - ServerVerdict.CpuWindow });
            recent.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = notAfter });
            await using var reader = await recent.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            recentCpu = reader.IsDBNull(0) ? null : reader.GetInt32(0);
            recentSamples = reader.GetInt32(1);
        }

        var series = new List<ServerPoint>();
        await using (var points = new NpgsqlCommand(
            """
            SELECT date_bin($2, s.taken_at, TIMESTAMPTZ '2001-01-01 00:00:00+00') AS at,
                   round(avg(s.cpu_milli))::integer,
                   max(s.cpu_milli),
                   round(avg(s.memory_bytes - s.memory_available_bytes))::bigint,
                   round(avg(s.swap_bytes - s.swap_free_bytes))::bigint,
                   round(avg(s.load1_hundredths))::integer,
                   round(avg(s.net_rx_bytes_per_second))::bigint,
                   round(avg(s.net_tx_bytes_per_second))::bigint,
                   round(avg(s.disk_read_bytes_per_second))::bigint,
                   round(avg(s.disk_write_bytes_per_second))::bigint
              FROM report.host_sample AS s
             WHERE s.taken_at > $1 AND s.taken_at <= $3
             GROUP BY 1
             ORDER BY 1
            """, connection, transaction))
        {
            points.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now - range.Span });
            points.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = range.Bucket, NpgsqlDbType = NpgsqlDbType.Interval });
            points.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = notAfter });
            await using var reader = await points.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                long? Rate(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
                series.Add(new ServerPoint(
                    reader.GetFieldValue<DateTimeOffset>(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt64(4),
                    reader.GetInt32(5), Rate(6), Rate(7), Rate(8), Rate(9)));
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);

        var alerts = ServerVerdict.Of(new ServerFacts(now, latest, recentCpu, recentSamples, aheadMinutes));
        return new ServerView(
            now, range.Name, latest, latest is null ? [] : HostSamples.UnmeasuredOf(latest), recentCpu, recentSamples, series, ServerVerdict.Thresholds,
            [.. alerts.Select(a => new MaintenanceAlertLine(a.Level == AlertLevel.Urgent ? "urgent" : "warning", a.Kind, a.Subject,
                a.Percent is { } p ? Math.Round(p, 2) : null, a.Amount is { } amount ? Math.Round(amount, 2) : null, a.Words))]);
    }

    private static HostSample SampleOf(NpgsqlDataReader reader)
    {
        HostSampleNetwork? network = reader.IsDBNull(14) ? null : new HostSampleNetwork(reader.GetString(14), reader.GetInt64(15), reader.GetInt64(16));
        HostSampleDiskIo? diskIo = reader.IsDBNull(17) ? null : new HostSampleDiskIo(reader.GetInt64(17), reader.GetInt64(18));
        return new HostSample(
            reader.GetFieldValue<DateTimeOffset>(0), reader.GetInt32(1), reader.GetInt16(2), reader.GetInt32(3), reader.GetInt64(4),
            reader.GetInt64(5), reader.GetInt64(6), reader.GetInt64(7), reader.GetInt32(8), reader.GetInt32(9), reader.GetInt32(10),
            reader.GetInt64(11), reader.GetInt32(12), reader.GetInt32(13), network, diskIo,
            reader.IsDBNull(19) ? null : ContainersOf(reader.GetString(19)), ProcessesOf(reader.GetString(20)));
    }

    /// <summary>The containers as report.host_sample keeps them (the script's words, read strictly before they were written).</summary>
    public static IReadOnlyList<HostSampleContainer> ContainersOf(string json)
    {
        using var document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(c => new HostSampleContainer(
            c.GetProperty("name").GetString()!, c.GetProperty("state").GetString()!,
            c.GetProperty("cpu_milli").ValueKind == JsonValueKind.Null ? null : c.GetProperty("cpu_milli").GetInt32(),
            c.GetProperty("memory_bytes").ValueKind == JsonValueKind.Null ? null : c.GetProperty("memory_bytes").GetInt64()))];
    }

    /// <summary>The busiest processes as report.host_sample keeps them.</summary>
    public static IReadOnlyList<HostSampleProcess> ProcessesOf(string json)
    {
        using var document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(p => new HostSampleProcess(
            p.GetProperty("name").GetString()!,
            p.GetProperty("container").ValueKind == JsonValueKind.Null ? null : p.GetProperty("container").GetString(),
            p.GetProperty("count").GetInt32(), p.GetProperty("cpu_milli").GetInt32(), p.GetProperty("memory_bytes").GetInt64()))];
    }
}
