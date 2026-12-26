using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V985 on a database as production's is when it comes, V981's version and V990's in it (V990 was deployed first; CLAUDE.md §4: a migration
/// tried over the template alone proves nothing): one version more, with Bát Môn 601's row, games 404, 415 and 501 with no seat and no guest,
/// every other row as the standing version holds it — and every rule of the hosts held; over half the names, it stops with nothing made; run
/// again, it makes none.
/// </summary>
public sealed class BatMonBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261227200100_BauCuaFourReelsBotSettings";
    private const string V985 = "20261227210000_BatMonBotSettings";

    private const string Knobs =
        "ROW(visible, seats_stay, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, " +
        "history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_601s_row_three_games_emptied_every_other_as_it_was_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                await ExecuteAsync(owner, EmbeddedSql.Read("V990_aviator_classic_bot_settings.sql"));
                standing = await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");
                Assert.Equal(2L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (2012, 2506)"));
                Assert.Equal(3L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (404, 415, 501) AND seats_size + guests_size > 0"));

                // A portal with fewer names: it stops, naming the share, and nothing is made.
                var few = EmbeddedSql.Read("V985_batmon_bot_settings.sql").Replace("SELECT v.reserve INTO standing_reserve", "SELECT 15000 INTO standing_reserve", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V985: with game 601 the seats and guests would take 0.", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id = 601"));
                Assert.Equal(3L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id IN (404, 415, 501) AND seats_size = 0 AND guests_size = 0"));

                // Every knob of every row but the three's capacities.
                string Rows(long version) => $"SELECT game_id, {Knobs}, CASE WHEN game_id IN (404, 415, 501) THEN 0 ELSE seats_size END, CASE WHEN game_id IN (404, 415, 501) THEN 0 ELSE guests_size END "
                    + $"FROM game.bot_game_settings WHERE game_id <> 601 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 25);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it.
                var version = (await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.True(CrowdDay.HasAudience(601));
                Assert.Superset(new HashSet<short> { 601, 2009, 2012, 2100, 2506 }, version.Games.Keys.ToHashSet());
                var row = version.Games[601];
                Assert.Equal(
                    new BotGameSettings(601, true, new CrowdPlace(0, 10), new CrowdPlace(600, 15), CrowdDay.Shared, 20, null, 85, 100, true, 720, null, true,
                        TopOn: true, LeaderLeast: 100_000_000, LeaderMost: 500_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(CrowdDay.Shared, row.Day);

                // Asked again: 601 has its row.
                await ExecuteAsync(owner, EmbeddedSql.Read("V985_batmon_bot_settings.sql"));
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            end: V985);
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
