using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// V834 over a database that already has banners (CLAUDE.md §4: a backfill tried on an EMPTY template is a false green): the version lands
/// on a table holding a row of every shape the standing CHECKs allow — off, on, with a window, and one of each tap that takes an argument —
/// and every one of them stays a banner, in its place, with no line; the page's list still reads them; and the new CHECK then holds for what
/// comes after.
/// </summary>
public sealed class LobbyEventPopupMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228000300_LobbyNewsState";
    private const string V834 = "20261228000400_LobbyEventPopup";

    // A banner with a line, a banner turned into an event without one, and an event that keeps Sunwin's link: each refused by the new CHECK.
    private static readonly string[] Refused =
    [
        "UPDATE game.lobby_banner SET title = 'Tin' WHERE position = 1",
        "UPDATE game.lobby_banner SET spot = 1 WHERE position = 1",
        "UPDATE game.lobby_banner SET spot = 1, title = 'Tin' WHERE position = 2",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_version_lands_on_a_table_of_banners_and_leaves_every_one_of_them_a_banner()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // One of every shape, as production holds them: Sunwin's action and this line's tap, on and off, with and without a window.
                await RunAsync(owner, """
                    INSERT INTO game.lobby_banner (position, image, image_type, width, height, action, link, game_id, tap, tap_arg, enabled, starts_at, ends_at, created_by)
                    VALUES (1, '\x89504e470d0a1a0a'::bytea, 1, 516, 846, 0, NULL, NULL, 0, NULL, false, NULL, NULL, 'admin:owner'),
                           (2, '\x89504e470d0a1a0a'::bytea, 1, 516, 846, 1, 'https://a.example.com/x', NULL, 1, 'https://a.example.com/x', true, NULL, NULL, 'admin:owner'),
                           (3, '\xffd8ff'::bytea, 2, 516, 846, 2, NULL, 422, 2, 'vgmn_100', true, now() - interval '1 day', now() + interval '1 day', 'admin:owner'),
                           (4, '\x89504e470d0a1a0a'::bytea, 1, 516, 846, 0, NULL, NULL, 17, 'passcode', false, now() + interval '1 day', NULL, 'admin:owner'),
                           (5, '\x89504e470d0a1a0a'::bytea, 1, 516, 846, 0, NULL, NULL, 3, NULL, true, NULL, now() - interval '1 hour', 'admin:owner')
                    """);
                Assert.Equal(5L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.lobby_banner"));
            },
            async owner =>
            {
                // Every row is a banner still: spot 0, no line, its place and its tap as they were.
                Assert.Equal(
                    "1:0:0,2:1:1,3:2:2,4:17:0,5:3:0",
                    await ScalarAsync<string>(
                        owner,
                        "SELECT string_agg(position || ':' || tap || ':' || action, ',' ORDER BY position) FROM game.lobby_banner WHERE spot = 0 AND title IS NULL"));
                Assert.Equal(5L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.lobby_banner"));
                Assert.Equal(5L, await ScalarAsync<long>(owner, "SELECT jsonb_array_length(game.admin_lobby_banners())::bigint"));

                // And the new CHECK has the last word on what comes next: a banner with a line, and an event without one, are both refused.
                foreach (var sql in Refused)
                {
                    await using var command = owner.CreateCommand(sql);
                    var refused = await Assert.ThrowsAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync(Ct));
                    Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
                }
            },
            end: V834);
    }

    private static async Task RunAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"No value: {sql}"));
    }
}
