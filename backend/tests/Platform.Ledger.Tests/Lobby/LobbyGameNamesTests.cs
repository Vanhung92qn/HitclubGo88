using System.Globalization;
using System.Text.RegularExpressions;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The names the server tells players a game by, against the games a migrated database holds (the lead, 2026-12-18): every game of
/// game.game_switch has a name of its own — the maintenance ticker's, the reckoning's — and every jackpot of such a game is named as the
/// game is, so its news and its mail never drop the game's name. A game or a pool added without a name turns these red.
/// </summary>
public sealed partial class LobbyGameNamesTests(PostgresFixture fixture)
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

    /// <summary>The admin pages' own list (gameNames.ts): a game without a line there reads "Game 633" in the player's detail, the games' switches, the bot settings.</summary>
    [Fact]
    public async Task Every_game_the_switch_holds_has_a_name_on_the_admins_pages()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var games = await IdsAsync(db, "SELECT game_id FROM game.game_switch ORDER BY game_id");
        var source = await AdminPageSourceAsync("gameNames.ts");
        var list = source[source.IndexOf("GAME_NAMES", StringComparison.Ordinal)..source.IndexOf("GAME_FAMILIES", StringComparison.Ordinal)];
        var named = NamedGame().Matches(list).Select(line => short.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();

        Assert.Contains((short)100, named);
        Assert.Contains((short)634, games);
        Assert.DoesNotContain(games, game => !named.Contains(game));
    }

    /// <summary>
    /// The filters of the "Game bài" pages and the form of a set hand (cardGames.ts): every card game the portals play, and none of the
    /// Sunwin wire's six. The seven versions the portals play were in no filter until 2026-12-29.
    /// </summary>
    [Fact]
    public async Task The_admins_card_pages_offer_every_card_game_the_portals_play()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await IdsAsync(db, "SELECT game_id FROM game.card_game WHERE game_id NOT IN (1, 2, 4, 5, 7, 8) ORDER BY game_id");
        var offered = CardGamesOffered().Match(await AdminPageSourceAsync("cardGames.ts"));

        Assert.True(offered.Success, "cardGames.ts lists the card games as `export const CARD_GAMES: readonly number[] = [ … ]`");
        Assert.Contains((short)2004, played);
        Assert.Equal(played, offered.Groups[1].Value.Split(',').Select(id => short.Parse(id.Trim(), CultureInfo.InvariantCulture)).Order());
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

    [GeneratedRegex(@"^  (\d+): '[^']+',\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamedGame();

    [GeneratedRegex(@"^export const CARD_GAMES: readonly number\[\] = \[([\d, ]+)\]\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CardGamesOffered();

    private static Task<string> AdminPageSourceAsync(string name) =>
        File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "backend", "src", "Platform.Admin", "web", "src", name), Ct);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CLAUDE.md")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root is not above the tests.");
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
