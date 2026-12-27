using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V921 on a database as production's is when it comes — V981's version, V985's, V990's and V845's in it, every one applied before Hắc Hồng's
/// own V920 (CLAUDE.md §4: a migration tried over the template alone proves nothing): one version more, with Hắc Hồng 610's row and every other
/// row exactly as the standing version holds it — and every rule of the hosts held; over half the names, it stops with nothing made; run again,
/// it makes none.
/// </summary>
public sealed class HacHongBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228120000_HacHong";
    private const string V921 = "20261228121000_HacHongBotSettings";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_610s_row_every_other_as_it_was_and_holds_every_rule()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");
                Assert.Equal(
                    4L,
                    await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (601, 2012, 2303, 2506)"));
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 610"));

                // A portal with fewer names: it stops, naming the share, and nothing is made.
                var few = EmbeddedSql.Read("V921_hachong_bot_settings.sql")
                    .Replace("SELECT v.reserve INTO standing_reserve", "SELECT 15000 INTO standing_reserve", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V921: with game 610 the seats and guests would take 0.", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {made} AND game_id = 610"));

                // Every knob of every other row, unchanged: nothing is given back for 610's places.
                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 610 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 25);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it: 610's places fit within the names a host allows (CrowdUses.MostPlaced), and its guests scale by the shared day.
                var version = (await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.True(CrowdDay.HasAudience(610));
                Assert.Superset(new HashSet<short> { 601, 610, 2012, 2303, 2506 }, version.Games.Keys.ToHashSet());
                var row = version.Games[610];
                Assert.Equal(
                    new BotGameSettings(610, true, new CrowdPlace(0, 10), new CrowdPlace(600, 15), CrowdDay.Shared, 20, null, 80, 100, true, 600, null, true,
                        TopOn: true, LeaderLeast: 100_000_000, LeaderMost: 500_000_000),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(CrowdDay.Shared, row.Day);

                // Asked again: 610 has its row.
                await ExecuteAsync(owner, EmbeddedSql.Read("V921_hachong_bot_settings.sql"));
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            end: V921);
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
