using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings' tables on PostgreSQL (V440, V441; docs/THIET-KE-QUAN-LY-BOT.md §4): the seed is what the hosts ran with, a host
/// reads it, a version is saved only as the next of its base and a minute or more ahead, never changed afterwards, cancelled only
/// in time; each host's read lands as one row.
/// </summary>
public sealed class BotSettingsDatabaseTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seed_is_its_mirror_and_holds_every_rule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var read = await new BotSettingsStore(db.App).ReadAsync(0, TimeSpan.FromHours(26), Ct);

        var seed = Assert.Single(read.Versions);
        Assert.Equal(1, seed.Version);
        Assert.Null(seed.BaseVersion);
        Assert.Empty(seed.Problems());

        // The migration holds exactly what the tests read as production's (SeedBotSettings, written from V441 by a script): every game,
        // every knob, its day — the compose file's crowd lines as they were (the lead read production's: the same), now gone from it.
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
        Assert.Equal(26, seed.Games.Count);
    }

    [Fact]
    public async Task A_version_is_saved_as_its_bases_next_a_minute_ahead_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var admin = await AdminAsync(db);
        await using var office = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        // The next of version 1, two minutes on: saved.
        await SaveAsync(office, 2, 1, "now() + interval '2 minutes'", admin);
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_settings_version"));

        // A second save on the same base asks for the same version: refused.
        var twice = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, 2, 1, "now() + interval '3 minutes'", admin));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twice.SqlState);

        // A version that is not its base's next: refused.
        var skip = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, 4, 2, "now() + interval '3 minutes'", admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, skip.SqlState);

        // Under a minute ahead: a host may not have read it when it holds.
        var soon = await Assert.ThrowsAsync<PostgresException>(() => SaveAsync(office, 3, 2, "now() + interval '30 seconds'", admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, soon.SqlState);

        // The admin host may not change a version; nobody may.
        var update = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = office.CreateCommand("UPDATE game.bot_settings_version SET note = 'x' WHERE version = 2");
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
            await using var command = db.Admin.CreateCommand("DELETE FROM game.bot_settings_version WHERE version = 2");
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
        await SaveAsync(office, 2, 1, "now() + interval '5 minutes'", admin);

        var store = new BotSettingsStore(db.App);
        var before = await store.ReadAsync(0, TimeSpan.FromHours(26), Ct);
        Assert.Equal([1L, 2L], before.Versions.Select(version => version.Version));
        Assert.Equal(26, before.Versions[1].Games.Count);

        // Version 1 holds already: too late to cancel (and not the newest).
        var late = await Assert.ThrowsAsync<PostgresException>(() => CancelAsync(office, 1, admin));
        Assert.Equal(PostgresErrorCodes.CheckViolation, late.SqlState);
        await CancelAsync(office, 2, admin);

        // A host that knew version 2 reads its cancel; nothing new.
        var after = await store.ReadAsync(2, TimeSpan.FromHours(26), Ct);
        Assert.Empty(after.Versions);
        Assert.Contains(2L, after.Cancelled);

        // A host's read: one row a host, written over.
        await store.ReportAsync("host-a", 1, 2, null, Ct);
        await store.ReportAsync("host-a", 1, 2, "2: a rule", Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_settings_host"));
        Assert.Equal("2: a rule", await db.ScalarAsync<string>("SELECT refused FROM game.bot_settings_host WHERE host = 'host-a'"));
    }

    private static async Task<long> AdminAsync(TestDatabase db) =>
        await db.ScalarAsync<long>(
            "INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret) " +
            "VALUES ('owner', 'Owner', repeat('h', 40), decode(repeat('00', 32), 'hex')) RETURNING id");

    // A version saved as the admin host saves it: the version, then its games (a copy of version 1's), in one transaction.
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
              FROM game.bot_game_settings WHERE version = 1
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
