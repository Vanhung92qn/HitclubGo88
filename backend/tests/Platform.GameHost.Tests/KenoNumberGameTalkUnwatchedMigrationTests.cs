using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1128 on a database with bot settings, an owner's save on top (CLAUDE.md §4: a migration tried over an empty one proves nothing): one
/// version more, in which the guests of Keno 2415 and Number Game 609 talk with nobody there, at 600 lines an hour or what the owner set above
/// it, and every other knob, of their own rows and of every other, is exactly as the owner left it; a host takes it, and no game of it that
/// chats waits for a listener; run again, it makes none.
/// </summary>
public sealed class KenoNumberGameTalkUnwatchedMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261229155000_LiveTaiXiuRankingRacers";
    private const string V1128 = "20261229156000_KenoNumberGameTalkUnwatched";
    private const string Script = "V1128_keno_number_game_talk_unwatched.sql";

    private const string OtherKnobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, " +
        "icon_permille, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_guests_of_both_games_talk_with_nobody_there_and_every_other_knob_is_as_the_owner_left_it()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The only two of the seeds that wait for a listener.
                Assert.Equal("609,2415", await ScalarAsync<string>(owner, $"SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.bot_game_settings WHERE version = {await NewestAsync(owner)} AND chat_on AND NOT talk_unwatched"));

                // The owner's save: Number Game's chat at 900 lines an hour, which the migration keeps, and Bầu Cua's guests.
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
                           CASE WHEN g.game_id = 2012 THEN 77 ELSE g.guests_size END, g.guests_stay, g.day_permille, g.racers,
                           g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on,
                           CASE WHEN g.game_id = 609 THEN 900 ELSE g.chat_per_hour END, g.icon_permille, g.talk_unwatched,
                           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
                      FROM game.bot_game_settings AS g, newest, saved
                     WHERE g.version = newest.v
                    """);
                standing = await NewestAsync(owner);
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await NewestAsync(owner));

                string Rows(long version, string knobs, string where) => $"SELECT game_id, {knobs} FROM game.bot_game_settings WHERE version = {version} AND {where}";
                async Task SameAsync(string knobs, string where, int least)
                {
                    var (was, now) = (Rows(standing, knobs, where), Rows(made, knobs, where));
                    Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({now}) AS r") >= least);
                    Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({was} EXCEPT {now}) UNION ALL ({now} EXCEPT {was})) AS moved"));
                }

                await SameAsync(OtherKnobs, "true", 60);
                await SameAsync("ROW(chat_per_hour, talk_unwatched)::text", "game_id NOT IN (609, 2415)", 58);

                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.Equal((true, 900), (version.Games[609].TalkUnwatched, version.Games[609].ChatPerHour));
                Assert.Equal((true, 600), (version.Games[2415].TalkUnwatched, version.Games[2415].ChatPerHour));
                Assert.Equal(77, version.Games[2012].Guests.Size);
                Assert.DoesNotContain(version.Games.Values, game => game.ChatOn == true && game.TalkUnwatched == false);

                // Asked again: neither waits for a listener.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await NewestAsync(owner));
            },
            end: V1128);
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
