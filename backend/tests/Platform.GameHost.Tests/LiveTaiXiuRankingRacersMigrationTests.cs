using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1127 on a database with bot settings (CLAUDE.md §4: a migration tried over an empty one proves nothing): one version more, in which Live
/// Tài Xỉu 2305 has twenty racers a day and every other knob, of its own row and of every other, is exactly as the standing version holds it;
/// a host takes it and both boards are twenty names; over 40 % of the names racing, it stops with nothing made; run again, it makes none.
/// </summary>
public sealed class LiveTaiXiuRankingRacersMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261229154000_KenoTwentyOfEightyBotSettings";
    private const string V1127 = "20261229155000_LiveTaiXiuRankingRacers";
    private const string Script = "V1127_live_taixiu_ranking_racers.sql";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2305s_racers_and_every_other_knob_as_it_was()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await NewestAsync(owner);
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 2305 AND racers = 0"));

                // A portal with fewer names: it stops, and nothing is made.
                var few = EmbeddedSql.Read(Script).Replace("SELECT v.reserve INTO names", "SELECT 1000 INTO names", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V1127: the virtual tops would race ", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await NewestAsync(owner));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await NewestAsync(owner));

                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 2305 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 60);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it; 2305's row is as it was but for its board's knobs.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                var (was, row) = (read.Versions.Single(v => v.Version == standing).Games[2305], version.Games[2305]);
                Assert.Equal(was.Day, row.Day);
                Assert.Equal(
                    was with { Day = CrowdDay.Shared, Racers = 20, TopOn = true, LeaderLeast = 200_000_000, LeaderMost = 800_000_000 },
                    row with { Day = CrowdDay.Shared });
                Assert.True(row.Guests.Size > 0 && row.ChatOn == true);

                // Both of its boards are twenty names from the moment it holds, the leader of a day gone by within the range.
                var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
                var history = new BotSettingsHistory(read.Versions);
                var day = calendar.BusinessDayOf(version.EffectiveAt);
                IReadOnlyList<CrowdName> names = [.. Enumerable.Range(1, 6_000).Select(i => new CrowdName(100_000 + i, $"crowd {i}", version.EffectiveAt.AddDays(-30)))];
                IReadOnlyList<CrowdTopWinner> Board(CrowdTopBoard board, DateOnly at) => CrowdTop.Over(
                    2305, at, at, version.EffectiveAt, each => CrowdTop.DayOf(2305, board, each, names, history, calendar), history, calendar);
                Assert.Equal(CrowdTop.Most, Board(CrowdTopBoard.Wins, day).Count);
                Assert.Equal(CrowdTop.Most, Board(CrowdTopBoard.Jackpots, day).Count);
                Assert.InRange(Board(CrowdTopBoard.Wins, day.AddDays(-1))[0].Won, 200_000_000, 800_000_000);
                Assert.InRange(Board(CrowdTopBoard.Jackpots, day.AddDays(-1))[0].Won, 50_000_000, 200_000_000);

                // Asked again: 2305 has its racers.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await NewestAsync(owner));
            },
            end: V1127);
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
