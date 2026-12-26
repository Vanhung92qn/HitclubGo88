using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V990 on a database whose standing version is one the owner saved on the admin page, a cancelled one after it (CLAUDE.md §4): a version
/// with game 2506's row, games 303, 506, 507 and 508 without a seat or a guest, every other row as the standing version holds it, and
/// every rule of a host held; run again, or over a version that has the row, nothing.
/// </summary>
public sealed class AviatorClassicBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261227200100_BauCuaFourReelsBotSettings";
    private const string V990 = "20261227220000_AviatorClassicBotSettings";
    private const string Script = "V990_aviator_classic_bot_settings.sql";
    private static readonly long[] Emptied = [303, 506, 507, 508];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2506s_row_and_the_four_retired_games_emptied_and_every_other_game_as_the_owner_left_it()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // The owner's save (Sicbo's guests changed by hand), then one cancelled: V990 goes on from the last but copies the owner's.
                await ExecuteAsync(
                    owner,
                    "INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret) VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex'))");
                await SaveAsync(owner, sicboGuests: 77);
                standing = await NewestAsync(owner);
                await SaveAsync(owner, sicboGuests: 55);
                await ExecuteAsync(owner, "INSERT INTO game.bot_settings_cancel (version, cancelled_by) SELECT max(version), (SELECT max(id) FROM backoffice.admin_user) FROM game.bot_settings_version");
            },
            async owner =>
            {
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var before = read.Versions.Single(version => version.Version == standing);
                var made = read.Versions[^1];
                Assert.Equal((standing + 2, standing + 1, before.Reserve), (made.Version, made.BaseVersion, made.Reserve));

                // Every host takes it: 2506 has a peak in CrowdDay.SeedPeak, and the names go round.
                Assert.Empty(made.Problems());
                Assert.True(Placed(made.Crowd) < Placed(before.Crowd), $"{Placed(made.Crowd)} of the names after, {Placed(before.Crowd)} before");
                Assert.InRange(made.Crowd.Share(made.Crowd.Of(2506)!, CrowdUseKind.Seats) + made.Crowd.Share(made.Crowd.Of(2506)!, CrowdUseKind.Guests), 0.0150, 0.0152);

                var row = made.Games[2506];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        2506, true, new CrowdPlace(40, 15), new CrowdPlace(160, 10), CrowdDay.Shared, 20, null, 60, 100, true, 900, null, true,
                        TopOn: true, LeaderLeast: 20_000_000, LeaderMost: 80_000_000),
                    row with { Day = CrowdDay.Shared });

                Assert.Equal(before.Games.Keys.Append((short)2506).Order(), made.Games.Keys.Order());
                Assert.Equal(77, made.Games[407].Guests.Size);
                Assert.All(before.Games.Values, was =>
                {
                    var now = made.Games[was.GameId];
                    Assert.Equal(was.Day, now.Day);
                    var expected = Emptied.Contains(was.GameId)
                        ? was with { Seats = was.Seats with { Size = 0 }, Guests = was.Guests with { Size = 0 } }
                        : was;
                    Assert.Equal(expected with { Day = CrowdDay.Shared }, now with { Day = CrowdDay.Shared });
                });

                // Again, over a version that has the row: none made.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made.Version, await NewestAsync(owner));
            },
            end: V990);
    }

    private static double Placed(CrowdUses crowd) =>
        crowd.Uses.Sum(use => crowd.Share(use, CrowdUseKind.Seats) + crowd.Share(use, CrowdUseKind.Guests));

    // A save as the admin page makes one: the next of the newest, a copy of its rows but Sicbo's guests, two minutes ahead, by the admin.
    private static Task SaveAsync(NpgsqlDataSource owner, int sicboGuests) => ExecuteAsync(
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
               CASE WHEN g.game_id = 407 THEN {sicboGuests} ELSE g.guests_size END, g.guests_stay, g.day_permille, g.racers,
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

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
