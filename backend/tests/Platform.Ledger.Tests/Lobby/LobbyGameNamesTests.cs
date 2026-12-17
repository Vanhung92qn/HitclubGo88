using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The names the server tells players a game by, against the games a migrated database holds (the lead, 2026-12-18): every game of
/// game.game_switch has a name of its own — the maintenance ticker's, the reckoning's — and every jackpot of such a game is named as the
/// game is, so its news and its mail never drop the game's name. A game or a pool added without a name turns these red.
/// </summary>
public sealed class LobbyGameNamesTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_game_the_switch_holds_has_a_name_players_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var games = await IdsAsync(db, "SELECT game_id FROM game.game_switch ORDER BY game_id");

        // It saw the games: the Sunwin-era ones and the Hitclub and Go88 ones alike.
        Assert.Contains((short)100, games);
        Assert.Contains((short)2100, games);
        Assert.Contains((short)2303, games);
        Assert.All(games, game => Assert.False(MaintenanceWords.NameOf(game).StartsWith("Game ", StringComparison.Ordinal), $"game {game}"));
    }

    [Fact]
    public async Task Every_jackpot_of_a_game_the_switch_holds_is_named_as_its_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var pools = await IdsAsync(
            db, "SELECT p.game_id FROM game.jackpot_pool AS p JOIN game.game_switch AS s ON s.game_id = p.game_id ORDER BY p.game_id");

        Assert.Contains((short)100, pools); // it saw the pools: Tài Xỉu's, whose pops went without news before
        Assert.All(pools, pool =>
        {
            Assert.NotEqual("Game bài", HistoryWords.ServiceOf(pool));
            Assert.Equal(HistoryWords.ServiceOf(pool), JackpotCodes.NameOf(pool));
        });
    }

    private static async Task<List<short>> IdsAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var ids = new List<short>();
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetInt16(0));
        }

        return ids;
    }
}
