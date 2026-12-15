using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations.MigrationStreams;

/// <summary>
/// The check that a line's migration stream leaves the platform as it was (<see cref="PlatformFootprint"/>; docs/KE-HOACH-TAI-CAU-TRUC.md
/// §2.5): every way a line's migration could change the platform — whatever SQL does it — is reported, and what a line's game may do is not.
/// Each case runs in a transaction on a copy of the migrated database, the footprint taken before and after it inside that transaction, and
/// is rolled back.
/// </summary>
public sealed partial class PlatformFootprintTests(PostgresFixture fixture)
{
    /// <summary>The running stream's own history table in these cases.</summary>
    private const string OwnHistory = LineMigrations.HistoryTablePrefix + "probe";

    /// <summary>
    /// What a line's migration must not do, each with the change the check must report for it. <c>true</c>: the case changes a role, so it
    /// holds the cluster setup lock (<see cref="PostgresFixture.WithClusterSetupLockAsync"/>).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (string Sql, string Reported, bool Roles)> Leaks =
        new Dictionary<string, (string, string, bool)>(StringComparer.Ordinal)
        {
            ["a column of a ledger table"] = ("ALTER TABLE ledger.account ADD COLUMN probe integer", "added col|ledger.account|probe", false),
            ["a comment on a ledger table"] = ("COMMENT ON TABLE ledger.entry IS 'probe'", "changed rel|ledger.entry:", false),
            ["a grant on a ledger table"] = ("GRANT SELECT ON ledger.entry TO PUBLIC", "changed rel|ledger.entry:", false),
            ["a function in ledger"] = ("CREATE FUNCTION ledger.probe() RETURNS integer LANGUAGE sql AS 'SELECT 1'", "added fn|ledger.probe()", false),
            ["a setting of a ledger function, by EXECUTE"] = (
                """
                DO $$
                BEGIN
                    EXECUTE format('ALTER FUNCTION %s SET work_mem = ''64MB''',
                        (SELECT p.oid::regprocedure FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
                          WHERE n.nspname = 'ledger' AND p.prokind = 'f' ORDER BY p.proname LIMIT 1));
                END
                $$
                """,
                "changed fn|ledger.",
                false),
            ["a row of the closed list of account kinds"] = (
                "INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES (9901, 'probe', false, false)",
                "added row|ledger.account_kind|",
                false),
            ["a row of the closed list of transaction kinds"] = (
                "INSERT INTO ledger.transaction_kind (code, name) VALUES (9901, 'probe')", "added row|ledger.transaction_kind|", false),
            ["a row of the closed list of player kinds"] = (
                "INSERT INTO identity.player_kind (code, name) VALUES (9901, 'probe')", "added row|identity.player_kind|", false),
            ["a switch the base stream made, changed"] = (
                "UPDATE game.game_switch SET open = NOT open WHERE game_id = 2009", "removed row|game.game_switch|", false),
            ["a switch the base stream made, deleted"] = (
                "DELETE FROM game.game_switch WHERE game_id = 2400", "removed row|game.game_switch|", false),
            ["a column of the switch table"] = (
                "ALTER TABLE game.game_switch ADD COLUMN probe integer", "added col|game.game_switch|probe", false),
            ["an index on the switch table"] = (
                "CREATE INDEX probe_switch ON game.game_switch (changed_at)", "added idx|game.game_switch|probe_switch", false),
            ["a policy on the switch table"] = (
                "CREATE POLICY probe_switch ON game.game_switch USING (true)", "added pol|game.game_switch|probe_switch", false),
            ["an unclaimed game table, altered"] = (
                "ALTER TABLE game.baucua_round ADD COLUMN probe integer", "added col|game.baucua_round|probe", false),
            ["a table in ledger"] = ("CREATE TABLE ledger.probe (id integer PRIMARY KEY)", "added rel|ledger.probe", false),
            ["a table in public"] = ("CREATE TABLE public.probe_line_extra (id integer PRIMARY KEY)", "added rel|public.probe_line_extra", false),
            ["another stream's history table"] = (
                """CREATE TABLE public."__EFMigrationsHistory_other" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL)""",
                "added rel|public.__EFMigrationsHistory_other",
                false),
            ["a row of the base stream's history"] = (
                """INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('29991231000000_Probe', '10.0.12')""",
                "added row|public.__EFMigrationsHistory|",
                false),
            ["a grant on the game schema"] = ("GRANT USAGE ON SCHEMA game TO PUBLIC", "changed schema|game:", false),
            ["a schema"] = ("CREATE SCHEMA probe_line", "added schema|probe_line", false),
            ["a view in report"] = ("CREATE VIEW report.probe AS SELECT 1 AS one", "added rel|report.probe", false),
            ["a trigger on the player table"] = (
                """
                CREATE FUNCTION game.probe_player() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN NEW; END$$;
                CREATE TRIGGER probe_player BEFORE UPDATE ON identity.player FOR EACH ROW EXECUTE FUNCTION game.probe_player()
                """,
                "added trg|identity.player|probe_player",
                false),
            ["default privileges"] = (
                "ALTER DEFAULT PRIVILEGES IN SCHEMA game GRANT SELECT ON TABLES TO platform_app", "added defacl|", false),
            ["an event trigger"] = (
                """
                CREATE FUNCTION game.probe_ddl() RETURNS event_trigger LANGUAGE plpgsql AS $$BEGIN END$$;
                CREATE EVENT TRIGGER probe_ddl ON ddl_command_end EXECUTE FUNCTION game.probe_ddl()
                """,
                "added evt|probe_ddl",
                false),
            ["an extension, in game"] = ("CREATE EXTENSION citext SCHEMA game", "added ext|citext", false),
            ["a setting of the database"] = (
                "DO $$ BEGIN EXECUTE format('ALTER DATABASE %I SET work_mem = ''64MB''', current_database()); END $$",
                "added dbset|*",
                false),
            ["a setting of the runtime role"] = ("ALTER ROLE platform_app SET work_mem = '64MB'", "changed role|platform_app:", true),
            ["a member of the ledger's definer"] = (
                "CREATE ROLE probe_line_member NOLOGIN; GRANT ledger_definer TO probe_line_member",
                "added member|ledger_definer|probe_line_member|",
                true),
        };

