using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// V845 on a database with bot settings (CLAUDE.md §4): a version made on the standing one with game 2303's row, every other game's as it
/// stood, one every host takes; run again, nothing.
/// </summary>
public sealed class LoDeMd5BotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261227232000_TaiXiuMd5AdminStrings";
    private const string V845 = "20261228180000_LoDeMd5BotSettings";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_2303s_row_and_every_other_game_as_it_stood()
    {
        long standing = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner => standing = await NewestAsync(owner),
            async owner =>
            {
                var read = await new BotSettingsStore(owner).ReadAsync(0, TimeSpan.FromDays(3650), Ct);
                var before = read.Versions.Single(version => version.Version == standing);
                var made = read.Versions[^1];
                Assert.Equal((standing + 1, standing, before.Reserve), (made.Version, made.BaseVersion, made.Reserve));
                Assert.Empty(made.Problems());
                Assert.InRange(made.Crowd.Share(made.Crowd.Of(2303)!, CrowdUseKind.Guests), 0.0064, 0.0066);

                var row = made.Games[2303];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        2303, true, new CrowdPlace(0, 10), new CrowdPlace(80, 10), CrowdDay.Shared, 0, null, null, 100, true, 300, null, true, HistoryLines: 30),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(before.Games.Keys.Append((short)2303).Order(), made.Games.Keys.Order());
                Assert.All(before.Games.Values, was =>
                {
                    Assert.Equal(was.Day, made.Games[was.GameId].Day);
                    Assert.Equal(was with { Day = CrowdDay.Shared }, made.Games[was.GameId] with { Day = CrowdDay.Shared });
                });

                await using var again = owner.CreateCommand(EmbeddedSql.Read("V845_lode_md5_bot_settings.sql"));
                await again.ExecuteNonQueryAsync(Ct);
                Assert.Equal(made.Version, await NewestAsync(owner));
            },
            end: V845);
    }

    private static async Task<long> NewestAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand("SELECT max(version) FROM game.bot_settings_version");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
