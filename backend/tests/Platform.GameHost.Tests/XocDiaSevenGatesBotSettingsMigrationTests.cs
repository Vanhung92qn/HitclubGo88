using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V802 on a database with versions of every shape (CLAUDE.md §4: a migration tried over the template alone proves nothing): a version
/// with game 2009's row added — Xóc Đĩa's guests in its four house rooms — and games 9 and 14 kept with no seat and no guest, every other
/// game as the standing version holds it, a version saved and cancelled not the one it goes on from; with 9 and 14 kept, over
/// <see cref="CrowdUses.MostPlaced"/> and refused by every host, so the migration stops instead; a portal it would overfill told so by
/// deploy/scripts/xocdia2009-bots-before.sql and the migration stopping with nothing made; a standing version with 2009's row already,
/// none made (docs/THIET-KE-QUAN-LY-BOT.md §16; docs/cong/go88/HOP-DONG-XOC-DIA.md §4.2).
/// </summary>
public sealed class XocDiaSevenGatesBotSettingsMigrationTests(PostgresFixture fixture)
{
    /// <summary>The migration right before V802 (V801, the house rooms' CHECKs validated): the versions are seeded there.</summary>
    private const string JustBeforeV802 = "20261225100100_XocDiaSevenGatesHouseRoomsValidate";

    private const string V802 = "20261225100200_XocDiaSevenGatesBotSettings";

    private const string Script = "V802_xocdia_seven_gates_bot_settings.sql";

    // Every knob of a row but its two capacities, in the table's order: what V802 keeps of games 9 and 14.
    private static readonly string[] KnobsButSizes =
    [
        "visible", "seats_stay", "guests_stay", "racers", "per_desk_most", "bet_percent", "audience_peak", "chat_on", "chat_per_hour",
        "icon_permille", "talk_unwatched", "history_lines", "tip_every_seconds", "tips_per_minute", "top_on", "leader_least", "leader_most",
        "day_permille",
    ];

