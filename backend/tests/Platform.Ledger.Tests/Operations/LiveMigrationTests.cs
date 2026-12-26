using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// Migrations applied beside the running game (review P5.6 round 2, M2-2 and D2-S3; docs/VAN-HANH.md): the migrator
/// waits for no lock longer than <see cref="LiveMigration.LockTimeout"/>, gives way to whoever holds it, and tries the
/// migration again — on real PostgreSQL, against sessions that hold what a migration needs. The pause between two
/// attempts is on a clock the test holds: nothing here waits for a real second but the server's own lock timeout.
/// </summary>
public sealed class LiveMigrationTests(PostgresFixture fixture)
{
    /// <summary>V008, the last migration before V009 (the position guards) and V010 (the lease's acquired_at).</summary>
    private const string BeforeTheGuards = "20261009200000_TaiXiuRanking";

    private const string Guards = "20261009220000_TaiXiuPositionGuards";

    /// <summary>V034: the player_label lookup and a nullable identity.player.label column (no rewrite), plus the admin role's grants.</summary>
    private const string PlayerLabel = "20261018140000_PlayerLabel";

    /// <summary>V035, after it: the lobby schema (history settings, mail, news) - new tables and grants, no running table rewritten.</summary>
    private const string LobbyAccount = "20261018210000_LobbyAccount";

    private const string CardTableCompaction = "20261125106000_CardTableCompaction";
    private const string CardRoundTableIndex = "20261125108000_CardRoundTableIndex";

    /// <summary>V225, after it (the lane's range 2026110716xxxx, after every stamp production had applied, 20261107152000 the newest): Hải Tặc - its pools and closed switch, rows of two reference tables; no lock a running round holds.</summary>
    private const string BigSlotHaiTac = "20261107160000_BigSlotHaiTac";

    /// <summary>V226, after it: Hải Tặc's chain on the live slot tables — columns with a constant default (no rewrite) and CHECKs NOT VALID (no scan) on game.slot_free_spin and game.slot_spin, grants, the free spins' guard replaced and its trigger made to fire on INSERT too; each table locked for an instant, in a spin's order.</summary>
    private const string BigSlotHaiTacChain = "20261107161000_BigSlotHaiTacChain";

    /// <summary>V227, after it: V226's checks validated (SHARE UPDATE EXCLUSIVE: the slots' writers go on).</summary>
    private const string BigSlotHaiTacChainValidate = "20261107162000_BigSlotHaiTacChainValidate";

