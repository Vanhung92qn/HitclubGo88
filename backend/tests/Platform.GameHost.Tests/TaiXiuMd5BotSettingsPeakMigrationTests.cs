using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V773 on a database with versions of every shape (CLAUDE.md §4: a migration tried over the template alone proves nothing): game 2100's row
/// as V771 left it takes Tài Xỉu's guests and a top, every other game as it was; a group the owner changed by hand on the admin page since
/// V771 stays as the owner left it, the NOTICE naming it; both changed, no version at all and a NOTICE saying why; a version saved and
/// cancelled is not the one it goes on from (docs/THIET-KE-QUAN-LY-BOT.md §16; HOP-DONG-TAI-XIU-MD5.md §8, §13).
/// </summary>
public sealed class TaiXiuMd5BotSettingsPeakMigrationTests(PostgresFixture fixture)
{
    /// <summary>The migration right before V773 (V772, Tài Xỉu's jackpot by the rule): the versions are seeded there.</summary>
    private const string JustBeforeV773 = "20261222220000_TaiXiuJackpotByRule";

    private const string V773 = "20261222230000_TaiXiuMd5BotSettingsPeak";

    // Every knob of a row in the table's order, null as nothing between two commas: what a row is, read back as text.
    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    // V771's row of 2100 as written (its day is the shared one: compared apart).
    private const string AsV771 = "(t,0,20.0,150,15.0,0,,90,100,t,900,,t,,,,,,";

    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Md5s_row_as_V771_left_it_takes_the_guests_and_the_top_and_every_other_game_stays_as_it_was()
    {
        long standing = 0, cancelled = 0;
        (decimal Placed, decimal Placeable, string Verdict) check = default;
        await fixture.MigrateThroughAsync(
            JustBeforeV773,
            async owner =>
            {
                standing = await NewestAsync(owner);
                Assert.StartsWith(AsV771, await Md5RowAsync(owner, standing));

                // A save on the admin page, cancelled in time: never the standing version — V773 goes on from it but copies the one before.
                var admin = await AdminAsync(owner);
                cancelled = await HandSaveAsync(owner, admin, guestsSize: 300, guestsStay: 10, racers: null);
                await ExecuteAsync(owner, $"INSERT INTO game.bot_settings_cancel (version, cancelled_by) VALUES ({cancelled}, {admin})");

                var notices = await DryRunAsync(owner);
                Assert.Empty(notices);

                // The lead's check before the deploy, on these rows: what V773's version will take of the names (compared below).
                check = await BeforeCheckAsync(owner);
                Assert.Equal("go", check.Verdict);
            },
            async owner =>
            {
                var peak = await NewestAsync(owner);
                Assert.Equal(cancelled + 1, peak);
                Assert.Equal(
                    $"({cancelled},,{await ScalarAsync<int>(owner, $"SELECT reserve FROM game.bot_settings_version WHERE version = {standing}")},\"gid 2100: Tài Xỉu MD5 at its peak, its virtual top (V773)\")",
                    await ScalarAsync<string>(owner, $"SELECT ROW(base_version, created_by, reserve, note)::text FROM game.bot_settings_version WHERE version = {peak}"));
                Assert.True(await ScalarAsync<bool>(owner, $"SELECT effective_at - now() BETWEEN interval '1 second' AND interval '90 seconds' FROM game.bot_settings_version WHERE version = {peak}"));

                // 2100: 2,000 guests for 20 minutes, 20 racers, its top on, the day's leader at 200–800 million; every other knob and its day V771's.
                Assert.StartsWith("(t,0,20.0,2000,20.0,20,,90,100,t,900,,t,,,,t,200000000,800000000,", await Md5RowAsync(owner, peak));
                Assert.True(await SameDayAsync(owner, standing, peak));

                // Every other game: the standing version's rows, knob by knob, and the same games (more than a handful: the read saw rows).
                await AssertOthersAsAsync(owner, standing, peak);

                // A host takes it: every rule holds (the names' shares with 2,000 guests on 2100 included).
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                var version = read.Versions.Single(v => v.Version == peak);
                Assert.Empty(version.Problems());
                Assert.Contains(cancelled, read.Cancelled);

                // deploy/scripts/md5-peak-before.sql reckoned it as the hosts do (CrowdUses), to its four places.
                AssertCheckIs(check, version.Crowd);

                // deploy/scripts/md5-peak-applied.sql: a host on V773's version reads back as applied.
                await ExecuteAsync(owner, $"INSERT INTO game.bot_settings_host (host, applied_version, newest_seen, refused, seen_at) VALUES ('gamehost-1', {peak}, {peak}, NULL, now())");
                Assert.Equal(
                    $"(gamehost-1,{peak},{peak},,{peak})",
                    await ScalarAsync<string>(owner, $"SELECT ROW(host, applied, newest_seen, refused, v773)::text FROM ({File.ReadAllText(RepositoryFile("deploy", "scripts", "md5-peak-applied.sql")).TrimEnd().TrimEnd(';')}) AS applied"));
            },
            end: V773);
    }

