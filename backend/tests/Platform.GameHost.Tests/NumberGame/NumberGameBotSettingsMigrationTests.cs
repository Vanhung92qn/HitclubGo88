using Npgsql;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.NumberGame;

/// <summary>
/// V901 on a database with bot settings (CLAUDE.md §4): a version made on the standing one with game 609's row — the guests of
/// docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6.1 —, every other game's as it stood, one every host takes; run again, nothing.
/// </summary>
public sealed class NumberGameBotSettingsMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228100000_NumberGame";
    private const string V901 = "20261228100100_NumberGameBotSettings";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_has_609s_row_and_every_other_game_as_it_stood()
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

                // 40 guests of 10 minutes = 80 places of the reserve less the big names (CrowdUses.Share), well under the 0.5 the hosts take.
                Assert.InRange(made.Crowd.Share(made.Crowd.Of(609)!, CrowdUseKind.Guests), 0.0031, 0.0034);

                var row = made.Games[609];
                Assert.Equal(CrowdDay.Shared, row.Day);
                Assert.Equal(
                    new BotGameSettings(
                        609, true, new CrowdPlace(0, 10), new CrowdPlace(40, 10), CrowdDay.Shared, 0, null, 3, 100, true, 240, null, false,
                        HistoryLines: 14),
                    row with { Day = CrowdDay.Shared });
                Assert.Equal(before.Games.Keys.Append((short)609).Order(), made.Games.Keys.Order());
                Assert.All(before.Games.Values, was =>
                {
                    Assert.Equal(was.Day, made.Games[was.GameId].Day);
                    Assert.Equal(was with { Day = CrowdDay.Shared }, made.Games[was.GameId] with { Day = CrowdDay.Shared });
                });

                await using var again = owner.CreateCommand(EmbeddedSql.Read("V901_number_game_bot_settings.sql"));
                await again.ExecuteNonQueryAsync(Ct);
                Assert.Equal(made.Version, await NewestAsync(owner));
            },
            end: V901);
    }

    private static async Task<long> NewestAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand("SELECT max(version) FROM game.bot_settings_version");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
