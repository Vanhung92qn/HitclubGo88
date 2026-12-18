using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings' tables on PostgreSQL (V440, V441 and every later migration's version; docs/THIET-KE-QUAN-LY-BOT.md §4, §16): the
/// seed is what the hosts ran with, every version the migrations bring holds every rule and keeps every game, a host reads them, a
/// version is saved only as the next of its base and a minute or more ahead, never changed afterwards, cancelled only in time; each
/// host's read lands as one row. Nothing here counts on version 1 being the newest: a new game's migration adds a version (§16).
/// </summary>
public sealed class BotSettingsDatabaseTests(PostgresFixture fixture)
{
    // Long enough that no version held before it: a read over it starts at version 1.
    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seed_is_its_mirror_and_every_later_version_holds_every_rule_and_keeps_every_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var read = await new BotSettingsStore(db.App).ReadAsync(0, Always, Ct);

        var seed = read.Versions[0];
        Assert.Equal(1, seed.Version);
        Assert.Null(seed.BaseVersion);

        // Version 1 holds exactly what the tests read as production's (SeedBotSettings, written from V441 by a script): every game, every
        // knob, its day — the compose file's crowd lines as they were (the lead read production's: the same). It never changes.
        var mirror = SeedBotSettings.Version1;
        Assert.Equal(mirror.EffectiveAt, seed.EffectiveAt);
        Assert.Equal(mirror.Reserve, seed.Reserve);
        Assert.Equal(mirror.Games.Keys.Order(), seed.Games.Keys.Order());
        Assert.All(mirror.Games.Values, expected =>
        {
            var got = seed.Games[expected.GameId];
            Assert.Equal(expected.Day, got.Day);
            Assert.Equal(expected with { Day = CrowdDay.Shared }, got with { Day = CrowdDay.Shared });
        });
        Assert.Equal(mirror.Crowd.Uses, seed.Crowd.Uses);