    /// <summary>
    /// How long a run may take before it is taken for one that hangs. Not a measure of a migration: the runs that go to the end apply every
    /// migration there is, which took half a minute on a machine busy with other builds (27/12).
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);

    /// <summary>Every migration of the assembly, in stamp order, read from the migrations themselves: a new one is listed nowhere here.</summary>
    private static readonly IReadOnlyList<string> Migrations =
    [
        .. typeof(PlatformDbContext).Assembly.GetTypes()
            .Select(type => type.GetCustomAttribute<MigrationAttribute>()?.Id)
            .OfType<string>()
            .Order(StringComparer.Ordinal),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A session holds the lease table (any reader in a transaction does; a backup holds every table): V010, which
    /// alters it, cannot have its lock. It gives way within the lock timeout instead of queueing the game's statements
    /// behind it, and is applied at the next attempt, once the table is free. V009, before it, was applied by the first
    /// attempt and stays applied: EF Core commits each migration by itself, so a retry repeats only the one that gave way.
    /// </summary>
    [Fact]
    public async Task A_migration_gives_way_to_a_session_that_holds_its_table_and_is_applied_once_the_table_is_free()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await using var holder = await owner.OpenConnectionAsync(Ct);
            await using var held = await holder.BeginTransactionAsync(Ct);
            await ExecuteAsync(holder, held, "LOCK TABLE game.lease IN ACCESS SHARE MODE");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
            var pause = await clock.NextAsync();

            Assert.Equal(LiveMigration.Pause, pause.DueTime);
            var gaveWay = Assert.Single(log.Written);
            Assert.Equal(LogLevel.Warning, gaveWay.Level);
            Assert.Contains("attempt 1 of 60", gaveWay.Message, StringComparison.Ordinal);
            Assert.Contains(PostgresErrorCodes.LockNotAvailable, gaveWay.Message, StringComparison.Ordinal);
            Assert.Equal([Guards], await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.False(await LeaseHasAcquiredAtAsync(owner));

            await held.CommitAsync(Ct);
            pause.Fire();

            Assert.Equal(2, await applying.WaitAsync(Patience, Ct));
            Assert.Equal(StampedAfter(BeforeTheGuards), await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.True(await LeaseHasAcquiredAtAsync(owner));
            Assert.Single(log.Written);
        });
    }

    /// <summary>
    /// The review's sketch (M2-2): a close in flight has written its bets and is about to write its positions; V009
    /// guards the two tables in the other order — it holds game.round_player and waits for game.bet. Without a lock
    /// timeout the two wait for each other until PostgreSQL ends one of them (40P01). With it the migration has given
    /// way before any deadlock check runs: the close goes through whole, nobody is the victim of a deadlock, and the
    /// migration is applied at its next attempt.
    /// </summary>
    /// <remarks>
    /// Whether the close's second statement arrives while the migration still waits (half a second) is the machine's to
    /// say; what is asserted holds either way. Without the timeout it always arrives in time (the mutation).
    /// </remarks>
    [Fact]
    public async Task A_migration_that_meets_a_close_in_flight_gives_way_and_no_one_is_the_victim_of_a_deadlock()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await ExecuteAsync(
                owner,
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                VALUES (1, 1, 'bettor0001', 'bettorshow01', repeat('h', 20), 'wxyzab23', '1');
                INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                VALUES (100, 1, 50000, 15000, 200, 1000, now() - interval '1 minute', now() - interval '10 seconds');
                INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES (1, 1, 1, 5000, 1);
                INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES (gen_random_uuid(), 1, 1, 1, 1, 5000)
                """);
            await using var closing = await owner.OpenConnectionAsync(Ct);
            await using var close = await closing.BeginTransactionAsync(Ct);
            await ExecuteAsync(closing, close, "UPDATE game.bet SET refund = 5000 WHERE round_id = 1");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
            // Until the migration waits for game.bet — holding game.round_player by then — or has already given way.
            await WaitUntilAsync(async () => log.Written.Count > 0 || await SomeoneWaitsForAsync(owner, "game.bet"));
            await ExecuteAsync(closing, close, "UPDATE game.round_player SET refund = 5000, payout = 0, rake = 0 WHERE round_id = 1");
            await close.CommitAsync(Ct);
            (await clock.NextAsync()).Fire();

            Assert.Equal(2, await applying.WaitAsync(Patience, Ct));
            var gaveWay = Assert.Single(log.Written);
            Assert.Contains(PostgresErrorCodes.LockNotAvailable, gaveWay.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(PostgresErrorCodes.DeadlockDetected, gaveWay.Message, StringComparison.Ordinal);
            Assert.Equal(StampedAfter(BeforeTheGuards), await AppliedAfterAsync(owner, BeforeTheGuards));
            Assert.Equal(5_000L, await ScalarAsync<long>(owner, "SELECT refund FROM game.round_player WHERE round_id = 1"));
            Assert.Equal(5_000L, await ScalarAsync<long>(owner, "SELECT refund FROM game.bet WHERE round_id = 1"));
        });
    }

    /// <summary>
    /// Most deploys bring no migration. Such a run asks for no lock at all — not even the history table's, which EF Core
    /// takes before it looks for work: here a session holds that table as a backup does, and the migrator is done at
    /// once, with nothing to give way to.
    /// </summary>
    [Fact]
    public async Task With_nothing_to_apply_the_migrator_asks_for_no_lock_and_a_backup_does_not_hold_it_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backup = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await backup.BeginTransactionAsync(Ct);
        await ExecuteAsync(backup, held, """LOCK TABLE "__EFMigrationsHistory" IN ACCESS SHARE MODE""");
        var clock = new HeldClock();
        var log = new Lines();
        await using var services = Migrator(db.Admin);

        var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct);
        var pausing = clock.NextAsync();

        Assert.Same(applying, await Task.WhenAny(applying, pausing));
        Assert.Equal(0, await applying);
        Assert.Empty(log.Written);
    }

    /// <summary>
    /// What holds a lock for minutes — a backup, a session somebody left open — is not waited for: after its attempts
    /// the migrator fails, and its message says what happened, how to find the session, and what to do. Here the history
    /// table is held, as by a backup: every attempt gives way there, before any table of the game is asked for, and
    /// nothing is applied.
    /// </summary>
    [Fact]
    public async Task A_migration_that_keeps_giving_way_fails_after_its_attempts_and_says_what_to_do()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            await using var backup = await owner.OpenConnectionAsync(Ct);
            await using var held = await backup.BeginTransactionAsync(Ct);
            await ExecuteAsync(backup, held, """LOCK TABLE "__EFMigrationsHistory" IN ACCESS SHARE MODE""");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, attempts: 3, Ct);
            (await clock.NextAsync()).Fire();
            (await clock.NextAsync()).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Contains("gave way 3 times", failure.Message, StringComparison.Ordinal);
            Assert.Contains("pg_dump", failure.Message, StringComparison.Ordinal);
            Assert.Contains("pg_stat_activity", failure.Message, StringComparison.Ordinal);
            Assert.Contains("deploy again", failure.Message, StringComparison.Ordinal);
            // True since the rollout runs the migrator alone, before any service is recreated (deploy/scripts/rollout.sh;
            // review P5.6 round 3, M3-1): the operator is told that nothing is down. This line pins the WORDS. That they
            // are true is the rollout's order: tools/test_rollout.py holds the order of its commands, and the staging
            // drill showed it on real Compose (tools/vps.sh migrator-drill, main 20e5709: 7 of 7; --old-order failing
            // exactly its three checks) — review P5.6 round 4, M4-9.
            Assert.EndsWith("The services that were running go on running on the schema they know.", failure.Message, StringComparison.Ordinal);
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Equal(2, log.Written.Count);
            Assert.Empty(await AppliedAfterAsync(owner, BeforeTheGuards));
        });
    }

    /// <summary>
    /// V507 and V508 build their indexes CONCURRENTLY — the platform's first migrations outside a transaction: EF Core commits what came
    /// before, sends each statement as a command of its own, then writes the history row. A build waits for every transaction older than
    /// it — a reconciliation's snapshot lives about a minute — and gives way under the lock timeout, its index left INVALID; the attempts
    /// given up, nothing is recorded. The snapshot gone, the next run takes the INVALID index away (DROP INDEX CONCURRENTLY IF EXISTS) and
    /// builds it: one index of its name, valid and ready, and both migrations recorded.
    /// </summary>
    [Fact]
    public async Task An_index_built_concurrently_gives_way_to_an_old_snapshot_and_the_next_run_builds_it()
    {
        await fixture.WithMigrationsPendingAfterAsync(CardTableCompaction, async owner =>
        {
            await using var reconciliation = await owner.OpenConnectionAsync(Ct);
            await using var snapshot = await reconciliation.BeginTransactionAsync(IsolationLevel.RepeatableRead, Ct);
            await ExecuteAsync(reconciliation, snapshot, "SELECT count(*) FROM game.card_game");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, attempts: 2, Ct);
            (await clock.NextAsync()).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Contains("gave way 2 times", failure.Message, StringComparison.Ordinal);
            Assert.Empty(await AppliedAfterAsync(owner, CardTableCompaction));
            Assert.Equal("ix_card_seat_table valid false", await IndexesAsync(owner));

            await snapshot.CommitAsync(Ct);

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), new HeldClock(), new Lines(), Ct).WaitAsync(Patience, Ct));
            Assert.Equal(StampedAfter(CardTableCompaction), await AppliedAfterAsync(owner, CardTableCompaction));
            Assert.Equal("ix_card_round_table valid true ready true, ix_card_seat_table valid true ready true", await IndexesAsync(owner));
        });
    }

    /// <summary>
    /// V509 replaces ledger.compact_rounds, and a call of it that began before the replacement commits runs on to its end on the old body:
    /// a batch that would delete its pops uncopied. So V509 first takes the compactor's advisory lock (LedgerCompactor.LockKey), which a
    /// run holds from before its first batch to after its last: while one runs, the migration gives way under its lock timeout, nothing
    /// created and nothing recorded; the run over, the next run of the migrator applies it.
    /// </summary>
    [Fact]
    public async Task The_kept_pops_migration_gives_way_to_a_compaction_run_then_applies()
    {
        await fixture.WithMigrationsPendingAfterAsync(CardRoundTableIndex, async owner =>
        {
            await using var run = await owner.OpenConnectionAsync(Ct);
            await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", run))
            {
                await hold.ExecuteNonQueryAsync(Ct);
            }

            var clock = new HeldClock();
            await using var services = Migrator(owner);
            var applying = LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, new Lines(), attempts: 2, Ct);

            // The migrator pauses after its first attempt gave way — unless that attempt applied V509 under the run's nose.
            var pause = clock.NextAsync();
            Assert.True(
                await Task.WhenAny(applying, pause).WaitAsync(Patience, Ct) == pause,
                "V509 applied while a compaction run held the compactor's lock (COMPACT1): it must give way to the run.");
            (await pause).Fire();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying.WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, LiveMigration.GaveWay(failure)?.SqlState);
            Assert.Contains("gave way 2 times", failure.Message, StringComparison.Ordinal);
            Assert.Empty(await AppliedAfterAsync(owner, CardRoundTableIndex));
            Assert.True(await ScalarAsync<bool>(owner, "SELECT to_regclass('game.slot_pop_kept') IS NULL"));

            await using (var release = new NpgsqlCommand($"SELECT pg_advisory_unlock({LedgerCompactor.LockKey})", run))
            {
                Assert.True((bool)(await release.ExecuteScalarAsync(Ct))!);
            }

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), new HeldClock(), new Lines(), Ct).WaitAsync(Patience, Ct));
            Assert.Equal(StampedAfter(CardRoundTableIndex), await AppliedAfterAsync(owner, CardRoundTableIndex));
            Assert.False(await ScalarAsync<bool>(owner, "SELECT to_regclass('game.slot_pop_kept') IS NULL"));
        });
    }

    /// <summary>Every index of the two names, as "name valid … ready …" — what a build that gave way left, and how many.</summary>
    private static Task<string> IndexesAsync(NpgsqlDataSource owner) => ScalarAsync<string>(
        owner,
        """
        SELECT coalesce(string_agg(c.relname || ' valid ' || i.indisvalid || CASE WHEN i.indisvalid THEN ' ready ' || i.indisready ELSE '' END,
                                   ', ' ORDER BY c.relname), '')
          FROM pg_index AS i
          JOIN pg_class AS c ON c.oid = i.indexrelid
         WHERE c.relname IN ('ix_card_seat_table', 'ix_card_round_table')
        """);

    /// <summary>
    /// Both index migrations are the same two statements, each a command of its own: what a build that gave way left taken away,
    /// then the build (the test above runs V507's through the migrator).
    /// </summary>
    [Theory]
    [InlineData("V507_card_seat_table_index.sql", "ix_card_seat_table", "game.card_seat")]
    [InlineData("V508_card_round_table_index.sql", "ix_card_round_table", "game.card_round")]
    public void An_index_migration_takes_away_what_a_build_that_gave_way_left_then_builds(string file, string index, string table) =>
        Assert.Equal(
            new[] { $"DROP INDEX CONCURRENTLY IF EXISTS game.{index};", $"CREATE INDEX CONCURRENTLY {index} ON {table} (table_id);" },
            EmbeddedSql.ReadStatements(file).Select(statement => string.Join(
                ' ', statement.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)).Select(line => line.Trim()).Where(line => line.Length > 0))));

    /// <summary>
    /// What is tried again: a lock that could not be had and a deadlock lost, wherever in what was thrown — and nothing
    /// else: a migration that fails for its own reasons fails at once.
    /// </summary>
    [Theory]
    [InlineData(PostgresErrorCodes.LockNotAvailable, true)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    [InlineData(PostgresErrorCodes.QueryCanceled, false)]
    [InlineData(PostgresErrorCodes.UndefinedTable, false)]
    [InlineData(PostgresErrorCodes.InsufficientPrivilege, false)]
    public void Only_a_lock_not_had_and_a_deadlock_lost_are_tried_again(string sqlState, bool again)
    {
        var raised = new PostgresException("as the server says it", "ERROR", "ERROR", sqlState);

        Assert.Equal(again ? raised : null, LiveMigration.GaveWay(raised));
        Assert.Equal(again ? raised : null, LiveMigration.GaveWay(new InvalidOperationException("around it", new DbUpdateException("and again", raised))));
        Assert.Null(LiveMigration.GaveWay(new TimeoutException("no PostgreSQL answer at all")));
    }

    /// <summary>
    /// A migration that fails for another reason is not tried again: the failure reaches the caller as it is, at the
    /// first attempt.
    /// </summary>
    [Fact]
    public async Task A_migration_that_fails_for_another_reason_fails_at_once()
    {
        await fixture.WithMigrationsPendingAfterAsync(BeforeTheGuards, async owner =>
        {
            // V010 adds a column that is there already.
            await ExecuteAsync(owner, "ALTER TABLE game.lease ADD COLUMN acquired_at timestamptz");
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            var failure = await Assert.ThrowsAsync<PostgresException>(
                () => LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

            Assert.Equal(PostgresErrorCodes.DuplicateColumn, failure.SqlState);
            Assert.Empty(log.Written);
            Assert.Equal([Guards], await AppliedAfterAsync(owner, BeforeTheGuards));
        });
    }

    /// <summary>
    /// A migration stamped BEFORE one production has already applied is pending all the same, and applied: V035 (the lobby,
    /// 20261018210000) reached main after V036 (20261018220000) was live. EF Core's pending list is every migration of the
    /// assembly the history table lacks — not those after the newest applied — and MigrateAsync applies them in stamp order.
    /// Shown on the state production was in: every migration applied but V035.
    /// </summary>
    [Fact]
    public async Task A_migration_stamped_before_one_already_applied_is_still_pending_and_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.Admin, $"""DROP SCHEMA lobby CASCADE; DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = '{LobbyAccount}'""");
        Assert.False(await ScalarAsync<bool>(db.Admin, "SELECT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'lobby')"));
        Assert.Equal(StampedAfter(PlayerLabel).Where(id => id != LobbyAccount), await AppliedAfterAsync(db.Admin, PlayerLabel));
        var clock = new HeldClock();
        var log = new Lines();
        await using var services = Migrator(db.Admin);
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.Equal([LobbyAccount], await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.GetPendingMigrationsAsync(Ct));
        }

        Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

        Assert.Equal(StampedAfter(PlayerLabel), await AppliedAfterAsync(db.Admin, PlayerLabel));
        Assert.True(await ScalarAsync<bool>(db.Admin, "SELECT has_table_privilege('platform_app', 'lobby.mail', 'SELECT')"));
        Assert.Empty(log.Written);
    }

    /// <summary>
    /// Hải Tặc's chain joins the two tables every slot writes all day (V226, V227; lead 2026-11-07). A column added with a constant
    /// default and a CHECK added NOT VALID rewrite nothing: each table keeps the file it had. V227 then validates both checks in a
    /// transaction of its own, so its scan holds SHARE UPDATE EXCLUSIVE alone (V059 is the same half of V050).
    /// </summary>
    [Fact]
    public async Task Hai_tacs_chain_joins_the_live_slot_tables_without_rewriting_them()
    {
        await fixture.WithMigrationsPendingAfterAsync(BigSlotHaiTac, async owner =>
        {
            const string Files = "SELECT pg_relation_filenode('game.slot_spin')::bigint || ':' || pg_relation_filenode('game.slot_free_spin')::bigint";
            var before = await ScalarAsync<string>(owner, Files);
            var clock = new HeldClock();
            var log = new Lines();
            await using var services = Migrator(owner);

            Assert.Equal(1, await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), clock, log, Ct).WaitAsync(Patience, Ct));

            Assert.Equal([BigSlotHaiTacChain, BigSlotHaiTacChainValidate], (await AppliedAfterAsync(owner, BigSlotHaiTac)).Take(2));
            Assert.Equal(before, await ScalarAsync<string>(owner, Files));
            Assert.Equal(
                "ck_slot_free_spin_chain:t,ck_slot_spin_chain:t",
                await ScalarAsync<string>(
                    owner,
                    "SELECT string_agg(conname || ':' || CASE WHEN convalidated THEN 't' ELSE 'f' END, ',' ORDER BY conname) FROM pg_constraint WHERE conname IN ('ck_slot_free_spin_chain', 'ck_slot_spin_chain')"));
            Assert.Empty(log.Written);
        });
    }

    /// <summary>The migrator's services, as its host builds them: one context per scope, over the owner's connections.</summary>
    private static ServiceProvider Migrator(NpgsqlDataSource owner) =>
        new ServiceCollection().AddDbContext<PlatformDbContext>(options => options.UseNpgsql(owner)).BuildServiceProvider();

    /// <summary>What a database that stopped at <paramref name="migration"/> lacks: every migration stamped after it, in order.</summary>
    private static IEnumerable<string> StampedAfter(string migration) => Migrations.Where(id => string.CompareOrdinal(id, migration) > 0);

    private static async Task<List<string>> AppliedAfterAsync(NpgsqlDataSource owner, string migration)
    {
        await using var command = owner.CreateCommand("""SELECT "MigrationId" FROM "__EFMigrationsHistory" WHERE "MigrationId" > $1 ORDER BY 1""");
        command.Parameters.Add(new NpgsqlParameter { Value = migration });
        var applied = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            applied.Add(reader.GetString(0));
        }

        return applied;
    }

    private static Task<bool> LeaseHasAcquiredAtAsync(NpgsqlDataSource owner) => ScalarAsync<bool>(
        owner,
        "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'lease' AND column_name = 'acquired_at')");

    /// <summary>Whether a session of this database waits for a lock on <paramref name="table"/>.</summary>
    private static Task<bool> SomeoneWaitsForAsync(NpgsqlDataSource owner, string table) => ScalarAsync<bool>(
        owner,
        $"""
        SELECT EXISTS (SELECT 1 FROM pg_locks AS l
                        WHERE NOT l.granted AND l.relation = '{table}'::regclass
                          AND l.database = (SELECT d.oid FROM pg_database AS d WHERE d.datname = current_database()))
        """);

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> there)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        while (!await there())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    /// <summary>The migrator's lines.</summary>
    private sealed class Lines : ILogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _written = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Written => [.. _written];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _written.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>
    /// A clock whose waits end when the test ends them: every timer set on it — the migrator's pause between two attempts
    /// is the only one — is handed to the test, with the time it was set for.
    /// </summary>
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