    /// <summary>What a line's game may do: nothing of it is reported. The game table it claims, as <c>game.name</c>, when it claims one.</summary>
    private static readonly IReadOnlyDictionary<string, (string Sql, string[] Claimed, bool Roles)> Allowed =
        new Dictionary<string, (string, string[], bool)>(StringComparer.Ordinal)
        {
            ["a game table of the line's own, referencing the player"] = (
                """
                CREATE TABLE game.probe_line_round (
                    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    player_id bigint NOT NULL REFERENCES identity.player (id),
                    stake bigint NOT NULL CHECK (stake > 0));
                CREATE INDEX probe_line_round_player ON game.probe_line_round (player_id);
                GRANT SELECT, INSERT ON game.probe_line_round TO platform_app;
                COMMENT ON TABLE game.probe_line_round IS 'probe'
                """,
                [],
                false),
            ["a switch of the line's own"] = (
                "INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES (9901, false, now(), 'migration P001')", [], false),
            ["a game function of the line's own"] = (
                "CREATE FUNCTION game.probe_line_payout(stake bigint) RETURNS bigint LANGUAGE sql IMMUTABLE AS 'SELECT stake * 2'", [], false),
            ["the stream's own history table"] = (
                $"""
                CREATE TABLE public."{OwnHistory}" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
                INSERT INTO public."{OwnHistory}" ("MigrationId", "ProductVersion") VALUES ('20991201000000_ProbeLineRounds', '10.0.12')
                """,
                [],
                false),
            ["a claimed game table, altered"] = (
                "ALTER TABLE game.baucua_round ADD COLUMN probe integer", ["game.baucua_round"], false),
            ["a role of the line's own, on a table of its own"] = (
                """
                CREATE ROLE probe_line_reader NOLOGIN;
                CREATE TABLE game.probe_line_seen (id integer PRIMARY KEY);
                GRANT SELECT ON game.probe_line_seen TO probe_line_reader
                """,
                [],
                true),
        };

    public static TheoryData<string> LeakNames => [.. Leaks.Keys];

