using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1130 on a database as production's is when it comes, an owner's save on top (CLAUDE.md §4: a migration tried over the template alone proves
/// nothing): one version more, in which Tam Hoa 602 has guests who bet and talk, its racers, its top and its day as they were, and every other
/// row exactly as the owner left it; every rule of the hosts held; over half the names, it stops with nothing made; run again, it makes none.
/// </summary>
public sealed class TamHoaBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261229157000_Cc30SlotVirtualBoards";
    private const string V1130 = "20261229158000_TamHoaBotSettings";
    private const string Script = "V1130_tamhoa_bot_settings.sql";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tam_hoa_has_guests_who_bet_and_talk_every_other_row_is_as_the_owner_left_it_and_every_rule_is_held()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The owner's save: thirty of Tam Hoa's racers, and Bầu Cua's guests.
                await ExecuteAsync(owner, """
                    WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
                         saved AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                                   SELECT v.version + 1, v.version, now() + interval '2 minutes', v.reserve, NULL, 'by hand'
                                     FROM game.bot_settings_version AS v JOIN newest ON v.version = newest.v
                                RETURNING version)
                    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
                    SELECT saved.version, g.game_id, g.visible, g.seats_size, g.seats_stay,
                           CASE WHEN g.game_id = 2012 THEN 77 ELSE g.guests_size END, g.guests_stay, g.day_permille,
                           CASE WHEN g.game_id = 602 THEN 30 ELSE g.racers END,
                           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on, g.chat_per_hour, g.icon_permille, g.talk_unwatched,
                           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
                      FROM game.bot_game_settings AS g, newest, saved
                     WHERE g.version = newest.v
                    """);
                standing = await NewestAsync(owner);
                Assert.Equal(0, await ScalarAsync<int>(owner, $"SELECT guests_size FROM game.bot_game_settings WHERE version = {standing} AND game_id = 602"));

                // A portal with fewer names: it stops, naming the share, and nothing is made.
                var few = EmbeddedSql.Read(Script)
                    .Replace("SELECT v.reserve INTO standing_reserve", "SELECT 15000 INTO standing_reserve", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V1130: with game 602 the seats and guests would take 0.", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await NewestAsync(owner));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await NewestAsync(owner));

                // Every knob of every other row, unchanged.
                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 602 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 60);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it: 602's places fit within the names a host allows (CrowdUses.MostPlaced), and its guests scale by its day.
                var versions = (await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions;
                var version = versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.True(CrowdDay.HasAudience(602));
                var row = version.Games[602];
                Assert.Equal(
                    (true, new CrowdPlace(300, 15), 30L, (short)85, 100, true, 600, true),
                    (row.Visible, row.Guests, row.Racers, row.BetPercent!.Value, row.AudiencePeak!.Value, row.ChatOn!.Value, row.ChatPerHour!.Value, row.TalkUnwatched!.Value));
                var before = versions.Single(v => v.Version == standing).Games[602];
                Assert.Equal((before.TopOn, before.LeaderLeast, before.LeaderMost, before.Seats), (row.TopOn, row.LeaderLeast, row.LeaderMost, row.Seats));
                Assert.Equal(before.Day, row.Day);

                // Asked again: 602 has its guests.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await NewestAsync(owner));
            },
            end: V1130);
    }

    private static Task<long> NewestAsync(NpgsqlDataSource owner) => ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");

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