        // Every version the migrations bring (a new game's, §16) is its base's next, holds every rule — a host would refuse it whole
        // otherwise, e.g. guests for a game missing from CrowdDay.SeedPeak — and keeps every game of the one before: a game's row is never
        // dropped by a copy from the wrong version.
        Assert.Equal(Enumerable.Range(1, read.Versions.Count).Select(version => (long)version), read.Versions.Select(version => version.Version));
        Assert.All(read.Versions, version => Assert.Empty(version.Problems()));
        foreach (var (before, after) in read.Versions.Zip(read.Versions.Skip(1)))
        {
            Assert.Equal(before.Version, after.BaseVersion);
            Assert.Subset(after.Games.Keys.ToHashSet(), before.Games.Keys.ToHashSet());
        }
    }

    [Fact]
    public async Task Tai_xiu_md5s_virtual_table_has_its_row_from_V771_on_and_takes_guests_and_racers_alone()
    {
        // V771 (Phiếu B M2, 2026-12-17): game 2100's row, in a version of its own on the one before — whose games it keeps (above) — the
        // first with 2100. V773 (Phiếu B M4, 2026-12-18): the next, Tài Xỉu's guests and a virtual top on it
        // (TaiXiuMd5BotSettingsPeakMigrationTests: the rest). A later lane's version (V802, Xóc Đĩa 2009's) copies 2100's row as it is.
        await using var db = await fixture.CreateDatabaseAsync();
        var read = await new BotSettingsStore(db.App).ReadAsync(0, Always, Ct);
        var v771 = read.Versions.First(version => version.Games.ContainsKey(2100));
        var v773 = read.Versions.Single(version => version.Version == v771.Version + 1);
        var first = v771.Games[2100];
        var md5 = v773.Games[2100];

        Assert.Equal(
            (true, 0L, 150L, 15.0, 0L, (short?)90, 100, (bool?)true, 900, (bool?)true),
            (first.Visible, first.Seats.Size, first.Guests.Size, first.Guests.StayMinutes, first.Racers, first.BetPercent, first.AudiencePeak,
                first.ChatOn, first.ChatPerHour, first.TalkUnwatched));
        Assert.Equal(((bool?)null, (long?)null, (long?)null), (first.TopOn, first.LeaderLeast, first.LeaderMost));
        Assert.Equal(
            (true, 0L, 2000L, 20.0, 20L, (short?)90, 100, (bool?)true, 900, (bool?)true),
            (md5.Visible, md5.Seats.Size, md5.Guests.Size, md5.Guests.StayMinutes, md5.Racers, md5.BetPercent, md5.AudiencePeak, md5.ChatOn,
                md5.ChatPerHour, md5.TalkUnwatched));
        Assert.Equal(((bool?)true, (long?)200_000_000, (long?)800_000_000), (md5.TopOn, md5.LeaderLeast, md5.LeaderMost));
        Assert.Equal(CrowdDay.Shared, md5.Day);
        Assert.Equal((null, null, null, null), (md5.IconPermille, md5.HistoryLines, md5.TipEverySeconds, md5.TipsPerMinute));
        Assert.True(CrowdDay.HasAudience(2100));
        Assert.Empty(v773.Problems());
        Assert.Equal(v771.Version, v773.BaseVersion);
        var newest = read.Versions[^1].Games[2100];
        Assert.Equal(md5 with { Day = CrowdDay.Shared }, newest with { Day = CrowdDay.Shared });
        Assert.Equal(md5.Day, newest.Day);
    }

    [Fact]
    public async Task A_version_is_saved_as_its_bases_next_a_minute_ahead_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var admin = await AdminAsync(db);
        await using var office = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var newest = await NewestAsync(db);

        // The next of the newest, two minutes on: saved.
        await SaveAsync(office, newest + 1, newest, "now() + interval '2 minutes'", admin);
        Assert.Equal(newest + 1, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_settings_version"));

        // A second save on the same base asks for the same version: refused.
        var twice = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, newest + 1, newest, "now() + interval '3 minutes'", admin));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twice.SqlState);

        // A version that is not its base's next: refused.
        var skip = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, newest + 3, newest + 1, "now() + interval '3 minutes'", admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, skip.SqlState);

        // Under a minute ahead: a host may not have read it when it holds.
        var soon = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, newest + 2, newest + 1, "now() + interval '30 seconds'", admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, soon.SqlState);

        // The admin host may not change a version; nobody may.
        var update = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = office.CreateCommand($"UPDATE game.bot_settings_version SET note = 'x' WHERE version = {newest + 1}");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, update.SqlState);
        var owner = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = db.Admin.CreateCommand("UPDATE game.bot_game_settings SET racers = 99 WHERE version = 1");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal(PostgresErrorCodes.CheckViolation, owner.SqlState);
        var delete = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = db.Admin.CreateCommand($"DELETE FROM game.bot_settings_version WHERE version = {newest + 1}");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal(PostgresErrorCodes.CheckViolation, delete.SqlState);
    }

    [Fact]
    public async Task A_pending_version_is_cancelled_in_time_and_a_host_reads_it_gone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var admin = await AdminAsync(db);
        await using var office = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var newest = await NewestAsync(db);
        await SaveAsync(office, newest + 1, newest, "now() + interval '5 minutes'", admin);

        var store = new BotSettingsStore(db.App);
        var before = await store.ReadAsync(0, Always, Ct);
        Assert.Equal(newest + 1, before.Versions[^1].Version);
        Assert.Equal(before.Versions[^2].Games.Keys.Order(), before.Versions[^1].Games.Keys.Order());

        // The version before it: not the newest (and version 1 holds already): never cancelled.
        var late = await Assert.ThrowsAsync<PostgresException>(() => CancelAsync(office, newest, admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, late.SqlState);
        await CancelAsync(office, newest + 1, admin);

        // A host that knew the cancelled version reads its cancel; nothing new.
        var after = await store.ReadAsync(newest + 1, TimeSpan.FromHours(26), Ct);
        Assert.Empty(after.Versions);
        Assert.Contains(newest + 1, after.Cancelled);

        // A host's read: one row a host, written over.
        await store.ReportAsync("host-a", newest, newest + 1, null, Ct);
        await store.ReportAsync("host-a", newest, newest + 1, $"{newest + 1}: a rule", Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_settings_host"));
        Assert.Equal($"{newest + 1}: a rule", await db.ScalarAsync<string>("SELECT refused FROM game.bot_settings_host WHERE host = 'host-a'"));
    }

    private static async Task<long> AdminAsync(TestDatabase db) =>
        await db.ScalarAsync<long>(
            "INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret) " +
            "VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex')) RETURNING id");

    // The newest version the migrations left: 1 with the seed alone, more once a new game's migration added its version (§16).
    private static async Task<long> NewestAsync(TestDatabase db) => await db.ScalarAsync<long>("SELECT max(version) FROM game.bot_settings_version");

    // A version saved as the admin host saves it: the version, then its games (a copy of its base's), in one transaction.
    private static async Task SaveAsync(NpgsqlDataSource office, long version, long baseVersion, string effective, long admin)
    {
        await using var connection = await office.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(
            $"INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by) VALUES ({version}, {baseVersion}, {effective}, 25000, {admin})",
            connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(
            $"""
            INSERT INTO game.bot_game_settings
            SELECT {version}, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers, per_desk_most, bet_percent,
                   audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched, history_lines, tip_every_seconds, tips_per_minute, top_on,
                   leader_least, leader_most
              FROM game.bot_game_settings WHERE version = {baseVersion}
            """, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task CancelAsync(NpgsqlDataSource office, long version, long admin)
    {
        await using var command = office.CreateCommand($"INSERT INTO game.bot_settings_cancel (version, cancelled_by) VALUES ({version}, {admin})");
        await command.ExecuteNonQueryAsync(Ct);
    }
}
