using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V931 on a database as production's is when it comes — every version before it made, Bát Môn's (V985) and Aviator Classic's (V990) among
/// them (CLAUDE.md §4: a migration tried over the template alone proves nothing): one version more, with Cò Quay Nga 611's row, every other
/// row as the standing version holds it — and every rule of the hosts held; over half the names, it stops with nothing made; run again, it
/// makes none.
/// </summary>
public sealed class RussianRouletteBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228130000_RussianRoulette";
    private const string V931 = "20261228131000_RussianRouletteBotSettings";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, " +
        "chat_per_hour, icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, " +
        "leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_611s_row_every_other_as_it_was_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");

                // The standing version is a real one — the check must have seen data (CLAUDE.md §4): the games before 611 are in it, and
                // 611 is not.
                Assert.Equal(
                    2L,
                    await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (601, 2506)"));
                Assert.Equal(
                    0L,
                    await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 611"));

                // A portal with fewer names: it stops, naming the share, and nothing is made.
                var few = EmbeddedSql.Read("V931_russianroulette_bot_settings.sql")
                    .Replace("SELECT v.reserve INTO standing_reserve", "SELECT 15000 INTO standing_reserve", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V931: with game 611 the seats and guests would take 0.", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
                Assert.Equal(
                    1L,
                    await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id = 611"));

                // Every knob of every other row, untouched.
                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 611 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 25);
                Assert.Equal(
                    0L,
                    await ScalarAsync<long>(
                        owner,
                        $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it.
                var version = (await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.True(CrowdDay.HasAudience(611));
                Assert.Superset(new HashSet<short> { 601, 611, 2009, 2012, 2100, 2506 }, version.Games.Keys.ToHashSet());
                var row = version.Games[611];
                Assert.Equal(
                    new BotGameSettings(
                        611, true, new CrowdPlace(0, 10), new CrowdPlace(120, 10), CrowdDay.Shared, 20, null, 80, 100, true, 600, null, true,
                        TopOn: true, LeaderLeast: 100_000_000, LeaderMost: 500_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(CrowdDay.Shared, row.Day);

                // Asked again: 611 has its row.
                await ExecuteAsync(owner, EmbeddedSql.Read("V931_russianroulette_bot_settings.sql"));
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            end: V931);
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