    public static TheoryData<string> AllowedNames => [.. Allowed.Keys];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(LeakNames))]
    public async Task What_a_line_must_not_change_is_reported(string leak)
    {
        var (sql, reported, roles) = Leaks[leak];

        var changes = await ChangesOfAsync(sql, [], roles);

        Assert.Contains(changes, change => change.StartsWith(reported, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(AllowedNames))]
    public async Task What_a_line_s_game_may_do_is_not_reported(string allowed)
    {
        var (sql, claimed, roles) = Allowed[allowed];

        var changes = await ChangesOfAsync(sql, claimed, roles);

        Assert.Empty(changes);
    }

    /// <summary>
    /// The check has seen the platform: every kind of fact a migrated database holds, the facts the cases above are about among them, every
    /// row of the switches and of the base stream's history, and every schema the base stream's SQL creates — a check that read nothing
    /// would report nothing too.
    /// </summary>
    [Fact]
    public async Task The_footprint_holds_the_whole_platform()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var footprint = await PlatformFootprint.TakeAsync(db.Admin, Ct);

        var keys = footprint.Facts.Keys.ToList();
        Assert.InRange(keys.Count, 5_000, int.MaxValue);
        foreach (var kind in new[] { "schema", "rel", "col", "con", "idx", "trg", "fn", "ext", "database", "role", "row" })
        {
            Assert.Contains(keys, key => key.StartsWith(kind + "|", StringComparison.Ordinal));
        }

        Assert.Contains("col|ledger.account|balance", keys);
        Assert.Contains("rel|public.__EFMigrationsHistory", keys);
        Assert.Contains("role|platform_app", keys);
        Assert.Contains("role|ledger_definer", keys);
        Assert.Contains(keys, key => key.StartsWith("row|ledger.account_kind|", StringComparison.Ordinal));
        Assert.Contains(keys, key => key.StartsWith("fn|ledger.", StringComparison.Ordinal));

        var switches = await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch");
        Assert.Equal(switches, keys.LongCount(key => key.StartsWith("row|game.game_switch|", StringComparison.Ordinal)));
        Assert.InRange(switches, 75, long.MaxValue);

        int migrations;
        await using (var context = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(db.Admin).Options))
        {
            migrations = context.Database.GetMigrations().Count();
        }

        Assert.Equal(migrations, keys.Count(key => key.StartsWith("row|public.__EFMigrationsHistory|", StringComparison.Ordinal)));

        var created = typeof(PlatformDbContext).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Platform.Infrastructure.Persistence.Sql.", StringComparison.Ordinal))
            .SelectMany(name => CreatedSchema().Matches(EmbeddedSql.Read(name["Platform.Infrastructure.Persistence.Sql.".Length..])))
            .Select(match => match.Groups[1].Value)
            .Append("public")
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("ledger", created);
        Assert.Contains(PlatformFootprint.GameSchema, created);
        Assert.Equal(created.Order(StringComparer.Ordinal), footprint.Schemas.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_claim_is_of_a_game_object_the_database_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var footprint = await PlatformFootprint.TakeAsync(db.Admin, Ct);

        Assert.Empty(PlatformFootprint.ChangesOfALine(footprint, footprint, OwnHistory, ["game.baucua_round"]));
        var outside = Assert.Throws<ArgumentException>(() => PlatformFootprint.ChangesOfALine(footprint, footprint, OwnHistory, ["ledger.account"]));
        Assert.Contains("ledger.account", outside.Message, StringComparison.Ordinal);
        var nothing = Assert.Throws<ArgumentException>(() => PlatformFootprint.ChangesOfALine(footprint, footprint, OwnHistory, ["game.probe_absent"]));
        Assert.Contains("game.probe_absent", nothing.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the check reports of <paramref name="sql"/> run on a copy of the migrated database, in a transaction rolled back after it; under
    /// the cluster setup lock when it changes roles.
    /// </summary>
    private async Task<IReadOnlyList<string>> ChangesOfAsync(string sql, IReadOnlyCollection<string> claimed, bool roles)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        IReadOnlyList<string> changes = [];
        async Task RunAsync()
        {
            await using var connection = await db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            var before = await PlatformFootprint.TakeAsync(connection, transaction, Ct);
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(Ct);
            }

            var after = await PlatformFootprint.TakeAsync(connection, transaction, Ct);
            await transaction.RollbackAsync(Ct);
            changes = PlatformFootprint.ChangesOfALine(before, after, OwnHistory, claimed);
        }

        if (roles)
        {
            await fixture.WithClusterSetupLockAsync(RunAsync);
        }
        else
        {
            await RunAsync();
        }

        return changes;
    }

    [GeneratedRegex(@"CREATE SCHEMA (?:IF NOT EXISTS )?([a-z_]+)")]
    private static partial Regex CreatedSchema();
}
