using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V955 over a database that has versions (CLAUDE.md §4): a version where game 3012's row carries its table — Bầu Cua Bonus's guests and
/// their chat —, its racers and its top as V995 left them, every other game as the standing version holds it, and every rule of a host's
/// held; a standing version whose 3012 seats anybody, none made; one it would overfill, the migration stopping with nothing made
/// (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §4.1).
/// </summary>
public sealed class BauCuaBonusBotSettingsMigrationTests(PostgresFixture fixture)
{
    // The migration right before V955: any bot settings migration left between the two (V901, Number Game 609) would make a version
    // of its own, and the version this test counts would be two on from the standing one, not one.
    private const string JustBefore = "20261228160000_Witcher";
    private const string V955 = "20261228170000_BauCuaBonusBotSettings";
    private const string Script = "V955_baucua_bonus_bot_settings.sql";

    private const string Knobs =
        "visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers, per_desk_most, bet_percent, audience_peak, " +
        "chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_gives_3012_its_table_and_keeps_its_top_and_every_other_game_as_it_was_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await NewestAsync(owner);
                // V995 left 3012 a row with its racers and its top, and nobody at the table.
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 3012 AND seats_size + guests_size = 0 AND racers = 20"));
                Assert.Empty(await DryRunAsync(owner));
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                Assert.Equal(standing + 1, made);

                // Every other game: knob by knob, and the read saw more than a handful.
                var rows = $"SELECT game_id, ROW({Knobs})::text FROM game.bot_game_settings WHERE game_id <> 3012 AND version = ";
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({rows}{standing} EXCEPT {rows}{made}) UNION ALL ({rows}{made} EXCEPT {rows}{standing})) AS changed"));
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made}") >= 20);

                // A host takes it: every rule holds, the names under half; 3012's guests are its table's audience.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                var row = version.Games[3012];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        3012, true, new CrowdPlace(14, 14), new CrowdPlace(120, 10), CrowdDay.Shared, 20, null, 57, 100, true, 300, 20, true, 20, null, null, true, 50_000_000, 200_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.True(CrowdDay.HasAudience(3012));
                Assert.True(Placed(version.Crowd) <= 0.5, "3012's names keep the version inside what a host takes");
            },
            end: V955);
    }

    [Fact]
    public async Task A_standing_version_whose_3012_seats_anybody_gets_none_and_one_it_would_overfill_stops_the_migration()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The names a third of what they were: 3012's version would take over half of them.
                await using (var connection = await owner.OpenConnectionAsync(Ct))
                await using (var transaction = await connection.BeginTransactionAsync(Ct))
                {
                    await HandSaveAsync(connection, "reserve / 3", with3012: false);
                    var stop = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, EmbeddedSql.Read(Script)));
                    Assert.StartsWith("V955: with game 3012 the seats and guests would take ", stop.MessageText, StringComparison.Ordinal);
                }

                await using (var connection = await owner.OpenConnectionAsync(Ct))
                {
                    edited = await HandSaveAsync(connection, "reserve", with3012: true);
                }

                Assert.Equal([$"V955: the standing bot settings version {edited} gives game 3012 a table already: none made"], await DryRunAsync(owner));
            },
            async owner => Assert.Equal(edited, await NewestAsync(owner)),
            end: V955);
    }

    private static double Placed(CrowdUses crowd) => crowd.Uses.Sum(use => crowd.Share(use, CrowdUseKind.Seats) + crowd.Share(use, CrowdUseKind.Guests));

    // The script in a transaction rolled back: its NOTICEs.
    private static async Task<IReadOnlyList<string>> DryRunAsync(NpgsqlDataSource owner)
    {
        var notices = new List<string>();
        await using var connection = await owner.OpenConnectionAsync(Ct);
        connection.Notice += (_, e) => notices.Add(e.Notice.MessageText);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await RunAsync(connection, EmbeddedSql.Read(Script));
        await transaction.RollbackAsync(Ct);
        return notices;
    }

    // A save as the admin page makes one, two minutes ahead: the newest version again, its names as given, with a row for 3012 if asked.
    private static async Task<long> HandSaveAsync(NpgsqlConnection connection, string reserve, bool with3012)
    {
        await using var newest = new NpgsqlCommand("SELECT max(version) FROM game.bot_settings_version", connection);
        var from = (long)(await newest.ExecuteScalarAsync(Ct))!;
        await RunAsync(
            connection,
            $"""
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
            VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex'));
            INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
            SELECT {from + 1}, {from}, now() + interval '2 minutes', {reserve}, (SELECT max(id) FROM backoffice.admin_user), 'by hand'
              FROM game.bot_settings_version WHERE version = {from};
            INSERT INTO game.bot_game_settings (version, game_id, {Knobs})
            SELECT {from + 1}, game_id, {Knobs} FROM game.bot_game_settings
             WHERE version = {from}{(with3012 ? " AND game_id <> 3012" : string.Empty)}
            """);
        if (with3012)
        {
            // A version is never changed: 3012 copied over with a table of its own, as the admin page would save it.
            await RunAsync(
                connection,
                $"""
                INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers)
                SELECT {from + 1}, 3012, true, 8, 10, 40, 15, day_permille, racers FROM game.bot_game_settings WHERE version = {from} AND game_id = 3012
                """);
        }

        return from + 1;
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<long> NewestAsync(NpgsqlDataSource owner) => ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"No value: {sql}"));
    }
}
