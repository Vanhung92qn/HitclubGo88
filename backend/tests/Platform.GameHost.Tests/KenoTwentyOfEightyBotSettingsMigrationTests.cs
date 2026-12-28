using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1126 on a database as production's is when it comes — every bot settings version before it applied, and an owner's save on top of
/// them, so the migration copies what the admin page left and not the seed (CLAUDE.md §4: a migration tried over the template alone
/// proves nothing): one version more, with Keno 2415's row and every other row exactly as the standing version holds it,
/// every rule of a host held; over half the names it stops with nothing made; run again, it makes none.
/// </summary>
public sealed class KenoTwentyOfEightyBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261229151000_Aztec";
    private const string V1126 = "20261229154000_KenoTwentyOfEightyBotSettings";
    private const string Script = "V1126_keno_twenty_of_eighty_bot_settings.sql";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2415s_row_every_other_as_the_owner_left_it_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // An owner's save on the admin page (Bầu Cua's guests changed by hand): V1126 must copy THAT, not the seed.
                await ExecuteAsync(
                    owner,
                    "INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret) VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex'))");
                await SaveAsync(owner, bauCuaGuests: 77);
                standing = await NewestAsync(owner);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 2415"));

                // A portal with fewer names: it stops, naming the share, and nothing is made.
                var few = EmbeddedSql.Read(Script)
                    .Replace("SELECT v.reserve INTO standing_reserve", "SELECT 15000 INTO standing_reserve", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V1126: with game 2415 the seats and guests would take 0.", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await NewestAsync(owner));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await NewestAsync(owner));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id = 2415"));

                // Every knob of every other row, unchanged: nothing is given back for 2415's places.
                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 2415 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 26);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));
                Assert.Equal(77, await ScalarAsync<int>(owner, $"SELECT guests_size FROM game.bot_game_settings WHERE version = {made} AND game_id = 2012"));

                // A host takes it: 2415's places fit within the names a host allows (CrowdUses.MostPlaced), and its guests scale by the day.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.True(CrowdDay.HasAudience(2415));
                Assert.Equal(version.Reserve, read.Versions.Single(v => v.Version == standing).Reserve);

                // 40 × 20 ÷ 10 = 80 names of the 24,750 that are not the big ones.
                Assert.InRange(version.Crowd.Share(version.Crowd.Of(2415)!, CrowdUseKind.Guests), 0.0031, 0.0034);
                Assert.Equal(0, version.Crowd.Share(version.Crowd.Of(2415)!, CrowdUseKind.Seats));

                var row = version.Games[2415];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        2415, true, new CrowdPlace(0, 10), new CrowdPlace(40, 10), CrowdDay.Shared, 0, null, 25, 100, true, 240, null, false,
                        HistoryLines: 14),
                    row with { Day = CrowdDay.Shared });

                // Asked again, over a version that has the row: none made.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await NewestAsync(owner));
            },
            end: V1126);
    }

    // A save as the admin page makes one: the next of the newest, a copy of its rows but Bầu Cua's guests, two minutes ahead, by the admin.
    private static Task SaveAsync(NpgsqlDataSource owner, int bauCuaGuests) => ExecuteAsync(
        owner,
        $"""
        WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
             saved AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                       SELECT v.version + 1, v.version, now() + interval '2 minutes', v.reserve, (SELECT max(id) FROM backoffice.admin_user), 'by hand'
                         FROM game.bot_settings_version AS v JOIN newest ON v.version = newest.v
                    RETURNING version)
        INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                            per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                            history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
        SELECT saved.version, g.game_id, g.visible, g.seats_size, g.seats_stay,
               CASE WHEN g.game_id = 2012 THEN {bauCuaGuests} ELSE g.guests_size END, g.guests_stay, g.day_permille, g.racers,
               g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
               g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
          FROM game.bot_game_settings AS g, newest, saved
         WHERE g.version = newest.v
        """);

    private static async Task<long> NewestAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand("SELECT max(version) FROM game.bot_settings_version");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"No value: {sql}"));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
