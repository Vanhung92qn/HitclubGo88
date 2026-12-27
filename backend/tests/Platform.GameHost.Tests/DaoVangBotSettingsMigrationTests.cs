using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V881 over a database that has versions (CLAUDE.md §4): a version where game 607's row carries Đào Vàng's virtual people — the standing
/// guests whose names its "who is playing" list shows, the audience its count comes from, and its ranking's racers —, every other game as
/// the standing version holds it, and every rule of a host's held; a standing version whose 607 already shows anybody, none made; one it
/// would overfill, the migration stopping with nothing made (docs/cong/go88/HOP-DONG-DAO-VANG.md §9).
/// </summary>
public sealed class DaoVangBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228080000_DaoVang";
    private const string V881 = "20261228081000_DaoVangBotSettings";
    private const string Script = "V881_daovang_bot_settings.sql";

    private const string Knobs =
        "visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers, per_desk_most, bet_percent, audience_peak, " +
        "chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_gives_607_its_guests_its_audience_and_its_racers_and_keeps_every_other_game_as_it_was()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await NewestAsync(owner);
                // Nothing has given 607 a row: V995 ran before the game existed.
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 607"));
                Assert.Empty(await DryRunAsync(owner));
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                Assert.Equal(standing + 1, made);

                // Every other game: knob by knob, and the read saw more than a handful.
                var rows = $"SELECT game_id, ROW({Knobs})::text FROM game.bot_game_settings WHERE game_id <> 607 AND version = ";
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({rows}{standing} EXCEPT {rows}{made}) UNION ALL ({rows}{made} EXCEPT {rows}{standing})) AS changed"));
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made}") >= 20);

                // A host takes it: every rule holds, the names under half; 607's count comes from an audience of its own, and it has no chat.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                var row = version.Games[607];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        607, true, new CrowdPlace(0, 20), new CrowdPlace(80, 12), CrowdDay.Shared, 20, null, 80, 100, null, null, null, null, null,
                        null, null, true, 20_000_000, 60_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.True(CrowdDay.HasAudience(607));
                Assert.True(Placed(version.Crowd) <= 0.5, "607's names keep the version inside what a host takes");
            },
            end: V881);
    }

    [Fact]
    public async Task A_standing_version_whose_607_shows_anybody_gets_none_and_one_it_would_overfill_stops_the_migration()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The names a third of what they were: 607's version would take over half of them.
                await using (var connection = await owner.OpenConnectionAsync(Ct))
                await using (var transaction = await connection.BeginTransactionAsync(Ct))
                {
                    await HandSaveAsync(connection, "reserve / 3", with607: false);
                    var stop = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, EmbeddedSql.Read(Script)));
                    Assert.StartsWith("V881: with game 607 the seats and guests would take ", stop.MessageText, StringComparison.Ordinal);
                }

                await using (var connection = await owner.OpenConnectionAsync(Ct))
                {
                    edited = await HandSaveAsync(connection, "reserve", with607: true);
                }

                Assert.Equal([$"V881: the standing bot settings version {edited} gives game 607 its people already: none made"], await DryRunAsync(owner));
            },
            async owner => Assert.Equal(edited, await NewestAsync(owner)),
            end: V881);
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

    // A save as the admin page makes one, two minutes ahead: the newest version again, its names as given, with a row for 607 if asked.
    private static async Task<long> HandSaveAsync(NpgsqlConnection connection, string reserve, bool with607)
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
             WHERE version = {from} AND game_id <> 607
            """);
        if (with607)
        {
            // A version is never changed: 607 saved with guests of its own, as the admin page would save it.
            await RunAsync(
                connection,
                $"""
                INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers)
                SELECT {from + 1}, 607, true, 0, 20, 40, 15, day_permille, 0 FROM game.bot_game_settings WHERE version = {from} AND game_id = 100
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