    [Fact]
    public async Task Guests_set_by_hand_stay_as_the_owner_left_them_and_the_top_still_comes()
    {
        long edited = 0;
        (decimal Placed, decimal Placeable, string Verdict) check = default;
        await fixture.MigrateThroughAsync(
            JustBeforeV773,
            async owner =>
            {
                var admin = await AdminAsync(owner);
                edited = await HandSaveAsync(owner, admin, guestsSize: 300, guestsStay: 10, racers: null);

                var notices = await DryRunAsync(owner);
                Assert.Equal([$"V773: game 2100's guests were changed by hand in version {edited} since V771 (300 for 10.0 minutes): kept"], notices);
                check = await BeforeCheckAsync(owner);
            },
            async owner =>
            {
                var peak = await NewestAsync(owner);
                Assert.Equal(edited + 1, peak);
                Assert.StartsWith("(t,0,20.0,300,10.0,20,,90,100,t,900,,t,,,,t,200000000,800000000,", await Md5RowAsync(owner, peak));
                await AssertOthersAsAsync(owner, edited, peak);

                // The check kept the owner's guests as V773 does.
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                AssertCheckIs(check, read.Versions.Single(v => v.Version == peak).Crowd);
            },
            end: V773);
    }

    [Fact]
    public async Task Racers_set_by_hand_stay_and_the_guests_still_move()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV773,
            async owner =>
            {
                var admin = await AdminAsync(owner);
                edited = await HandSaveAsync(owner, admin, guestsSize: null, guestsStay: null, racers: 5);

                var notices = await DryRunAsync(owner);
                Assert.Equal([$"V773: game 2100's top was changed by hand in version {edited} since V771 (5 racers, on: <NULL>): kept"], notices);
            },
            async owner =>
            {
                var peak = await NewestAsync(owner);
                Assert.Equal(edited + 1, peak);
                Assert.StartsWith("(t,0,20.0,2000,20.0,5,,90,100,t,900,,t,,,,,,,", await Md5RowAsync(owner, peak));
                await AssertOthersAsAsync(owner, edited, peak);
            },
            end: V773);
    }

    [Fact]
    public async Task Both_set_by_hand_no_version_is_made_and_the_notice_says_why()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV773,
            async owner =>
            {
                var admin = await AdminAsync(owner);
                edited = await HandSaveAsync(owner, admin, guestsSize: 300, guestsStay: 10, racers: 5);

                var notices = await DryRunAsync(owner);
                Assert.Equal(
                    [$"V773: game 2100's guests (300 for 10.0 minutes) and top (5 racers, on: <NULL>) were changed by hand in version {edited} since V771: kept, no version made"],
                    notices);
            },
            async owner =>
            {
                // It ran (and is not run again), and made nothing: the owner's version stays the newest.
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"""SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = '{V773}'"""));
                Assert.Equal(edited, await NewestAsync(owner));
            },
            end: V773);
    }

    // deploy/scripts/md5-peak-before.sql on these rows: its placed_after, placeable_after and verdict.
    private static async Task<(decimal Placed, decimal Placeable, string Verdict)> BeforeCheckAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand(File.ReadAllText(RepositoryFile("deploy", "scripts", "md5-peak-before.sql")));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        var check = (
            reader.GetFieldValue<decimal>(reader.GetOrdinal("placed_after")),
            reader.GetFieldValue<decimal>(reader.GetOrdinal("placeable_after")),
            reader.GetString(reader.GetOrdinal("verdict")));
        Assert.False(await reader.ReadAsync(Ct));
        return check;
    }

    // The check's numbers are the hosts' (CrowdUses.Share, CrowdUses.Placeable) for the version V773 made, rounded as it prints them.
    private static void AssertCheckIs((decimal Placed, decimal Placeable, string Verdict) check, Platform.Infrastructure.Games.Crowd.CrowdUses crowd)
    {
        var placed = crowd.Uses.Sum(use => crowd.Share(use, Platform.Infrastructure.Games.Crowd.CrowdUseKind.Seats) + crowd.Share(use, Platform.Infrastructure.Games.Crowd.CrowdUseKind.Guests));
        Assert.Equal(Math.Round((decimal)placed, 4, MidpointRounding.AwayFromZero), check.Placed);
        Assert.Equal(Math.Round((decimal)crowd.Placeable, 4, MidpointRounding.AwayFromZero), check.Placeable);
        Assert.InRange(check.Placed, 0.3m, 0.5m);
    }

    private static string RepositoryFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "deploy", "scripts")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found."), .. parts]);
    }

    // Runs V773's script in a transaction rolled back, and hands back its NOTICEs: what the migrator logs when it runs it for real.
    private static async Task<IReadOnlyList<string>> DryRunAsync(NpgsqlDataSource owner)
    {
        var notices = new List<string>();
        await using var connection = await owner.OpenConnectionAsync(Ct);
        connection.Notice += (_, e) => notices.Add(e.Notice.MessageText);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(EmbeddedSql.Read("V773_taixiu_md5_bot_settings_peak.sql"), connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.RollbackAsync(Ct);
        return notices;
    }

    // A save as the admin page makes one: the next of the newest, a copy of the standing version (the newest not cancelled) with 2100's
    // guests and racers as given (null: as they were), two minutes ahead, by the admin.
    private static async Task<long> HandSaveAsync(NpgsqlDataSource owner, long admin, int? guestsSize, int? guestsStay, int? racers)
    {
        var newest = await NewestAsync(owner);
        var standing = await ScalarAsync<long>(
            owner,
            "SELECT max(s.version) FROM game.bot_settings_version AS s WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version)");
        var size = guestsSize is { } s ? s.ToString(System.Globalization.CultureInfo.InvariantCulture) : "guests_size";
        var stay = guestsStay is { } t ? t.ToString(System.Globalization.CultureInfo.InvariantCulture) : "guests_stay";
        var race = racers is { } r ? r.ToString(System.Globalization.CultureInfo.InvariantCulture) : "racers";
        await using var connection = await owner.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(
            $"""
            INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
            SELECT {newest + 1}, {newest}, now() + interval '2 minutes', reserve, {admin}, 'by hand' FROM game.bot_settings_version WHERE version = {standing};
            INSERT INTO game.bot_game_settings
            SELECT {newest + 1}, game_id, visible, seats_size, seats_stay,
                   CASE WHEN game_id = 2100 THEN {size} ELSE guests_size END, CASE WHEN game_id = 2100 THEN {stay} ELSE guests_stay END,
                   day_permille, CASE WHEN game_id = 2100 THEN {race} ELSE racers END,
                   per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
                   tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most
              FROM game.bot_game_settings WHERE version = {standing};
            """, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
        return newest + 1;
    }

    private static async Task AssertOthersAsAsync(NpgsqlDataSource owner, long from, long to)
    {
        var others = $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id <> 2100 AND version = ";
        Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({others}{from} EXCEPT {others}{to}) AS gone"));
        Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({others}{to} EXCEPT {others}{from}) AS came"));
        var count = await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id <> 2100 AND version = {to}");
        Assert.Equal(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id <> 2100 AND version = {from}"), count);
        Assert.True(count >= 20, $"only {count} other games");
        Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id = 327 AND version = {to}"));
    }

    private static Task<string> Md5RowAsync(NpgsqlDataSource owner, long version) =>
        ScalarAsync<string>(owner, $"SELECT {Knobs} FROM game.bot_game_settings WHERE game_id = 2100 AND version = {version}");

    private static Task<bool> SameDayAsync(NpgsqlDataSource owner, long one, long other) =>
        ScalarAsync<bool>(
            owner,
            $"SELECT a.day_permille = b.day_permille FROM game.bot_game_settings AS a, game.bot_game_settings AS b WHERE a.game_id = 2100 AND b.game_id = 2100 AND a.version = {one} AND b.version = {other}");

    private static Task<long> NewestAsync(NpgsqlDataSource owner) => ScalarAsync<long>(owner, "SELECT max(version) FROM game.bot_settings_version");

    private static Task<long> AdminAsync(NpgsqlDataSource owner) =>
        ScalarAsync<long>(
            owner,
            "INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret) " +
            "VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex')) RETURNING id");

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
