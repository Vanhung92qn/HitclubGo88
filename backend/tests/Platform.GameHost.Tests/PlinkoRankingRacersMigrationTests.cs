using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V847 on a database with bot settings (CLAUDE.md §4: a migration tried over an empty one proves nothing): one version more, with Plinko
/// 608's row — twenty racers a day, no seat, no guest — and every other row exactly as the standing version holds it; a host takes it and its
/// board is twenty names; over 40 % of the names racing, it stops with nothing made; run again, it makes none.
/// </summary>
public sealed class PlinkoRankingRacersMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228180000_PlinkoSessionGame";
    private const string V847 = "20261228190000_PlinkoRankingRacers";
    private const string Script = "V847_plinko_ranking_racers.sql";

    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_608s_racers_and_every_other_row_as_it_was()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                standing = await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 608"));

                // A portal with fewer names: it stops, and nothing is made.
                var few = EmbeddedSql.Read(Script).Replace("SELECT v.reserve INTO names", "SELECT 1000 INTO names", StringComparison.Ordinal);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, few));
                Assert.StartsWith("V847: the virtual tops would race ", stop.MessageText, StringComparison.Ordinal);
                Assert.Equal(standing, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            async owner =>
            {
                var made = standing + 1;
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));

                string Rows(long version) => $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 608 AND version = {version}";
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({Rows(made)}) AS r") >= 40);
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM (({Rows(standing)} EXCEPT {Rows(made)}) UNION ALL ({Rows(made)} EXCEPT {Rows(standing)})) AS moved"));

                // A host takes it; the board is twenty names from the moment it holds.
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.Equal(
                    new BotGameSettings(608, true, new CrowdPlace(0, 20), new CrowdPlace(0, 20), CrowdDay.Shared, 20, null, null, null, null, null, null, null,
                        TopOn: true, LeaderLeast: 20_000_000, LeaderMost: 80_000_000),
                    version.Games[608] with { Day = CrowdDay.Shared });
                Assert.Equal(CrowdDay.Shared, version.Games[608].Day);
                var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
                var history = new BotSettingsHistory(read.Versions);
                var day = calendar.BusinessDayOf(version.EffectiveAt);
                IReadOnlyList<CrowdName> names = [.. Enumerable.Range(1, 6_000).Select(i => new CrowdName(100_000 + i, $"crowd {i}", version.EffectiveAt.AddDays(-30)))];
                Assert.Equal(CrowdTop.Most, CrowdTop.Over(
                    608, day, day, version.EffectiveAt, at => CrowdTop.DayOf(608, CrowdTopBoard.Wins, at, names, history, calendar), history, calendar).Count);

                // Asked again: 608 has its row.
                await ExecuteAsync(owner, EmbeddedSql.Read(Script));
                Assert.Equal(made, await ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version"));
            },
            end: V847);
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
