using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V981 over a database that has versions (CLAUDE.md §4): a version with game 2012's row added — Bầu Cua's guests and their chat —, games
/// 12, 16, 422 and 427 kept with no seat and no guest, every other game as the standing version holds it, and every rule of a host's held;
/// a standing version with 2012's row already, none made; one it would overfill, the migration stopping with nothing made
/// (docs/cong/go88/HOP-DONG-BAU-CUA.md §4).
/// </summary>
public sealed class BauCuaFourReelsBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261227200000_BauCuaFourReelsJackpotSeed";
    private const string V981 = "20261227200100_BauCuaFourReelsBotSettings";
    private const string Script = "V981_baucua_four_reels_bot_settings.sql";

    // A row's knobs but its two capacities; and the whole of them.
    private const string ButSizes =
        "visible, seats_stay, guests_stay, day_permille, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, " +
        "talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most";

    private const string Knobs = "seats_size, guests_size, " + ButSizes;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2012s_row_and_the_four_gone_games_emptied_and_every_other_game_as_it_was_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await NewestAsync(owner);
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (12, 16, 422, 427) AND seats_size + guests_size > 0") > 0);
                Assert.Empty(await DryRunAsync(owner));
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                Assert.Equal(standing + 1, made);

                // The four: as they were but for their names. Every other game: knob by knob, and the read saw more than a handful.
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id IN (12, 16, 422, 427) AND seats_size + guests_size > 0"));
                await AssertSameAsync(owner, standing, made, ButSizes, "game_id <> 2012");
                await AssertSameAsync(owner, standing, made, Knobs, "game_id NOT IN (12, 16, 422, 427, 2012)");

                // A host takes it: every rule holds, the names under half; 2012's guests are its room's audience.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                var row = version.Games[2012];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        2012, true, new CrowdPlace(14, 14), new CrowdPlace(120, 10), CrowdDay.Shared, 20, null, 57, 100, true, 300, 20, true, 30, null, null, true, 15_000_000, 40_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.True(CrowdDay.HasAudience(2012));
                var before = read.Versions.Single(v => v.Version == standing);
                Assert.True(Placed(version.Crowd) < Placed(before.Crowd), "2012's names cost less than the four's gave back");
            },
            end: V981);
    }

    [Fact]
    public async Task A_standing_version_with_2012s_row_already_gets_none_and_one_it_would_overfill_stops_the_migration()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The names a third of what they were: 2012's version would take over half of them.
                await using (var connection = await owner.OpenConnectionAsync(Ct))
                await using (var transaction = await connection.BeginTransactionAsync(Ct))
                {
                    await HandSaveAsync(connection, "reserve / 3", with2012: false);
                    var stop = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, EmbeddedSql.Read(Script)));
                    Assert.StartsWith("V981: with game 2012 the seats and guests would take ", stop.MessageText, StringComparison.Ordinal);
                }

                await using (var connection = await owner.OpenConnectionAsync(Ct))
                {
                    edited = await HandSaveAsync(connection, "reserve", with2012: true);
                }

                Assert.Equal([$"V981: the standing bot settings version {edited} has a row for game 2012 already: none made"], await DryRunAsync(owner));
            },
            async owner => Assert.Equal(edited, await NewestAsync(owner)),
            end: V981);
    }

    private static double Placed(CrowdUses crowd) => crowd.Uses.Sum(use => crowd.Share(use, CrowdUseKind.Seats) + crowd.Share(use, CrowdUseKind.Guests));

    private static async Task AssertSameAsync(NpgsqlDataSource owner, long from, long to, string knobs, string games)
    {
        var rows = $"SELECT game_id, ROW({knobs})::text FROM game.bot_game_settings WHERE {games} AND version = ";
        Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({rows}{from} EXCEPT {rows}{to}) UNION ALL ({rows}{to} EXCEPT {rows}{from})) AS changed"));
        Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE {games} AND version = {to}") >= 20);
    }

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

    // A save as the admin page makes one, two minutes ahead: the newest version again, its names as given, with a row for 2012 if asked.
    private static async Task<long> HandSaveAsync(NpgsqlConnection connection, string reserve, bool with2012)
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
            SELECT {from + 1}, game_id, {Knobs} FROM game.bot_game_settings WHERE version = {from}
            """);
        if (with2012)
        {
            await RunAsync(
                connection,
                $"""
                INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers)
                SELECT {from + 1}, 2012, true, 8, 10, 40, 15, day_permille, 0 FROM game.bot_game_settings WHERE version = {from} AND game_id = 2100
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
