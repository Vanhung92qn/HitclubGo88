using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The sample file as the worker reads it (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): every field once and nothing else, numbers whole and within
/// what a machine says, a group not measured null (never a 0); the instant named in the file's name.
/// </summary>
public sealed class HostSampleReadTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 27, 9, 30, 18, 51, TimeSpan.Zero);

    [Fact]
    public void Production_s_sample_reads_as_it_was_taken()
    {
        var sample = ProductionSample.Read(At);
        Assert.Equal(At, sample.TakenAt);
        Assert.Equal((1018, (short)8, 3648), (sample.WindowMs, sample.Cores, sample.CpuMilli));
        Assert.Equal((16768798720L, 9886326784L, 4294963200L, 3547971584L), (sample.MemoryBytes, sample.MemoryAvailableBytes, sample.SwapBytes, sample.SwapFreeBytes));
        Assert.Equal((216, 272, 320), (sample.Load1Hundredths, sample.Load5Hundredths, sample.Load15Hundredths));
        Assert.Equal((259, 22), (sample.Processes, sample.Zombies));
        Assert.Equal(new HostSampleNetwork("eth0", 41946, 26999), sample.Network);
        Assert.Equal(new HostSampleDiskIo(0, 6953007), sample.DiskIo);
        Assert.Equal(15, sample.Containers!.Count);
        Assert.Equal(new HostSampleContainer("b52-vnc", "created", null, null), sample.Containers[10]);
        Assert.Equal(new HostSampleProcess("postgres", "platform-postgres-1", 31, 1286, 499941376), sample.Top[1]);
        Assert.Null(sample.Top[10].Container);
        Assert.Empty(HostSamples.UnmeasuredOf(sample));
    }

    [Fact]
    public void A_group_not_measured_is_null_and_named()
    {
        var text = ProductionSample.At(At)
            .Replace("""{"interface": "eth0", "rx_bytes_per_second": 41946, "tx_bytes_per_second": 26999}""", "null", StringComparison.Ordinal)
            .Replace("""{"read_bytes_per_second": 0, "write_bytes_per_second": 6953007}""", "null", StringComparison.Ordinal);
        text = text[..text.IndexOf("\"containers\"", StringComparison.Ordinal)] + "\"containers\": null, " + text[text.IndexOf("\"top\"", StringComparison.Ordinal)..];
        var sample = HostSamples.Read(text, out var refusal);
        Assert.NotNull(sample);
        Assert.Null(refusal);
        Assert.Equal(["network", "disk_io", "containers"], HostSamples.UnmeasuredOf(sample));
    }

    [Theory]
    [InlineData("\"zombies\": 22", "\"zombies\": 22, \"cmdline\": \"x\"", "cmdline is not one of its fields")]
    [InlineData("\"zombies\": 22,", "", "lacks zombies")]
    [InlineData("\"cpu_milli\": 3648", "\"cpu_milli\": 8001", "cpu_milli is a whole number from 0 to 8000")]
    [InlineData("\"cpu_milli\": 3648", "\"cpu_milli\": 36.5", "cpu_milli is a whole number")]
    [InlineData("\"zombies\": 22", "\"zombies\": 260", "zombies is a whole number from 0 to 259")]
    [InlineData("\"memory_available_bytes\": 9886326784", "\"memory_available_bytes\": 16768798721", "memory_available_bytes is a whole number")]
    [InlineData("\"swap_free_bytes\": 3547971584", "\"swap_free_bytes\": -1", "swap_free_bytes is a whole number")]
    [InlineData("\"window_ms\": 1018", "\"window_ms\": 100", "window_ms is a whole number from 500")]
    [InlineData("[216, 272, 320]", "[216, 272]", "load_hundredths is three whole numbers")]
    [InlineData("\"interface\": \"eth0\", ", "", "network lacks interface")]
    [InlineData("\"interface\": \"eth0\"", "\"interface\": \"eth0; rm\"", "interface is an interface's name")]
    [InlineData("\"state\": \"exited\", \"cpu_milli\": null, \"memory_bytes\": null}]", "\"state\": \"gone\", \"cpu_milli\": null, \"memory_bytes\": null}]", "not one of docker's")]
    [InlineData("{\"name\": \"hit-vnc\"", "{\"name\": \"hit-keeper\"", "hit-keeper comes twice")]
    [InlineData("{\"name\": \"Xvfb\"", "{\"name\": \"X\\u0007fb\"", "printable characters")]
    [InlineData("{\"name\": \"gost\", \"container\": \"live-gost\"", "{\"name\": \"gost\", \"container\": \"/etc/passwd\"", "not a container's name or null")]
    [InlineData("\"count\": 31", "\"count\": 0", "count is a whole number from 1")]
    [InlineData("\"count\": 31", "\"count\": 4194305", "count is a whole number from 1 to 4194304")]
    public void What_is_not_a_sample_is_refused_and_said(string part, string instead, string said)
    {
        var text = ProductionSample.At(At);
        Assert.Contains(part, text, StringComparison.Ordinal);
        Assert.Null(HostSamples.Read(text.Replace(part, instead, StringComparison.Ordinal), out var refusal));
        Assert.Contains(said, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_and_not_json_and_too_much_are_refused()
    {
        Assert.Null(HostSamples.Read("", out var empty));
        Assert.Equal("the file is empty", empty);
        Assert.Null(HostSamples.Read("{\"taken_at_ms\": ", out var cut));
        Assert.StartsWith("not one JSON object", cut, StringComparison.Ordinal);
        Assert.Null(HostSamples.Read(new string(' ', HostSamples.MostCharacters + 1), out var large));
        Assert.Equal("the file is empty", large);
        Assert.Null(HostSamples.Read("[" + new string('1', HostSamples.MostCharacters) + "]", out var big));
        Assert.StartsWith("more than", big, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_is_a_sample_s_by_its_name_alone()
    {
        Assert.Equal(At, HostSamples.InstantOf(ProductionSample.FileOf(At)));
        foreach (var name in new[] { ".sample-1795770618051.json.tmp", "sample-1795770618051.json.tmp", "sample-179577061805.json", "notes.txt",
                     "sample-1795770618051.JSON", "../sample-1795770618051.json" })
        {
            Assert.Null(HostSamples.InstantOf(name));
        }
    }
}

/// <summary>
/// The machine's samples over real PostgreSQL (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; V515): the runtime role writes report.host_sample only
/// through report.record_host_sample, a SECURITY DEFINER function of a NOLOGIN host_sampler that may do nothing else, and reads it (V556: the
/// ops alerts' worker judges the machine as the server page does, ServerAdmin over its own data source); the instant is the key —
/// the same sample twice is one row; an instant out of the last seven days or a row the CHECKs refuse writes nothing; the admin reads and
/// writes nothing. The worker's reader writes each new file once, skips (and says) what is not a sample, stops on a database that does not
/// answer and sends the same sample again on the next pass.
/// </summary>
public sealed class HostSampleTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_runtime_role_writes_a_sample_through_the_function_and_the_same_instant_twice_is_one_row()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var at = (await ClockAsync(db)).AddMinutes(-1);
        var store = new HostSampleStore(db.App);
        Assert.True(await store.RecordAsync(ProductionSample.Read(at), Ct));
        Assert.False(await store.RecordAsync(ProductionSample.Read(at), Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $$"""
            SELECT count(*) FROM report.host_sample AS s
             WHERE s.taken_at = '{{at.UtcDateTime:yyyy-MM-dd HH:mm:ss.fff}}+00' AND s.window_ms = 1018 AND s.cores = 8 AND s.cpu_milli = 3648
               AND s.memory_bytes = 16768798720 AND s.memory_available_bytes = 9886326784 AND s.swap_bytes = 4294963200
               AND s.swap_free_bytes = 3547971584 AND (s.load1_hundredths, s.load5_hundredths, s.load15_hundredths) = (216, 272, 320)
               AND s.processes = 259 AND s.zombies = 22 AND s.net_interface = 'eth0' AND s.net_rx_bytes_per_second = 41946
               AND s.disk_write_bytes_per_second = 6953007 AND jsonb_array_length(s.containers) = 15 AND jsonb_array_length(s.top) = 12
               AND s.containers -> 10 = '{"name": "b52-vnc", "state": "created", "cpu_milli": null, "memory_bytes": null}'::jsonb
               AND s.top -> 1 ->> 'count' = '31' AND s.written_at BETWEEN clock_timestamp() - interval '1 minute' AND clock_timestamp()
            """));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
    }

    [Fact]
    public async Task The_runtime_role_reads_the_table_writes_it_no_other_way_and_host_sampler_can_do_nothing_else()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using (var read = db.App.CreateCommand("SELECT count(*) FROM report.host_sample"))
        {
            Assert.Equal(0L, (long)(await read.ExecuteScalarAsync(Ct))!);
        }

        foreach (var sql in new[]
                 {
                     "UPDATE report.host_sample SET cpu_milli = 0",
                     "DELETE FROM report.host_sample",
                     "TRUNCATE report.host_sample",
                     "INSERT INTO report.host_sample (taken_at, window_ms, cores, cpu_milli, memory_bytes, memory_available_bytes, swap_bytes, swap_free_bytes, load1_hundredths, load5_hundredths, load15_hundredths, uptime_seconds, processes, zombies, top) VALUES (now(), 1000, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, '[]')",
                 })
        {
            await using var command = db.App.CreateCommand(sql);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'host_sampler'::regrole OR m.roleid = 'host_sampler'::regrole"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'host_sampler'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.proname = 'record_host_sample' AND p.pronamespace = 'report'::regnamespace AND p.prosecdef
               AND p.proowner = 'host_sampler'::regrole AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
            """));
        Assert.False(await db.ScalarAsync<bool>(
            """
            SELECT has_table_privilege('host_sampler', 'report.host_sample', 'UPDATE')
                OR has_table_privilege('host_sampler', 'report.host_sample', 'DELETE')
                OR has_table_privilege('host_sampler', 'report.host_check', 'INSERT')
                OR has_table_privilege('host_sampler', 'ledger.account', 'SELECT')
                OR has_column_privilege('host_sampler', 'report.host_sample', 'written_at', 'INSERT')
                OR has_function_privilege('backoffice_app', 'report.record_host_sample(timestamptz, integer, smallint, integer, bigint, bigint, bigint, bigint, integer, integer, integer, bigint, integer, integer, text, bigint, bigint, bigint, bigint, jsonb, jsonb)', 'EXECUTE')
            """));
    }

    [Fact]
    public async Task A_sample_out_of_the_last_seven_days_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var store = new HostSampleStore(db.App);
        foreach (var at in new[] { now.AddMinutes(6), now.AddDays(-7).AddMinutes(-1) })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => store.RecordAsync(ProductionSample.Read(at), Ct));
            Assert.Equal("22023", refused.SqlState);
        }

        Assert.True(await store.RecordAsync(ProductionSample.Read(now.AddMinutes(4)), Ct));
        Assert.True(await store.RecordAsync(ProductionSample.Read(now.AddDays(-7).AddMinutes(1)), Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
    }

    [Fact]
    public async Task What_the_checks_refuse_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sample = ProductionSample.Read((await ClockAsync(db)).AddMinutes(-1));
        var store = new HostSampleStore(db.App);
        foreach (var wrong in new[]
                 {
                     sample with { CpuMilli = 8001 },
                     sample with { Zombies = 260 },
                     sample with { MemoryAvailableBytes = sample.MemoryBytes + 1 },
                     sample with { Network = sample.Network! with { Interface = "eth0; rm" } },
                     sample with { WindowMs = 100 },
                 })
        {
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => store.RecordAsync(wrong, Ct))).SqlState);
        }

        // A group measured in part: the interface without its rates.
        await using var partial = db.App.CreateCommand(
            """
            SELECT report.record_host_sample(clock_timestamp(), 1000, 8::smallint, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 'eth0', NULL, NULL, NULL, NULL,
                                             NULL, '[]'::jsonb)
            """);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => partial.ExecuteScalarAsync(Ct))).SqlState);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
    }

    [Fact]
    public async Task The_admin_reads_the_samples_and_writes_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.True(await new HostSampleStore(db.App).RecordAsync(ProductionSample.Read((await ClockAsync(db)).AddMinutes(-1)), Ct));
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using (var read = backoffice.CreateCommand("SELECT count(*) FROM report.host_sample"))
        {
            Assert.Equal(1L, (long)(await read.ExecuteScalarAsync(Ct))!);
        }

        await using var delete = backoffice.CreateCommand("DELETE FROM report.host_sample");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task The_reader_writes_each_new_file_once_and_skips_what_is_not_a_sample()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var directory = new TemporaryDirectory();
        var now = await ClockAsync(db);
        var first = now.AddMinutes(-2);
        var second = now.AddMinutes(-1);
        directory.Write(ProductionSample.FileOf(first), ProductionSample.At(first));
        directory.Write(ProductionSample.FileOf(second), ProductionSample.At(second));
        // Not samples: one cut short, one whose name says another instant, one with a field it has no business with, the script's own
        // half-written file, and a file of someone else's.
        var cut = now.AddMinutes(-3);
        directory.Write(ProductionSample.FileOf(cut), ProductionSample.At(cut)[..200]);
        directory.Write(ProductionSample.FileOf(now.AddMinutes(-4)), ProductionSample.At(now.AddMinutes(-5)));
        var extra = now.AddMinutes(-6);
        directory.Write(ProductionSample.FileOf(extra), ProductionSample.At(extra).Replace("\"zombies\": 22", "\"zombies\": 22, \"environ\": \"PGPASSWORD=x\"", StringComparison.Ordinal));
        directory.Write("." + ProductionSample.FileOf(now) + ".tmp", "{");
        directory.Write("notes.txt", "kept");

        var reader = Reader(db.App, directory.Path);
        Assert.Equal(new HostSamplePass(2, 0, 3, false), await reader.PassAsync(Ct));
        // The next pass: nothing new, nothing read again.
        Assert.Equal(new HostSamplePass(0, 0, 0, false), await reader.PassAsync(Ct));
        var third = now.AddSeconds(-5);
        directory.Write(ProductionSample.FileOf(third), ProductionSample.At(third));
        Assert.Equal(new HostSamplePass(1, 0, 0, false), await reader.PassAsync(Ct));

        // A worker restarted: the files are read again, the samples found there already.
        Assert.Equal(new HostSamplePass(0, 3, 3, false), await Reader(db.App, directory.Path).PassAsync(Ct));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample WHERE top::text LIKE '%PGPASSWORD%'"));
    }

    [Fact]
    public async Task A_database_that_does_not_answer_stops_the_pass_and_the_next_one_sends_the_same_sample()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var directory = new TemporaryDirectory();
        var at = (await ClockAsync(db)).AddMinutes(-1);
        directory.Write(ProductionSample.FileOf(at), ProductionSample.At(at));
        await using var nowhere = new NpgsqlDataSourceBuilder("Host=127.0.0.1;Port=1;Username=nobody;Password=nothing;Timeout=2").Build();

        var unanswered = Reader(nowhere, directory.Path);
        Assert.Equal(new HostSamplePass(0, 0, 0, true), await unanswered.PassAsync(Ct));
        // Not marked dealt with: the same reader sends it again on its next pass (and stops again, the database still away).
        Assert.Equal(new HostSamplePass(0, 0, 0, true), await unanswered.PassAsync(Ct));
        Assert.Equal(new HostSamplePass(1, 0, 0, false), await Reader(db.App, directory.Path).PassAsync(Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_now_is_tried_again_never_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var directory = new TemporaryDirectory();
        var at = (await ClockAsync(db)).AddMinutes(-1);
        directory.Write(ProductionSample.FileOf(at), ProductionSample.At(at));
        var reader = Reader(db.App, directory.Path);
        await using (File.Open(System.IO.Path.Combine(directory.Path, ProductionSample.FileOf(at)), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // Held by someone else (a permission, a lock): neither written nor refused.
            Assert.Equal(new HostSamplePass(0, 0, 0, false), await reader.PassAsync(Ct));
            Assert.Equal(new HostSamplePass(0, 0, 0, false), await reader.PassAsync(Ct));
        }

        Assert.Equal(new HostSamplePass(1, 0, 0, false), await reader.PassAsync(Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_sample"));
    }

    [Fact]
    public async Task Wrong_settings_leave_the_loop_idle_and_never_stop_the_worker()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var reader = new HostSampleService(new HostSampleStore(db.App), Options.Create(new HostSampleOptions { PollEvery = TimeSpan.Zero }),
            TimeProvider.System, NullLogger<HostSampleService>.Instance);
        await reader.StartAsync(Ct);
        var loop = reader.ExecuteTask!;
        Assert.Same(loop, await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(10), Ct)));
        Assert.True(loop.IsCompletedSuccessfully);
        await reader.StopAsync(Ct);
    }

    [Fact]
    public async Task A_directory_that_is_not_there_is_left_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var reader = Reader(db.App, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "host-sample-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(new HostSamplePass(0, 0, 0, false), await reader.PassAsync(Ct));
        Assert.Equal(new HostSamplePass(0, 0, 0, false), await reader.PassAsync(Ct));
    }

    [Fact]
    public void The_reader_s_settings_are_bounded()
    {
        var options = new HostSampleOptions();
        Assert.Equal(("/host-sample", TimeSpan.FromSeconds(15)), (options.Directory, options.PollEvery));
        options.PollEvery = TimeSpan.Zero;
        Assert.Throws<InvalidOperationException>(options.Validate);
        options.PollEvery = TimeSpan.FromSeconds(15);
        options.Directory = " ";
        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    private static HostSampleService Reader(NpgsqlDataSource dataSource, string directory) =>
        new(new HostSampleStore(dataSource), Options.Create(new HostSampleOptions { Directory = directory }), TimeProvider.System,
            NullLogger<HostSampleService>.Instance);

    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT clock_timestamp()");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        // Milliseconds: the script's instants are.
        var at = reader.GetFieldValue<DateTimeOffset>(0);
        return DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds());
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "host-sample-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Write(string name, string text) => File.WriteAllText(System.IO.Path.Combine(Path, name), text);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
