using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Platform.Core.Ledger;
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
    /// <summary>The games of the Sunwin wire: a migrated database holds their switches, and neither portal of this line opens one.</summary>
    private static readonly short[] SunwinWire = [1, 2, 4, 5, 7, 8, 400, 407, 420];

    /// <summary>
    /// The games with no auto-lose of their own: the card tables, whose hands are set on "Can thiệp game bài"; the live games, whose result is
    /// the dealer's; Lô Đề 302, whose sheet is the state's; Lô Đề Siêu Tốc 2303, by the decision of 2026-12-26 (HOP-DONG-LO-DE.md §15).
    /// </summary>
    private static readonly short[] NoAutoLose =
        [6, 302, 313, 320, 321, 322, 323, 324, 327, 328, 435, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 2303, 2305, 2306, 3001];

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
        Assert.Equal(played, IdsOf(offered.Groups[1].Value).Order());
    }

    /// <summary>
    /// The groups of the "Cấm game" and "Khoá chat" dialogs (gameNames.ts): every game the portals play, each in one group. A game in none
    /// cannot be banned from the panel; 43 of the 66 were in none until 2026-12-29.
    /// </summary>
    [Fact]
    public async Task The_admins_ban_dialog_offers_every_game_the_portals_play_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = (await IdsAsync(db, "SELECT game_id FROM game.game_switch ORDER BY game_id")).Except(SunwinWire).ToArray();
        var source = await AdminPageSourceAsync("gameNames.ts");
        var groups = source[source.IndexOf("export const GAME_FAMILIES", StringComparison.Ordinal)..source.IndexOf("export function gameNameOf", StringComparison.Ordinal)];

        Assert.Contains((short)635, played);
        Assert.Equal(played, IdLists().Matches(groups).SelectMany(list => IdsOf(list.Groups[1].Value)).Order());
    }

    /// <summary>
    /// The "Mở game" list of the "Banner sảnh" page (Banners.tsx): every tile the server lets a banner open, each named once. A tile without
    /// a line there is offered by its bare id, as kts_9775 was until 2026-12-29.
    /// </summary>
    [Fact]
    public async Task The_admins_banner_page_names_every_tile_a_banner_may_open_once()
    {
        var source = await AdminPageSourceAsync("Banners.tsx");
        var list = source[source.IndexOf("const TILES", StringComparison.Ordinal)..source.IndexOf("const ERRORS", StringComparison.Ordinal)];
        var named = NamedTile().Matches(list).Select(line => line.Groups[1].Value).ToArray();

        Assert.Contains("gp-slot-aztec", named);
        Assert.Equal(BannerTapTargets.Tiles.Order(StringComparer.Ordinal), named.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The rows of the "Auto thua" page (AutoLose.tsx, and cc30Slots.ts for the family it reads there): every game the portals play but the
    /// ones with no auto-lose, each once. Sicbo Dragon, Sicbo Super, Baccarat Classic and Bầu Cua Mini read the dial at every close and had
    /// no row to set it on until 2026-12-29.
    /// </summary>
    [Fact]
    public async Task The_admins_auto_lose_page_has_a_row_for_every_game_with_the_dial()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var games = await IdsAsync(db, "SELECT game_id FROM game.game_switch ORDER BY game_id");
        var page = AutoLoseLists().Matches(await AdminPageSourceAsync("AutoLose.tsx"));
        var rows = page.Where(list => list.Groups[1].Value != "BIG_SLOTS").SelectMany(list => IdsOf(list.Groups[2].Value))
            .Concat(Cc30SlotEntry().Matches(await AdminPageSourceAsync("cc30Slots.ts")).Select(entry => short.Parse(entry.Groups[1].Value, CultureInfo.InvariantCulture)));

        // It read the page's four lists (and the big slots', a label of two of them), and nothing named here has left the switches.
        Assert.Equal(["SUPPORTED", "PORTAL_SUPPORTED", "SLOT_IDS", "BIG_SLOTS", "PLINKO_IDS"], page.Select(list => list.Groups[1].Value));
        Assert.Empty(NoAutoLose.Concat(SunwinWire).Except(games));
        Assert.Equal(games.Except(SunwinWire).Except(NoAutoLose), rows.Order());
    }

    /// <summary>
    /// The page of a player names what each entry of its main account came from: a game, by game.admin_reference_game (V540, V1133), or a
    /// line of its own (gameNames.ts, REFERENCE_NAMES). The rounds of nine games read "Loại 39" there, or a dash, until 2026-12-29.
    /// </summary>
    [Fact]
    public async Task Every_reference_a_wallets_money_can_have_is_named_on_the_admins_page_of_a_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var kinds = typeof(LedgerReferenceKind).GetFields(BindingFlags.Public | BindingFlags.Static)
            .ToDictionary(field => field.Name, field => (short)field.GetRawConstantValue()!);
        var function = await db.ScalarAsync<string>("SELECT pg_get_functiondef('game.admin_reference_game(smallint, bigint)'::regprocedure)");
        var ofAGame = KindOfAGame().Matches(function).Select(line => short.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
        var source = await AdminPageSourceAsync("gameNames.ts");
        var list = source[source.IndexOf("export const REFERENCE_NAMES", StringComparison.Ordinal)..source.IndexOf("export const TRANSACTION_NAMES", StringComparison.Ordinal)];
        var named = NamedGame().Matches(list).Select(line => short.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
        // The moves between the house's own accounts: in no player's wallet.
        short[] houses = [LedgerReferenceKind.CardRakeCollection, LedgerReferenceKind.HouseFundMove, LedgerReferenceKind.PromoBudgetMove];

        // It saw both lists, and every table of the function may be read by the function's owner.
        Assert.Contains(LedgerReferenceKind.GameRound, ofAGame);
        Assert.Contains(LedgerReferenceKind.SafeTransfer, named);
        foreach (var kind in ofAGame)
        {
            Assert.True(await db.ScalarAsync<bool>(string.Create(CultureInfo.InvariantCulture, $"SELECT game.admin_reference_game({kind}::smallint, 0) IS NULL")));
        }

        Assert.DoesNotContain(kinds, kind => !ofAGame.Contains(kind.Value) && !named.Contains(kind.Value) && !houses.Contains(kind.Value));
    }

    /// <summary>
    /// The lifetime of the same page counts each game's rounds, and once: by the statistics (report.round_positions; a card table's stack by
    /// report.stack_round_positions), or from the game's own rows (game.admin_player_lifetime, V1133). The same nine games were in neither.
    /// </summary>
    [Fact]
    public async Task Every_games_rounds_are_counted_once_in_the_lifetime_of_a_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        async Task<string> DefinitionAsync(string function) => (await db.ScalarAsync<string>($"SELECT pg_get_functiondef('{function}'::regprocedure)"))!;
        var statistics = await DefinitionAsync("report.round_positions(timestamptz, timestamptz, bigint[])")
            + await DefinitionAsync("report.stack_round_positions(timestamptz, timestamptz, bigint[])");
        var page = await DefinitionAsync("game.admin_player_lifetime(bigint)");
        // Of a game, and no round of it: a sitting's chips, a pop, a tip — and Poker AOF, which no portal of this line plays.
        string[] noRounds = ["card_seat", "jackpot_pop", "live_tip", "poker_hand", "poker_seat"];
        var rounds = TableOfAGame().Matches(await DefinitionAsync("game.admin_reference_game(smallint, bigint)"))
            .Select(line => line.Groups[1].Value).Distinct().Except(noRounds).ToList();

        Assert.Contains("round", rounds);
        Assert.Contains("batmon_round", rounds);
        Assert.All(rounds, table => Assert.Single(new[] { statistics, page }, definition => definition.Contains($"game.{table} AS ", StringComparison.Ordinal)));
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

    [GeneratedRegex(@"^\s+WHEN (\d+)\s+THEN ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex KindOfAGame();

    [GeneratedRegex(@"^\s+WHEN \d+\s+THEN \(SELECT \w\.game_id FROM game\.(\w+) AS ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TableOfAGame();

    [GeneratedRegex(@"^export const CARD_GAMES: readonly number\[\] = \[([\d, ]+)\]\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CardGamesOffered();

    [GeneratedRegex(@"^\s+'?([a-z]+[_-][\w-]+)'?: '[^']+',\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamedTile();

    [GeneratedRegex(@"games: \[([\d, ]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex IdLists();

    [GeneratedRegex(@"^const (\w+): readonly number\[\] = \[([\d, ]+)\]\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AutoLoseLists();

    [GeneratedRegex(@"^  (\d+): \{\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Cc30SlotEntry();

    private static IEnumerable<short> IdsOf(string list) => list.Split(',').Select(id => short.Parse(id.Trim(), CultureInfo.InvariantCulture));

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
