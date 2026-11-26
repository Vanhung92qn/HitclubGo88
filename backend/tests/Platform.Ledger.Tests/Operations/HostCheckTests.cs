using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What the VPS's nightly maintenance saw, written over real PostgreSQL (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14; V512): the
/// runtime role writes report.host_check only through report.record_host_check, a SECURITY DEFINER function of a NOLOGIN host_reporter
/// that may do nothing else; the row takes the database's clock and the database's size, never the script's; what the table's CHECKs
/// refuse writes nothing; the worker's host-report reads the script's one JSON object strictly and says in one line what it wrote and
/// what it warns of.
/// </summary>
public sealed class HostCheckTests(PostgresFixture fixture)
{
    private const string Record = """
        SELECT r.id, r.checked_at, r.db_bytes
          FROM report.record_host_check(p_dry_run => $1, p_disk_bytes => $2, p_disk_used_bytes => $3, p_disk_free_bytes => $4,
                                        p_images_bytes => $5, p_containers_bytes => $6, p_volumes_bytes => $7, p_build_cache_bytes => $8,
                                        p_build_cache_reclaimable_bytes => $9, p_removed => $10, p_unmeasured => $11, p_revision => $12) AS r
        """;

    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>What deploy/scripts/maintenance.sh hands over for production's disk of 2026-11-26 (tools/test_maintenance.py's numbers).</summary>
    private const string ProductionNight = """
        {"dry_run": false, "disk": {"bytes": 92487929856, "used_bytes": 73748566016, "free_bytes": 18722586624},
         "docker": {"images_bytes": 10410000000, "containers_bytes": 168600000, "volumes_bytes": 6040000000, "build_cache_bytes": 39970000000,
                    "build_cache_reclaimable_bytes": 32600000000},
         "removed": ["sport-cap"], "listed": true, "revision": "0123456789abcdef0123456789abcdef01234567"}
        """;

    /// <summary>The same night with the disk 90 % full and no build cache to give back (tools/test_maintenance.py's numbers).</summary>
    private const string FullDiskNight = """
        {"dry_run": false, "disk": {"bytes": 100000000000, "used_bytes": 90000000000, "free_bytes": 10000000000},
         "docker": {"images_bytes": 10410000000, "containers_bytes": 168600000, "volumes_bytes": 6040000000, "build_cache_bytes": 39970000000,
                    "build_cache_reclaimable_bytes": 0},
         "removed": [], "listed": true, "revision": null}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_runtime_role_writes_a_night_through_the_function_with_the_databases_clock_and_size()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var before = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        var check = await new HostCheckStore(db.App).RecordAsync(HostReports.Read(ProductionNight, out _)!, Ct);
        var after = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        var size = await db.ScalarAsync<long>("SELECT pg_database_size(current_database())");

        Assert.InRange(check.CheckedAt.UtcDateTime, before, after);
        // pg_database_size() as the function's owner reads it: host_reporter's CONNECT on the database (V512).
        Assert.True(check.DbBytes > 0);
        Assert.InRange(check.DbBytes, size - 8 * 1024 * 1024, size + 8 * 1024 * 1024);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM report.host_check AS h
             WHERE h.id = {check.Id} AND h.db_bytes = {check.DbBytes}
               AND NOT h.dry_run AND h.disk_bytes = 92487929856 AND h.disk_used_bytes = 73748566016 AND h.disk_free_bytes = 18722586624
               AND h.images_bytes = 10410000000 AND h.containers_bytes = 168600000 AND h.volumes_bytes = 6040000000
               AND h.build_cache_bytes = 39970000000 AND h.build_cache_reclaimable_bytes = 32600000000
               AND h.removed = ARRAY['sport-cap'] AND cardinality(h.unmeasured) = 0 AND h.revision = '{Commit}'
            """));
    }

    [Fact]
    public async Task The_database_is_measured_by_host_reporters_own_connect_not_by_publics()
    {
        // Production's database has the default ACL (PUBLIC: CONNECT, TEMPORARY; read 2026-11-26): V512's grant is what still lets the
        // function measure it once PUBLIC's goes. A test database cloned from the template keeps no grant on the database itself (CREATE
        // DATABASE ... TEMPLATE copies none), so this one is migrated anew, PUBLIC's CONNECT taken away before V512.
        await fixture.MigrateThroughAsync(
            "20261125111000_AutovacuumDailyDeletes",
            async owner => await ExecuteAsync(owner, "DO $$ BEGIN EXECUTE format('REVOKE CONNECT ON DATABASE %I FROM PUBLIC', current_database()); END $$"),
            async owner =>
            {
                await using var connection = await owner.OpenConnectionAsync(Ct);
                await using (var privileges = new NpgsqlCommand(
                    """
                    SELECT has_database_privilege('host_reporter', current_database(), 'CONNECT')
                       AND NOT has_database_privilege('public', current_database(), 'CONNECT')
                    """, connection))
                {
                    Assert.True((bool)(await privileges.ExecuteScalarAsync(Ct))!);
                }

                // As the runtime role calls it: the function measures the database as host_reporter.
                await using (var role = new NpgsqlCommand("SET ROLE platform_app", connection))
                {
                    await role.ExecuteNonQueryAsync(Ct);
                }

                await using var record = new NpgsqlCommand(
                    "SELECT r.db_bytes FROM report.record_host_check(false, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, '{}', '{disk,docker}', NULL) AS r",
                    connection);
                Assert.True((long)(await record.ExecuteScalarAsync(Ct))! > 0);
            });
    }

    [Fact]
    public async Task A_night_not_measured_is_written_as_not_measured()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var report = new HostReport(DryRun: true, Disk: null, Docker: null, Removed: [], Revision: null);

        var check = await new HostCheckStore(db.App).RecordAsync(report, Ct);

        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM report.host_check AS h
             WHERE h.id = {check.Id} AND h.dry_run AND h.disk_bytes IS NULL AND h.images_bytes IS NULL
               AND h.unmeasured = ARRAY['disk', 'docker'] AND h.revision IS NULL AND h.db_bytes > 0
            """));
    }

    [Fact]
    public async Task The_runtime_role_writes_no_other_way_and_host_reporter_can_do_nothing_else()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var statement in new[]
                 {
                     "INSERT INTO report.host_check (dry_run, db_bytes, removed, unmeasured) VALUES (false, 1, '{}', '{disk,docker}')",
                     "UPDATE report.host_check SET dry_run = true",
                     "DELETE FROM report.host_check",
                 })
        {
            await using var command = db.App.CreateCommand(statement);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await using (var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)))
        {
            await using var read = backoffice.CreateCommand("SELECT count(*) FROM report.host_check");
            Assert.Equal(0L, (long)(await read.ExecuteScalarAsync(Ct))!);
            await using var write = backoffice.CreateCommand(Record);
            AddNight(write, new HostReport(false, null, null, [], null));
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'host_reporter'::regrole OR m.roleid = 'host_reporter'::regrole"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'host_reporter'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.proname = 'record_host_check' AND p.pronamespace = 'report'::regnamespace AND p.prosecdef
               AND p.proowner = 'host_reporter'::regrole
            """));
        Assert.True(await db.ScalarAsync<bool>(
            """
            SELECT has_database_privilege('host_reporter', current_database(), 'CONNECT')
               AND has_function_privilege('platform_app', 'report.record_host_check(boolean, bigint, bigint, bigint, bigint, bigint, bigint, bigint, bigint, text[], text[], text)', 'EXECUTE')
               AND has_column_privilege('host_reporter', 'report.host_check', 'db_bytes', 'INSERT')
            """));
        Assert.False(await db.ScalarAsync<bool>(
            """
            SELECT has_column_privilege('host_reporter', 'report.host_check', 'checked_at', 'INSERT')
                OR has_column_privilege('host_reporter', 'report.host_check', 'id', 'INSERT')
                OR has_table_privilege('host_reporter', 'report.host_check', 'UPDATE')
                OR has_table_privilege('host_reporter', 'report.host_check', 'DELETE')
                OR has_table_privilege('host_reporter', 'report.reconcile_run', 'SELECT')
                OR has_table_privilege('host_reporter', 'ledger.account', 'SELECT')
                OR has_function_privilege('backoffice_app', 'report.record_host_check(boolean, bigint, bigint, bigint, bigint, bigint, bigint, bigint, bigint, text[], text[], text)', 'EXECUTE')
                OR EXISTS (SELECT FROM pg_proc AS p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) AS a
                            WHERE p.proname = 'record_host_check' AND p.pronamespace = 'report'::regnamespace AND a.grantee = 0)
            """));
    }

    [Theory]
    [InlineData("disk measured in part", "92487929856", null, null, "docker")]
    [InlineData("used and free past the size", "100", "60", "50", "docker")]
    [InlineData("a size of nothing", "0", "0", "0", "docker")]
    [InlineData("the disk NULL but not said so", null, null, null, "docker")]
    [InlineData("the disk said twice", null, null, null, "disk,disk,docker")]
    [InlineData("a group that is not one", "100", "60", "30", "docker,memory")]
    public async Task What_the_tables_checks_refuse_writes_nothing(string because, string? bytes, string? used, string? free, string unmeasured)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand(Record);
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = false });
        foreach (var value in new[] { bytes, used, free })
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value is null ? DBNull.Value : long.Parse(value, System.Globalization.CultureInfo.InvariantCulture), NpgsqlDbType = NpgsqlDbType.Bigint });
        }

        for (var i = 0; i < 5; i++)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        }

        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [] });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = unmeasured.Split(',', StringSplitOptions.RemoveEmptyEntries) });
        command.Parameters.Add(new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.True(refused.SqlState == "23514", $"{because}: {refused.SqlState} {refused.MessageText}");
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_check"));
    }

    [Fact]
    public async Task Docker_said_in_part_or_giving_back_more_than_it_holds_and_a_revision_that_is_no_commit_write_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var (because, sql) in new[]
                 {
                     ("docker in part", "SELECT report.record_host_check(false, NULL, NULL, NULL, 1, 1, 1, NULL, NULL, '{}', '{disk}', NULL)"),
                     ("more given back than held", "SELECT report.record_host_check(false, NULL, NULL, NULL, 1, 1, 1, 10, 11, '{}', '{disk}', NULL)"),
                     ("a revision that is no commit", "SELECT report.record_host_check(false, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, '{}', '{disk,docker}', 'HEAD')"),
                     ("a removed name that is NULL", "SELECT report.record_host_check(false, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, ARRAY[NULL]::text[], '{disk,docker}', NULL)"),
                     ("no dry run said", "SELECT report.record_host_check(NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, '{}', '{disk,docker}', NULL)"),
                 })
        {
            await using var command = db.App.CreateCommand(sql);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.True(refused.SqlState is "23514" or "23502", $"{because}: {refused.SqlState} {refused.MessageText}");
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_check"));
    }

    [Fact]
    public async Task Host_report_writes_the_scripts_night_and_says_it_and_its_alerts_in_one_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (code, output, errors) = await RunAsync(db, [], FullDiskNight);

        Assert.Equal(HostReporting.Recorded, code);
        Assert.Equal("", errors);
        var line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using var answer = JsonDocument.Parse(line);
        var root = answer.RootElement;
        Assert.Equal("host-report", root.GetProperty("command").GetString());
        Assert.True(root.GetProperty("db_bytes").GetInt64() > 0);
        var alert = Assert.Single(root.GetProperty("alerts").EnumerateArray());
        Assert.Equal("urgent", alert.GetProperty("level").GetString());
        Assert.Equal("disk", alert.GetProperty("kind").GetString());
        Assert.Equal(90.0, alert.GetProperty("percent").GetDouble());
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM report.host_check WHERE id = {root.GetProperty("id").GetInt64()} AND disk_used_bytes = 90000000000"));
    }

    [Fact]
    public async Task A_night_whose_labelled_containers_could_not_be_listed_is_written_as_not_listed_and_removes_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (code, output, _) = await RunAsync(db, [], ProductionNight.Replace("\"removed\": [\"sport-cap\"], \"listed\": true", "\"removed\": [], \"listed\": false", StringComparison.Ordinal));

        Assert.Equal(HostReporting.Recorded, code);
        using var answer = JsonDocument.Parse(output);
        var alert = Assert.Single(answer.RootElement.GetProperty("alerts").EnumerateArray());
        Assert.Equal(("warning", "unmeasured"), (alert.GetProperty("level").GetString(), alert.GetProperty("kind").GetString()));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM report.host_check WHERE unmeasured = ARRAY['containers'] AND cardinality(removed) = 0 AND disk_bytes IS NOT NULL"));
        // Not listed, yet containers named as removed: the database refuses it as the reader does.
        await using var both = db.App.CreateCommand(
            "SELECT report.record_host_check(false, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, '{sport-cap}', '{disk,docker,containers}', NULL)");
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => both.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var twice = db.App.CreateCommand(
            "SELECT report.record_host_check(false, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, '{}', '{disk,docker,containers,containers}', NULL)");
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => twice.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task Host_report_says_a_refusal_wrote_nothing_and_a_missing_answer_left_it_not_known()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The admin host's role may not EXECUTE the function: the statement is refused, nothing of it stays.
        await using (var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)))
        {
            var (code, _, errors) = await RunAsync(backoffice, [], ProductionNight);
            Assert.Equal(HostReporting.CouldNotRun, code);
            Assert.StartsWith("host-report: refused by the database, nothing written:", errors, StringComparison.Ordinal);
        }

        // No database answers at all: whether it was written is not known, and said so.
        await using (var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2"))
        {
            var (code, _, errors) = await RunAsync(nowhere, [], ProductionNight);
            Assert.Equal(HostReporting.CouldNotRun, code);
            Assert.StartsWith("host-report: could not tell whether the report was written:", errors, StringComparison.Ordinal);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_check"));
    }

    [Theory]
    [InlineData("", "nothing was handed over on stdin (a docker exec without -i?)")]
    [InlineData("   \n", "nothing was handed over on stdin (a docker exec without -i?)")]
    [InlineData("{\"dry_run\": false}", "the report lacks disk, docker, removed, listed, revision")]
    [InlineData("[1, 2]", "the report is a JSON object")]
    public async Task Host_report_writes_nothing_of_what_is_no_night(string stdin, string said)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (code, output, errors) = await RunAsync(db, [], stdin);

        Assert.Equal(HostReporting.CouldNotRun, code);
        Assert.Equal("", output);
        Assert.Equal($"host-report: refused, nothing written: {said}", errors.Trim());
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_check"));
    }

    [Fact]
    public async Task Host_report_takes_no_arguments_and_no_more_than_a_nights_bytes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.Equal(HostReporting.CouldNotRun, (await RunAsync(db, ["--dry-run"], ProductionNight)).Code);
        var (code, _, errors) = await RunAsync(db, [], ProductionNight + new string(' ', HostReports.MostCharacters));
        Assert.Equal(HostReporting.CouldNotRun, code);
        Assert.Contains("more than 65536 characters on stdin", errors, StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.host_check"));
    }

    [Theory]
    [InlineData("""{"dry_run": "no", "disk": null, "docker": null, "removed": [], "listed": true, "revision": null}""", "dry_run is true or false")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": null, "removed": [], "listed": true, "revision": null, "db_bytes": 1}""", "db_bytes is not one of its fields")]
    [InlineData("""{"dry_run": false, "disk": {"bytes": 10, "used_bytes": -1, "free_bytes": 1}, "docker": null, "removed": [], "listed": true, "revision": null}""", "used_bytes is a whole number")]
    [InlineData("""{"dry_run": false, "disk": {"bytes": 10, "used_bytes": 1.5, "free_bytes": 1}, "docker": null, "removed": [], "listed": true, "revision": null}""", "used_bytes is a whole number")]
    [InlineData("""{"dry_run": false, "disk": {"bytes": 9223372036854775807, "used_bytes": 9223372036854775807, "free_bytes": 1}, "docker": null, "removed": [], "listed": true, "revision": null}""", "do not fit in 9223372036854775807 bytes")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": {"images_bytes": 1, "containers_bytes": 1, "volumes_bytes": 1, "build_cache_bytes": 5, "build_cache_reclaimable_bytes": 6}, "removed": [], "listed": true, "revision": null}""", "6 bytes of the build cache to give back out of 5")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": null, "removed": ["../etc"], "listed": true, "revision": null}""", "not a container's name")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": null, "removed": [], "listed": true, "revision": "HEAD"}""", "revision is a commit")]
    [InlineData("""{"dry_run": false, "dry_run": true, "disk": null, "docker": null, "removed": [], "listed": true, "revision": null}""", "comes twice")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": null, "removed": [], "listed": "no", "revision": null}""", "listed is true or false")]
    [InlineData("""{"dry_run": false, "disk": null, "docker": null, "removed": ["sport-cap"], "listed": false, "revision": null}""", "though the labelled containers could not be listed")]
    public void A_report_is_read_strictly_or_refused_with_why(string text, string said)
    {
        Assert.Null(HostReports.Read(text, out var refusal));
        Assert.Contains(said, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void The_disk_is_judged_without_the_build_cache_buildkit_can_give_back_at_seventy_and_eighty_five_percent()
    {
        static HostDisk Disk(long used) => new(1_000, used, 1_000 - used);
        static HostDocker Docker(long reclaimable) => new(0, 0, 0, 500, reclaimable);

        Assert.Empty(MaintenanceVerdict.OfHost(Disk(700), Docker(0)));
        Assert.Equal(AlertLevel.Warning, Assert.Single(MaintenanceVerdict.OfHost(Disk(701), Docker(0))).Level);
        Assert.Equal(AlertLevel.Warning, Assert.Single(MaintenanceVerdict.OfHost(Disk(850), Docker(0))).Level);
        Assert.Equal(AlertLevel.Urgent, Assert.Single(MaintenanceVerdict.OfHost(Disk(851), Docker(0))).Level);
        // Production on 2026-11-26: 79.8 % by df's numbers (it prints 80 %), 44.5 % once the 32.6 GB BuildKit can give back are not counted.
        Assert.Empty(MaintenanceVerdict.OfHost(new HostDisk(92487929856, 73748566016, 18722586624), new HostDocker(0, 0, 0, 39970000000, 32600000000)));
        Assert.Equal(44.5, Math.Round(MaintenanceVerdict.DiskPercent(new HostDisk(92487929856, 73748566016, 18722586624), new HostDocker(0, 0, 0, 39970000000, 32600000000))!.Value, 1));
        Assert.Equal(AlertLevel.Urgent, MaintenanceVerdict.OfHost(Disk(951), Docker(100))[0].Level);
        // The disk itself past 90 %: urgent whatever the cache could give back — BuildKit collects it only around a build (the review).
        Assert.Empty(MaintenanceVerdict.OfHost(Disk(900), Docker(300)));
        var raw = Assert.Single(MaintenanceVerdict.OfHost(Disk(901), Docker(300)));
        Assert.Equal((AlertLevel.Urgent, MaintenanceVerdict.DiskRawKind), (raw.Level, raw.Kind));
        Assert.Equal([MaintenanceVerdict.DiskKind, MaintenanceVerdict.DiskRawKind], MaintenanceVerdict.OfHost(Disk(951), Docker(100)).Select(a => a.Kind));
        // Docker not measured: the cache counts as used — the louder answer — and that it was not measured is said.
        var unmeasured = MaintenanceVerdict.OfHost(Disk(900), null);
        Assert.Equal([AlertLevel.Urgent, AlertLevel.Warning], unmeasured.Select(a => a.Level));
        Assert.Equal([MaintenanceVerdict.DiskKind, MaintenanceVerdict.UnmeasuredKind], unmeasured.Select(a => a.Kind));
        Assert.Equal(MaintenanceVerdict.UnmeasuredKind, Assert.Single(MaintenanceVerdict.OfHost(null, Docker(0))).Kind);
        // The labelled containers not listed: a warning of its own.
        var notListed = Assert.Single(MaintenanceVerdict.OfHost(Disk(500), Docker(0), containersListed: false));
        Assert.Equal((AlertLevel.Warning, MaintenanceVerdict.UnmeasuredKind, HostReports.ContainersGroup), (notListed.Level, notListed.Kind, notListed.Subject));
        // 85.04 % reads as more than 85, not "85.0".
        Assert.Contains("85.04 % full", MaintenanceVerdict.OfHost(new HostDisk(10_000, 8_504, 1_496), Docker(0))[0].Words, StringComparison.Ordinal);
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<(int Code, string Output, string Errors)> RunAsync(TestDatabase db, string[] arguments, string stdin) =>
        RunAsync(db.App, arguments, stdin);

    private static async Task<(int Code, string Output, string Errors)> RunAsync(NpgsqlDataSource source, string[] arguments, string stdin)
    {
        using var input = new StringReader(stdin);
        await using var output = new StringWriter();
        await using var errors = new StringWriter();
        var code = await HostReporting.RunAsync(new HostCheckStore(source), arguments, input, output, errors, Ct);
        return (code, output.ToString(), errors.ToString());
    }

    private static void AddNight(NpgsqlCommand command, HostReport report)
    {
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = report.DryRun });
        for (var i = 0; i < 8; i++)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        }

        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. report.Removed] });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. report.Unmeasured] });
        command.Parameters.Add(new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
    }
}
