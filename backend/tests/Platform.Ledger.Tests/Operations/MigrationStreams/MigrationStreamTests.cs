using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Operations.MigrationStreams;

/// <summary>
/// The migrator's streams (docs/KE-HOACH-TAI-CAU-TRUC.md §2.5): the base stream first, then each line's stream, each with a history table of
/// its own and each through <see cref="LiveMigration"/>; the database's portal checked before the base stream and read back before any line's.
/// On real PostgreSQL, through <see cref="PlatformMigrator"/> itself, with a line's stream that lives in the tests (<see cref="ProbeLineDbContext"/>).
/// </summary>
public sealed class MigrationStreamTests(PostgresFixture fixture)
{
    /// <summary>V607, the newest base migration on main when the streams were made but the three after it (V608, V585, V609).</summary>
    private const string BeforeTheLastThree = "20261215108000_XiToUncappedThreeStreets";

    private const string BaseHistory = "__EFMigrationsHistory";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly LineMigrations Probe = LineMigrations.For<ProbeLineDbContext>(ProbeLineDbContext.StreamName);

    private static readonly string[] ProbeMigrations = [ProbeLineRounds.Id, ProbeLineRoundNote.Id];

    private static readonly Portal Sunwin = Portal.Parse(null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A new database: the base stream makes it the portal's, then the line's stream runs on it — every base migration in the base's history,
    /// the line's two in its own, every row of the line's written after every row of the base's, and the switches each brought.
    /// </summary>
    [Fact]
    public async Task A_new_database_runs_the_base_stream_then_the_line_s()
    {
        await fixture.WithNewDatabaseAsync(async owner =>
        {
            var log = new Lines();

            Assert.True(await MigrateAsync(owner, Sunwin, [Probe], new NoPause(), log));

            Assert.Equal(BaseMigrations(owner), await HistoryAsync(owner, BaseHistory));
            Assert.Equal(ProbeMigrations, await HistoryAsync(owner, Probe.HistoryTable));
            Assert.True(await BaseBeforeLineAsync(owner, after: string.Empty));
            Assert.Equal(
                $"{GameSwitchTests.BaseStreamSwitches},1",
                await ScalarAsync<string>(
                    owner,
                    $"""
                     SELECT count(*) FILTER (WHERE changed_by LIKE 'migration V%') || ','
                            || count(*) FILTER (WHERE changed_by = '{ProbeLineDbContext.SwitchChangedBy}' AND game_id = {ProbeLineDbContext.SwitchGameId})
                       FROM game.game_switch
                     """));
            Assert.Equal($"{BaseHistory},{Probe.HistoryTable}", await PublicTablesAsync(owner));
            Assert.Equal("sunwin", await ScalarAsync<string>(owner, "SELECT name FROM platform.portal"));
            Assert.True(
                log.IndexOf("Schema is current") < log.IndexOf($"Pending migrations of the line stream {Probe.Name}: 2"),
                string.Join('\n', log.Messages));
        });
    }

    /// <summary>
    /// A database of main's time with rows (Xóc Đĩa's rounds, which the three base migrations still pending touch): the
    /// three are applied once each — none skipped, none applied again, the history before them as it was — and only then the line's two;
    /// the rows are as they were.
    /// </summary>
    [Fact]
    public async Task A_database_with_rows_runs_the_base_stream_s_pending_migrations_before_the_line_s()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheLastThree, async owner =>
        {
            await ExecuteAsync(owner, XocDiaRows);
            var rows = await ScalarAsync<string>(owner, XocDiaRowsText);
            var history = await ScalarAsync<string>(owner, $"""SELECT string_agg("MigrationId" || ' ' || "ProductVersion", ',' ORDER BY 1) FROM "{BaseHistory}" """);
            var log = new Lines();

            Assert.True(await MigrateAsync(owner, Sunwin, [Probe], new NoPause(), log));

            Assert.Equal(BaseMigrations(owner), await HistoryAsync(owner, BaseHistory));
            Assert.Equal(
                history,
                await ScalarAsync<string>(
                    owner,
                    $"""SELECT string_agg("MigrationId" || ' ' || "ProductVersion", ',' ORDER BY 1) FROM "{BaseHistory}" WHERE "MigrationId" <= '{BeforeTheLastThree}'"""));
            Assert.Equal(ProbeMigrations, await HistoryAsync(owner, Probe.HistoryTable));
            Assert.True(await BaseBeforeLineAsync(owner, after: BeforeTheLastThree));
            Assert.Equal(rows, await ScalarAsync<string>(owner, XocDiaRowsText));
            // Every base migration after it is pending, once: the three of its time, and those a lane has added since (V640, V641…).
            var pending = BaseMigrations(owner).Count(id => string.CompareOrdinal(id, BeforeTheLastThree) > 0);
            Assert.True(pending >= 3, $"{pending} base migrations after {BeforeTheLastThree}");
            Assert.Contains($"Pending migrations: {pending} [", log.Messages[0], StringComparison.Ordinal);
            Assert.True(
                log.IndexOf("Schema is current") < log.IndexOf($"Pending migrations of the line stream {Probe.Name}: 2"),
                string.Join('\n', log.Messages));
        });
    }

    /// <summary>
    /// A line's stream leaves the platform as it was (PlatformFootprint): on a database of today with rows, nothing of any schema but its
    /// own tables and rows in <c>game</c> and its own history table — and the footprint saw it run. Run again, it writes nothing at all.
    /// </summary>
    [Fact]
    public async Task A_line_s_stream_changes_nothing_of_the_platform_and_run_again_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.Admin, XocDiaRows);
        var before = await PlatformFootprint.TakeAsync(db.Admin, Ct);
        var log = new Lines();

        Assert.True(await MigrateAsync(db.Admin, Sunwin, [Probe], new NoPause(), log));
        var after = await PlatformFootprint.TakeAsync(db.Admin, Ct);

        Assert.Empty(PlatformFootprint.ChangesOfALine(before, after, Probe.HistoryTable, []));
        Assert.Equal("Pending migrations: 0 []", log.Messages[0]);
        Assert.Contains("col|game.probe_line_round|note", after.Facts.Keys);
        Assert.Contains($"rel|public.{Probe.HistoryTable}", after.Facts.Keys);
        Assert.Equal(Rows(before, "game.game_switch") + 1, Rows(after, "game.game_switch"));
        Assert.Equal(2, Rows(after, $"public.{Probe.HistoryTable}"));

        var again = new Lines();
        Assert.True(await MigrateAsync(db.Admin, Sunwin, [Probe], new NoPause(), again));

        Assert.Equal(Sorted(after), Sorted(await PlatformFootprint.TakeAsync(db.Admin, Ct)));
        Assert.Contains($"Pending migrations of the line stream {Probe.Name}: 0 []", again.Messages);
    }

    /// <summary>
    /// The migrator as every portal runs it today — no line's stream — on a database of today: nothing pending, nothing written, and no lock
    /// asked for (a backup holds the history table meanwhile, and nothing waits for it).
    /// </summary>
    [Fact]
    public async Task Without_a_line_s_stream_the_migrator_does_nothing_on_a_database_of_today_and_locks_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var before = await PlatformFootprint.TakeAsync(db.Admin, Ct);
        await using var backup = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await backup.BeginTransactionAsync(Ct);
        await using (var share = new NpgsqlCommand($"""LOCK TABLE public."{BaseHistory}" IN ACCESS SHARE MODE""", backup, held))
        {
            await share.ExecuteNonQueryAsync(Ct);
        }

        var log = new Lines();

        Assert.True(await MigrateAsync(db.Admin, Sunwin, [], new NoPause(), log));
        await held.RollbackAsync(Ct);

        Assert.Equal(Sorted(before), Sorted(await PlatformFootprint.TakeAsync(db.Admin, Ct)));
        Assert.Equal("Pending migrations: 0 []", log.Messages[0]);
        Assert.DoesNotContain(log.Messages, message => message.Contains("line stream", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Levels, level => level >= LogLevel.Warning);
    }

    /// <summary>
    /// A line's stream runs beside the game as the base stream does: its foreign key to the player waits for no writer of that table — it
    /// gives way within the lock timeout and is applied at the next attempt, once the writer is done.
    /// </summary>
    [Fact]
    public async Task A_line_s_stream_gives_way_to_a_writer_of_the_player_table_and_is_applied_once_it_is_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var writer = await db.Admin.OpenConnectionAsync(Ct);
        await using var writing = await writer.BeginTransactionAsync(Ct);
        await using (var write = new NpgsqlCommand("LOCK TABLE identity.player IN ROW EXCLUSIVE MODE", writer, writing))
        {
            await write.ExecuteNonQueryAsync(Ct);
        }

        var clock = new HeldClock();
        var log = new Lines();

        var migrating = MigrateAsync(db.Admin, Sunwin, [Probe], clock, log);
        var pause = await clock.NextAsync();

        Assert.Equal(LiveMigration.Pause, pause.DueTime);
        var gaveWay = Assert.Single(log.Written, line => line.Level == LogLevel.Warning);
        Assert.Contains("attempt 1 of 60", gaveWay.Message, StringComparison.Ordinal);
        Assert.Contains(PostgresErrorCodes.LockNotAvailable, gaveWay.Message, StringComparison.Ordinal);
        Assert.True(await ScalarAsync<bool>(db.Admin, "SELECT to_regclass('game.probe_line_round') IS NULL"));

        await writing.CommitAsync(Ct);
        pause.Fire();

        Assert.True(await migrating.WaitAsync(Patience, Ct));
        Assert.Equal(ProbeMigrations, await HistoryAsync(db.Admin, Probe.HistoryTable));
        Assert.Single(log.Written, line => line.Level == LogLevel.Warning);
    }

    /// <summary>A database of another portal is refused before the base stream: no line's stream runs on it either.</summary>
    [Fact]
    public async Task A_database_of_another_portal_runs_no_line_s_stream()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var log = new Lines();

        Assert.False(await MigrateAsync(db.Admin, Portal.Parse("hitclub"), [Probe], new NoPause(), log));

        Assert.Equal(BaseHistory, await PublicTablesAsync(db.Admin));
        Assert.Contains(log.Written, line => line.Level == LogLevel.Critical && line.Message.Contains("'sunwin'", StringComparison.Ordinal));
    }

    /// <summary>
    /// The portal is read back after the base stream, before any line's: a new database the base stream stamped for another portal than the
    /// migrator's — its sessions named the other — is refused there, and no line's stream runs on it.
    /// </summary>
    [Fact]
    public async Task A_database_the_base_stream_stamped_for_another_portal_runs_no_line_s_stream()
    {
        await fixture.WithNewDatabaseAsync(async owner =>
        {
            var server = Environment.GetEnvironmentVariable("ConnectionStrings__PlatformTest")!;
            var database = new NpgsqlConnectionStringBuilder(owner.ConnectionString).Database;
            var ownerString = new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;
            await using var hitclubSessions = NpgsqlDataSource.Create(PortalStamp.ForMigrator(ownerString, Portal.Parse("hitclub")));
            var log = new Lines();

            Assert.False(await MigrateAsync(hitclubSessions, Sunwin, [Probe], new NoPause(), log));

            Assert.Equal("hitclub", await ScalarAsync<string>(owner, "SELECT name FROM platform.portal"));
            Assert.Equal(BaseMigrations(owner), await HistoryAsync(owner, BaseHistory));
            Assert.Equal(BaseHistory, await PublicTablesAsync(owner));
            Assert.True(await ScalarAsync<bool>(owner, "SELECT to_regclass('game.probe_line_round') IS NULL"));
            Assert.Contains(log.Written, line => line.Level == LogLevel.Critical && line.Message.Contains("'hitclub'", StringComparison.Ordinal));
        });
    }

    /// <summary>A stream's name makes its history table; a name that would make no plain one, the base's context, or two of one name or one context, are refused.</summary>
    [Fact]
    public void A_line_s_stream_is_named_once_with_a_history_table_of_its_own()
    {
        Assert.Equal("probe", Probe.Name);
        Assert.Equal("__EFMigrationsHistory_probe", Probe.HistoryTable);
        Assert.Equal(typeof(ProbeLineDbContext), Probe.ContextType);
        foreach (var name in new[] { string.Empty, "Probe", "probe_line", "9probe", "probe-line", new string('p', 42) })
        {
            Assert.Throws<ArgumentException>(() => LineMigrations.For<ProbeLineDbContext>(name));
        }

        Assert.Equal("p" + new string('1', 40), LineMigrations.For<ProbeLineDbContext>("p" + new string('1', 40)).Name);
        Assert.Throws<ArgumentException>(() => LineMigrations.For<PlatformDbContext>("base"));
        var sameName = Assert.Throws<ArgumentException>(() => LineMigrations.Register(new ServiceCollection(), [Probe, LineMigrations.For<OtherProbeLineDbContext>("probe")]));
        Assert.Contains("'probe'", sameName.Message, StringComparison.Ordinal);
        var sameContext = Assert.Throws<ArgumentException>(() => LineMigrations.Register(new ServiceCollection(), [Probe, LineMigrations.For<ProbeLineDbContext>("probe2")]));
        Assert.Contains(nameof(ProbeLineDbContext), sameContext.Message, StringComparison.Ordinal);

        // What EF Core is given: the stream's history table, in the base's schema.
        using var nowhere = NpgsqlDataSource.Create("Host=unused.invalid;Database=unused;Username=unused");
        var services = new ServiceCollection().AddSingleton(nowhere);
        using var provider = LineMigrations.Register(services, [Probe]).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ProbeLineDbContext>();
        var relational = context.GetService<IDbContextOptions>().Extensions.OfType<RelationalOptionsExtension>().Single();
        Assert.Equal(Probe.HistoryTable, relational.MigrationsHistoryTableName);
        Assert.Null(relational.MigrationsHistoryTableSchema);
    }

    /// <summary>
    /// Rounds of Tứ Linh (14) and of the classic Xóc Đĩa (9), settled and voided, a player and a chat line of each (as
    /// XocDiaSevenGatesMigrationTests): ended, as V735 asks of the rounds of the games it removes.
    /// </summary>
    private const string XocDiaRows =
        """
        INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
        VALUES (1, 1, 'xdplayer01', 'xdplayershow01', repeat('h', 20), 'xdxyzab2', '1');
        INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       closed_at, settled_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
        SELECT g.game_id, g.room, g.gn, g.status, 1000,
               t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds', t + interval '31 seconds',
               CASE WHEN g.status <> 1 THEN t + interval '23 seconds' END,
               CASE WHEN g.status = 3 THEN t + interval '23.5 seconds' END,
               CASE WHEN g.status = 4 THEN t + interval '24 seconds' END,
               0, 1, 0, 1, k, md5('0-1-0-1|' || k)
          FROM (VALUES (14, 0, 1, 3), (14, 1, 2, 4), (14, 2, 3, 3), (14, 3, 4, 4), (14, 3, 5, 3),
                       (9, 0, 1, 3), (9, 1, 2, 4), (9, 2, 3, 3), (9, 3, 4, 4), (9, 5, 5, 3)) AS g(game_id, room, gn, status),
               (SELECT now() - interval '1 hour' AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed;
        INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (14, 3, 1, 'a line of 14'), (9, 5, 1, 'a line of 9')
        """;

    /// <summary>
    /// Every round and chat line of the family, one text per row, in a fixed order; checked to hold the ten rounds and two lines. A row reads
    /// as its columns by name with the empty ones left out, so a column a later migration adds reads the same while it is empty (V803's slot
    /// cells); a value changed, a value emptied, or a new column filled still reads differently.
    /// </summary>
    private const string XocDiaRowsText =
        """
        SELECT CASE WHEN (SELECT count(*) FROM game.xocdia_round) = 10 AND (SELECT count(*) FROM game.xocdia_chat) = 2
                    THEN string_agg(line, E'\n' ORDER BY line) END
          FROM (SELECT 'round ' || jsonb_strip_nulls(to_jsonb(r))::text AS line FROM game.xocdia_round AS r
                UNION ALL SELECT 'chat ' || jsonb_strip_nulls(to_jsonb(c))::text FROM game.xocdia_chat AS c) AS all_rows
        """;

    private static async Task<bool> MigrateAsync(NpgsqlDataSource owner, Portal portal, IReadOnlyList<LineMigrations> lines, TimeProvider time, ILogger log)
    {
        var services = new ServiceCollection().AddSingleton(owner);
        services.AddDbContext<PlatformDbContext>(options => options.UseNpgsql(owner));
        LineMigrations.Register(services, lines);
        await using var provider = services.BuildServiceProvider();
        return await PlatformMigrator.MigrateAsync(provider, owner, portal, lines, time, log, Ct);
    }

    /// <summary>Every migration of the base stream, as EF Core orders them.</summary>
    private static List<string> BaseMigrations(NpgsqlDataSource owner)
    {
        using var context = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(owner).Options);
        return [.. context.Database.GetMigrations()];
    }

    private static async Task<List<string>> HistoryAsync(NpgsqlDataSource owner, string table)
    {
        await using var command = owner.CreateCommand($"""SELECT "MigrationId" FROM public."{table}" ORDER BY 1""");
        var applied = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            applied.Add(reader.GetString(0));
        }

        return applied;
    }

    /// <summary>
    /// Whether every row the base stream wrote to its history after <paramref name="after"/> is older than every row of the line's history:
    /// written by a transaction that began before (age counts transactions back from now). True only when there are both.
    /// </summary>
    private static Task<bool> BaseBeforeLineAsync(NpgsqlDataSource owner, string after) =>
        ScalarAsync<bool>(
            owner,
            $"""
             SELECT (SELECT min(age(xmin)) FROM public."{BaseHistory}" WHERE "MigrationId" > '{after}')
                    > (SELECT max(age(xmin)) FROM public."{Probe.HistoryTable}")
             """);

    private static Task<string> PublicTablesAsync(NpgsqlDataSource owner) =>
        ScalarAsync<string>(owner, "SELECT string_agg(tablename, ',' ORDER BY tablename) FROM pg_tables WHERE schemaname = 'public'");

    private static int Rows(PlatformFootprint footprint, string table) =>
        footprint.Facts.Keys.Count(key => key.StartsWith($"row|{table}|", StringComparison.Ordinal));

    private static List<KeyValuePair<string, string>> Sorted(PlatformFootprint footprint) =>
        [.. footprint.Facts.OrderBy(fact => fact.Key, StringComparer.Ordinal)];

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>A second line's context, for a stream of the same name as the probe's.</summary>
    private sealed class OtherProbeLineDbContext(DbContextOptions<OtherProbeLineDbContext> options) : DbContext(options);

    /// <summary>What the migrator logged, in order.</summary>
    private sealed class Lines : ILogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _written = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Written => [.. _written];

        public IReadOnlyList<string> Messages => [.. _written.Select(line => line.Message)];

        public IReadOnlyList<LogLevel> Levels => [.. _written.Select(line => line.Level)];

        /// <summary>The index of the first line that starts with <paramref name="start"/>; fails when none does.</summary>
        public int IndexOf(string start)
        {
            var messages = Messages;
            for (var i = 0; i < messages.Count; i++)
            {
                if (messages[i].StartsWith(start, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            Assert.Fail($"No line starts with '{start}':\n{string.Join('\n', messages)}");
            return -1;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _written.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>A clock for a run that must not wait: the migrator's pause between two attempts — its only timer — fails the run.</summary>
    private sealed class NoPause : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            throw new InvalidOperationException($"The migrator paused {dueTime} to try again: it gave way to a lock.");
    }

    /// <summary>A clock whose waits end when the test ends them (as LiveMigrationTests').</summary>
    private sealed class HeldClock : TimeProvider
    {
        private readonly Channel<HeldTimer> _timers = Channel.CreateUnbounded<HeldTimer>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new HeldTimer(callback, state, dueTime);
            _timers.Writer.TryWrite(timer);
            return timer;
        }

        /// <summary>The next wait asked of this clock, once it is asked.</summary>
        public async Task<HeldTimer> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            return await _timers.Reader.ReadAsync(timeout.Token);
        }
    }

    private sealed class HeldTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        public TimeSpan DueTime => dueTime;

        /// <summary>The wait is over.</summary>
        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
