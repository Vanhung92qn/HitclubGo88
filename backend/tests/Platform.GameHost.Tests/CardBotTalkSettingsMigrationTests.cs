using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1132 on a database as production's is when it comes, an owner's save on top (CLAUDE.md §4: a migration tried over the template alone proves
/// nothing): one version more, in which the ten card games' bots talk — but where the owner has already set a card game's chat —, every
/// other knob of every row exactly as it was, every rule of the hosts held; run again, it makes none.
/// </summary>
public sealed class CardBotTalkSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261229159000_TamHoaAdminVirtual";
    private const string V1132 = "20261229160000_CardBotTalkSettings";
    private const string Script = "V1132_card_bot_talk.sql";
    private const string CardGames = "(6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001)";

    private const string OtherKnobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_ten_card_games_bots_talk_but_where_the_owner_said_otherwise_and_no_other_knob_moves()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The owner's save: Liêng's bots told to be silent, and Phỏm's racers fewer.
                await ExecuteAsync(owner, """
                    WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
                         saved AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                                   SELECT v.version + 1, v.version, now() + interval '2 minutes', v.reserve, NULL, 'by hand'
                                     FROM game.bot_settings_version AS v JOIN newest ON v.version = newest.v
                                RETURNING version)
                    INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                                        per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                                        history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
                    SELECT saved.version, g.game_id, g.visible, g.seats_size, g.seats_stay, g.guests_size, g.guests_stay, g.day_permille,
                           CASE WHEN g.game_id = 2008 THEN 12 ELSE g.racers END,
                           g.per_desk_most, g.bet_percent, g.audience_peak,
                           CASE WHEN g.game_id = 2005 THEN false ELSE g.chat_on END,
                           CASE WHEN g.game_id = 2005 THEN 40 ELSE g.chat_per_hour END,
                           g.icon_permille, g.talk_unwatched,
                           g.history_lines, g.tip_every_seconds, g.tips_per_minute, g.top_on, g.leader_least, g.leader_most
                      FROM game.bot_game_settings AS g, newest, saved
                     WHERE g.version = newest.v
                    """);
                standing = await NewestAsync(owner);
                Assert.Equal(10L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN {CardGames}"));
                Assert.Equal(9L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN {CardGames} AND chat_on IS NULL"));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await NewestAsync(owner));

                // Every knob but the two of the chat, of every row; and the chat too of every row that is no card game's.
                string Rows(long version) => $"SELECT game_id, {OtherKnobs}, CASE WHEN game_id IN {CardGames} THEN NULL ELSE ROW(chat_on, chat_per_hour)::text END FROM game.bot_game_settings WHERE version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 60);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it, and reads nine tables' worth of talk and the owner's silence.
                var versions = (await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions;
                var version = versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                foreach (var game in new short[] { 6, 603, 604, 2001, 2002, 2004, 2007, 2008, 3001 })
                {
                    Assert.Equal(((bool?)true, (int?)90), (version.Games[game].ChatOn, version.Games[game].ChatPerHour));
                }

                Assert.Equal(((bool?)false, (int?)40), (version.Games[2005].ChatOn, version.Games[2005].ChatPerHour));
                Assert.Equal(12, version.Games[2008].Racers);

                // Asked again: none of them is without its switch.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await NewestAsync(owner));
            },
            end: V1132);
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
