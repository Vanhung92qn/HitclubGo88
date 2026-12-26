using System.Globalization;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V995 on a database with bot settings (CLAUDE.md §4: a migration tried over an empty one proves nothing): a version made on the standing one in
/// which every ranked game races twenty names with its leader's range, 2009's own knobs and every other game's rows as they stood, one every host
/// takes and whose tops are twenty names each; a game whose top was set by hand kept, and too few names for the racers stopping it
/// (docs/THIET-KE-QUAN-LY-BOT.md §16).
/// </summary>
public sealed class RankingRacersMigrationTests(PostgresFixture fixture)
{
    /// <summary>The migration right before V995: the versions are seeded there.</summary>
    private const string JustBeforeV995 = "20261227220000_AviatorClassicBotSettings";

    private const string V995 = "20261227230000_CrowdRankingRacers";

    private const string Script = "V995_ranking_racers.sql";

    // Every knob V995 leaves alone in a game that had a row, in the table's order.
    private const string KeptKnobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, day_permille)::text";

    private const string TopKnobs = "ROW(racers, top_on, leader_least, leader_most)::text";

    private static readonly Dictionary<short, (long Least, long Most)> Tops = new()
    {
        [100] = (200_000_000, 800_000_000), [2009] = (150_000_000, 600_000_000), [3012] = (50_000_000, 200_000_000), [602] = (50_000_000, 200_000_000),
        [199] = (20_000_000, 80_000_000), [2202] = (20_000_000, 80_000_000), [206] = (20_000_000, 60_000_000),
        [2001] = (10_000_000, 50_000_000), [3001] = (10_000_000, 50_000_000), [2002] = (10_000_000, 50_000_000), [2004] = (10_000_000, 50_000_000),
        [2005] = (10_000_000, 50_000_000), [6] = (10_000_000, 50_000_000), [2007] = (10_000_000, 50_000_000), [2008] = (10_000_000, 50_000_000),
        [603] = (10_000_000, 50_000_000), [604] = (10_000_000, 50_000_000),
    };

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_ranked_game_races_twenty_names_and_every_other_knob_stands()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV995,
            async owner =>
            {
                standing = await NewestAsync(owner);
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id = 2009 AND racers = 0"));
                Assert.Empty(await DryRunAsync(owner));
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                Assert.Equal(standing + 1, made);
                Assert.True(await ScalarAsync<bool>(owner, $"SELECT effective_at - now() BETWEEN interval '1 second' AND interval '90 seconds' AND created_by IS NULL FROM game.bot_settings_version WHERE version = {made}"));

                // A host takes it, and each game's board is twenty names from the moment it holds.
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                var history = new BotSettingsHistory(read.Versions);
                var day = Calendar.BusinessDayOf(version.EffectiveAt);
                IReadOnlyList<CrowdName> names = [.. Enumerable.Range(1, 6_000).Select(i => new CrowdName(100_000 + i, $"crowd {i}", version.EffectiveAt.AddDays(-30)))];
                foreach (var (game, range) in Tops)
                {
                    var row = version.Of(game);
                    Assert.NotNull(row);
                    Assert.Equal((20, true, range.Least, range.Most), (row.Racers, row.TopOn!.Value, row.LeaderLeast!.Value, row.LeaderMost!.Value));
                    Assert.Equal(CrowdTop.Most, CrowdTop.Over(
                        game, day, day, version.EffectiveAt, at => CrowdTop.DayOf(game, CrowdTopBoard.Wins, at, names, history, Calendar), history, Calendar).Count);
                }

                // The games it adds take no name; 2009 keeps its guests; every other game is as it stood, to the last knob.
                var given = string.Join(", ", Tops.Keys);
                Assert.Equal(
                    Tops.Count - 1L,
                    await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings AS g WHERE version = {made} AND seats_size + guests_size = 0 AND NOT EXISTS (SELECT 1 FROM game.bot_game_settings AS s WHERE s.version = {standing} AND s.game_id = g.game_id)"));
                var before = $"SELECT game_id, {KeptKnobs} FROM game.bot_game_settings WHERE version = {standing}";
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({before} EXCEPT SELECT game_id, {KeptKnobs} FROM game.bot_game_settings WHERE version = {made}) AS gone"));
                Assert.Equal(0L, await ScalarAsync<long>(owner,
                    $"SELECT count(*) FROM (SELECT game_id, {TopKnobs} FROM game.bot_game_settings WHERE version = {standing} AND game_id NOT IN ({given}) " +
                    $"EXCEPT SELECT game_id, {TopKnobs} FROM game.bot_game_settings WHERE version = {made}) AS gone"));
                Assert.True(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing}") >= 10);
            },
            end: V995);
    }

    [Fact]
    public async Task A_top_set_by_hand_stays_and_too_few_names_stop_it()
    {
        await fixture.MigrateThroughAsync(
            JustBeforeV995,
            async owner =>
            {
                // 700 names: seventeen tops of twenty would race over 40 % of them.
                await SaveAsync(owner, reserve: 700, with100: false);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => DryRunAsync(owner));
                Assert.StartsWith("V995: the virtual tops would race ", stop.MessageText, StringComparison.Ordinal);

                // The owner's own top for Tài Xỉu, five names: named and kept.
                var edited = await SaveAsync(owner, reserve: null, with100: true);
                Assert.Equal([$"V995: the standing bot settings version {edited} gives these games a top already: kept as they are: 100"], await DryRunAsync(owner));
            },
            async owner =>
            {
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                var version = read.Versions.MaxBy(v => v.Version)!;
                Assert.Empty(version.Problems());
                Assert.Equal((5, 1_000_000L, 2_000_000L), (version.Of(100)!.Racers, version.Of(100)!.LeaderLeast!.Value, version.Of(100)!.LeaderMost!.Value));
                Assert.Equal(20, version.Of(199)!.Racers);
            },
            end: V995);
    }

    // The next version: the first one's names or as many as given, the newest's rows, a row for Tài Xỉu 100 with a top of five if asked.
    private static async Task<long> SaveAsync(NpgsqlDataSource owner, long? reserve, bool with100)
    {
        var newest = await NewestAsync(owner);
        var names = reserve?.ToString(CultureInfo.InvariantCulture) ?? "(SELECT reserve FROM game.bot_settings_version ORDER BY version LIMIT 1)";
        var row100 = with100
            ? $"""
              INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers, top_on, leader_least, leader_most)
              SELECT {newest + 1}, 100, true, 0, 20, 0, 20, day_permille, 5, true, 1000000, 2000000 FROM game.bot_game_settings WHERE version = {newest} AND game_id = 2100;
              """
            : string.Empty;
        await using var command = owner.CreateCommand(
            $"""
            INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
            SELECT {newest + 1}, {newest}, now() + interval '2 minutes', {names}, NULL, 'by the tests';
            INSERT INTO game.bot_game_settings
            SELECT {newest + 1}, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                   per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
                   tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most
              FROM game.bot_game_settings WHERE version = {newest};
            {row100}
            """);
        await command.ExecuteNonQueryAsync(Ct);
        return newest + 1;
    }

    // The script in a transaction rolled back: its NOTICEs, as the migrator logs them.
    private static async Task<IReadOnlyList<string>> DryRunAsync(NpgsqlDataSource owner)
    {
        var notices = new List<string>();
        await using var connection = await owner.OpenConnectionAsync(Ct);
        connection.Notice += (_, e) => notices.Add(e.Notice.MessageText);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(EmbeddedSql.Read(Script), connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.RollbackAsync(Ct);
        return notices;
    }

    private static Task<long> NewestAsync(NpgsqlDataSource owner) => ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"No value: {sql}"));
    }
}