    // Every knob of a row, the same order with the capacities.
    private const string Knobs =
        "ROW(visible, seats_size, seats_stay, guests_size, guests_stay, racers, per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, " +
        "icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most, day_permille)::text";

    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2009s_row_and_9_and_14_emptied_and_every_other_game_as_it_was_and_holds_every_rule()
    {
        long standing = 0, cancelled = 0;
        (decimal PlacedNow, decimal Freed, decimal Added, decimal PlacedAfter, string Verdict) check = default;
        await fixture.MigrateThroughAsync(
            JustBeforeV802,
            async owner =>
            {
                standing = await NewestAsync(owner);

                // 9 and 14 hold names before: what V802 empties is there (the zeroing below did something).
                Assert.Equal(2L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE version = {standing} AND game_id IN (9, 14) AND seats_size + guests_size > 0"));

                // A save on the admin page, cancelled in time: never the standing version — V802 goes on from it but copies the one before.
                var admin = await AdminAsync(owner);
                cancelled = await HandSaveAsync(owner, admin, reserve: null, with2009: false);
                await ExecuteAsync(owner, $"INSERT INTO game.bot_settings_cancel (version, cancelled_by) VALUES ({cancelled}, {admin})");

                Assert.Empty(await DryRunAsync(owner, EmbeddedSql.Read(Script)));

                // The lead's check before the deploy, on these rows (compared below with what the hosts reckon).
                check = await BeforeCheckAsync(owner);
                Assert.Equal("go", check.Verdict);
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                Assert.Equal(cancelled + 1, made);
                Assert.Equal(
                    $"({cancelled},,{await ScalarAsync<int>(owner, $"SELECT reserve FROM game.bot_settings_version WHERE version = {standing}")},\"gid 2009: Xóc Đĩa house rooms; 9 and 14 emptied (V802)\")",
                    await ScalarAsync<string>(owner, $"SELECT ROW(base_version, created_by, reserve, note)::text FROM game.bot_settings_version WHERE version = {made}"));
                Assert.True(await ScalarAsync<bool>(owner, $"SELECT effective_at - now() BETWEEN interval '1 second' AND interval '90 seconds' FROM game.bot_settings_version WHERE version = {made}"));

                // 9 and 14: no seat, no guest; every other knob as the standing version's.
                Assert.Equal(2L, await ScalarAsync<long>(
                    owner,
                    "SELECT count(*) FROM game.bot_game_settings AS a JOIN game.bot_game_settings AS b USING (game_id) " +
                    $"WHERE a.version = {standing} AND b.version = {made} AND game_id IN (9, 14) AND b.seats_size = 0 AND b.guests_size = 0 " +
                    $"AND {ButSizes("a")} = {ButSizes("b")}"));

                // Every other game: the standing version's rows, knob by knob, and the same games (more than a handful: the read saw rows).
                await AssertOthersAsAsync(owner, standing, made);

                // A host takes it: every rule holds, 2009's guests with a peak in CrowdDay.SeedPeak included.
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                var version = read.Versions.Single(v => v.Version == made);
                Assert.Empty(version.Problems());
                Assert.Contains(cancelled, read.Cancelled);

                // 2009: 32 seat names for 10 minutes (8 regulars a house room), 575 guests for 15 at the peak, the shared day, no racers,
                // 92 % betting, an audience, chat at 600 lines an hour with 20 ‰ icons, talking unwatched; no history, no tip, no top.
                var row = version.Games[2009];
                Assert.Equal(
                    new BotGameSettings(2009, true, new CrowdPlace(32, 10), new CrowdPlace(575, 15), CrowdDay.Shared, 0, null, 92, 100, true, 600, 20, true),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.True(CrowdDay.HasAudience(2009));

                // deploy/scripts/xocdia2009-bots-before.sql reckoned it as the hosts do (CrowdUses.Share), to its four places.
                var before = read.Versions.Single(v => v.Version == standing);
                Assert.Equal(Rounded(Placed(before.Crowd)), check.PlacedNow);
                Assert.Equal(Rounded(Placed(version.Crowd)), check.PlacedAfter);
                Assert.Equal(Rounded(Shares(before.Crowd, 9, 14)), check.Freed);
                Assert.Equal(Rounded(Shares(version.Crowd, 2009)), check.Added);
                Assert.InRange(check.PlacedAfter, 0.3m, 0.5m);
            },
            end: V802);
    }

    [Fact]
    public async Task With_9_and_14_kept_the_names_go_over_half_every_host_refuses_the_version_and_the_migration_stops_instead()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV802,
            async owner =>
            {
                standing = await NewestAsync(owner);

                // V802 without its zeroing of 9 and 14 (in its guard's sum and in the copy): it stops on its guard, naming the share.
                var script = EmbeddedSql.Read(Script);
                const string Zeroing = "WHEN g.game_id IN (9, 14) THEN 0";
                Assert.Equal(3, (script.Length - script.Replace(Zeroing, string.Empty, StringComparison.Ordinal).Length) / Zeroing.Length);
                var stop = await Assert.ThrowsAsync<PostgresException>(() => DryRunAsync(owner, script.Replace(Zeroing, "WHEN false THEN 0", StringComparison.Ordinal)));
                Assert.Equal(
                    "V802: with game 2009 the seats and guests would take 0.5153 of the names (at most 0.5): every host would refuse the version — see deploy/scripts/xocdia2009-bots-before.sql",
                    stop.MessageText);
                Assert.Equal(standing, await NewestAsync(owner));
            },
            async owner =>
            {
                // And why it stops: the version it would have made — V802's with 9's and 14's rows as they stood — is one every host refuses
                // whole (BotSettingsCache), on the rule of CrowdUses.MostPlaced.
                var made = await NewestAsync(owner);
                var admin = await AdminAsync(owner);
                await ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                    SELECT {made + 1}, {made}, now() + interval '2 minutes', reserve, {admin}, '9 and 14 kept' FROM game.bot_settings_version WHERE version = {made};
                    INSERT INTO game.bot_game_settings
                    SELECT {made + 1}, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                           per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
                           tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most
                      FROM game.bot_game_settings WHERE version = CASE WHEN game_id IN (9, 14) THEN {standing} ELSE {made} END;
                    """);
                var read = await new BotSettingsStore(owner).ReadAsync(0, Always, Ct);
                Assert.Empty(read.Versions.Single(v => v.Version == made).Problems());
                var kept = read.Versions.Single(v => v.Version == made + 1);
                Assert.Equal(read.Versions.Single(v => v.Version == made).Games.Keys.Order(), kept.Games.Keys.Order());
                Assert.True(kept.Games[9].Guests.Size > 0 && kept.Games[14].Guests.Size > 0);
                Assert.InRange(Placed(kept.Crowd), CrowdUses.MostPlaced + 0.01, 0.52);
                Assert.Equal([$"the seats and guests take {Placed(kept.Crowd):0.###} of the names; at most {CrowdUses.MostPlaced} — the rest is Tài Xỉu's crowd's"], kept.Problems());
            },
            end: V802);
    }

    [Fact]
    public async Task On_a_portal_it_would_overfill_the_check_says_stop_and_the_migration_stops_with_nothing_made()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV802,
            async owner =>
            {
                standing = await NewestAsync(owner);

                // A portal whose owner gave the names fewer: 20,000 — 2009's version would take 0.5661 of them.
                var admin = await AdminAsync(owner);
                var smaller = await HandSaveAsync(owner, admin, reserve: 20_000, with2009: false);
                var check = await BeforeCheckAsync(owner);
                Assert.Equal(("STOP", 0.5661m), (check.Verdict, check.PlacedAfter));
                var stop = await Assert.ThrowsAsync<PostgresException>(() => DryRunAsync(owner, EmbeddedSql.Read(Script)));
                Assert.StartsWith("V802: with game 2009 the seats and guests would take 0.5661 of the names (at most 0.5)", stop.MessageText, StringComparison.Ordinal);

                // The owner cancels it in time (or gives the names more): V802 goes on from the version before.
                await ExecuteAsync(owner, $"INSERT INTO game.bot_settings_cancel (version, cancelled_by) VALUES ({smaller}, {admin})");
                Assert.Equal("go", (await BeforeCheckAsync(owner)).Verdict);
            },
            async owner =>
            {
                var made = await NewestAsync(owner);
                // V802's version, on the cancelled one, with the names of the version before it.
                Assert.Equal(standing + 2, made);
                Assert.Equal(await ReserveAsync(owner, standing), await ReserveAsync(owner, made));
            },
            end: V802);
    }

    [Fact]
    public async Task A_standing_version_with_2009s_row_already_gets_none_and_the_notice_says_so()
    {
        long edited = 0;
        await fixture.MigrateThroughAsync(
            JustBeforeV802,
            async owner =>
            {
                var admin = await AdminAsync(owner);
                edited = await HandSaveAsync(owner, admin, reserve: null, with2009: true);

                Assert.Equal([$"V802: the standing bot settings version {edited} has a row for game 2009 already: none made"], await DryRunAsync(owner, EmbeddedSql.Read(Script)));
                Assert.Equal("none: the standing version has a row for 2009 already", (await BeforeCheckAsync(owner)).Verdict);
            },
            async owner =>
            {
                // It ran (and is not run again), and made nothing: the owner's version stays the newest.
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"""SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = '{V802}'"""));
                Assert.Equal(edited, await NewestAsync(owner));
            },
            end: V802);
    }

    // The seats' and guests' share of a version's names, as the hosts reckon it (CrowdUses.Share; CrowdUses.Problems' sum).
    private static double Placed(CrowdUses crowd) =>
        crowd.Uses.Sum(use => crowd.Share(use, CrowdUseKind.Seats) + crowd.Share(use, CrowdUseKind.Guests));

    private static double Shares(CrowdUses crowd, params long[] games) =>
        crowd.Uses.Where(use => games.Contains(use.GameId)).Sum(use => crowd.Share(use, CrowdUseKind.Seats) + crowd.Share(use, CrowdUseKind.Guests));

    private static decimal Rounded(double share) => Math.Round((decimal)share, 4, MidpointRounding.AwayFromZero);

    // deploy/scripts/xocdia2009-bots-before.sql on these rows: its one row.
    private static async Task<(decimal PlacedNow, decimal Freed, decimal Added, decimal PlacedAfter, string Verdict)> BeforeCheckAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand(File.ReadAllText(RepositoryFile("deploy", "scripts", "xocdia2009-bots-before.sql")));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        var check = (
            reader.GetFieldValue<decimal>(reader.GetOrdinal("placed_now")),
            reader.GetFieldValue<decimal>(reader.GetOrdinal("freed_9_14")),
            reader.GetFieldValue<decimal>(reader.GetOrdinal("added_2009")),
            reader.GetFieldValue<decimal>(reader.GetOrdinal("placed_after")),
            reader.GetString(reader.GetOrdinal("verdict")));
        Assert.False(await reader.ReadAsync(Ct));
        return check;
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

    // Runs a script in a transaction rolled back, and hands back its NOTICEs: what the migrator logs when it runs V802 for real.
    private static async Task<IReadOnlyList<string>> DryRunAsync(NpgsqlDataSource owner, string script)
    {
        var notices = new List<string>();
        await using var connection = await owner.OpenConnectionAsync(Ct);
        connection.Notice += (_, e) => notices.Add(e.Notice.MessageText);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(script, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.RollbackAsync(Ct);
        return notices;
    }

    // A save as the admin page makes one: the next of the newest, a copy of the standing version (the newest not cancelled), its reserve
    // as given (null: as it was), with a row for 2009 if asked (a small one, Tài Xỉu MD5's day), two minutes ahead, by the admin.
    private static async Task<long> HandSaveAsync(NpgsqlDataSource owner, long admin, long? reserve, bool with2009)
    {
        var newest = await NewestAsync(owner);
        var standing = await ScalarAsync<long>(
            owner,
            "SELECT max(s.version) FROM game.bot_settings_version AS s WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version)");
        var names = reserve is { } r ? r.ToString(System.Globalization.CultureInfo.InvariantCulture) : "reserve";
        var row2009 = with2009
            ? $"""
              INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers)
              SELECT {newest + 1}, 2009, true, 32, 10, 100, 15, day_permille, 0 FROM game.bot_game_settings WHERE version = {standing} AND game_id = 2100;
              """
            : string.Empty;
        await ExecuteAsync(
            owner,
            $"""
            INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
            SELECT {newest + 1}, {newest}, now() + interval '2 minutes', {names}, {admin}, 'by hand' FROM game.bot_settings_version WHERE version = {standing};
            INSERT INTO game.bot_game_settings
            SELECT {newest + 1}, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                   per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines,
                   tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most
              FROM game.bot_game_settings WHERE version = {standing};
            {row2009}
            """);
        return newest + 1;
    }

    private static async Task AssertOthersAsAsync(NpgsqlDataSource owner, long from, long to)
    {
        var others = $"SELECT game_id, {Knobs} FROM game.bot_game_settings WHERE game_id NOT IN (9, 14, 2009) AND version = ";
        Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({others}{from} EXCEPT {others}{to}) AS gone"));
        Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM ({others}{to} EXCEPT {others}{from}) AS came"));
        var count = await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id NOT IN (9, 14, 2009) AND version = {to}");
        Assert.Equal(await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id NOT IN (9, 14, 2009) AND version = {from}"), count);
        Assert.True(count >= 20, $"only {count} other games");
        Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.bot_game_settings WHERE game_id = 2100 AND version = {to}"));
    }

    private static Task<int> ReserveAsync(NpgsqlDataSource owner, long version) =>
        ScalarAsync<int>(owner, $"SELECT reserve FROM game.bot_settings_version WHERE version = {version}");

    // A row's knobs but its capacities, of the table named so: ROW(a.visible, …)::text.
    private static string ButSizes(string alias) => $"ROW({string.Join(", ", KnobsButSizes.Select(knob => $"{alias}.{knob}"))})::text";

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
