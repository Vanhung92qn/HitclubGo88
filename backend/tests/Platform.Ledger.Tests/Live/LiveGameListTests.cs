using System.Globalization;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live games are ONE list kept in several places (live-core-10, Đợt Live 2): four CHECKs of the database (V450: the round
/// mirror, our rounds, the tips, the video tickets — the tickets with Sunwin's 316 besides) and the core's code
/// (<see cref="LiveFakeFeed.Games"/> here, LiveBettingOptions.LiveGames on the game host — LiveGamesTests there). A game in one
/// and not another is half in: its Dealer rounds mirrored and never bet on, or bet on and never tipped, or no driver at all. Every
/// list holds the same gids, and each live game has its lease row and its switch. The CHECKs admit four more, the Live games this line no
/// longer serves (Tài Xỉu Live 305, Xóc Đĩa Live 306, Volta S 325, Xóc Đĩa Jackpot 329: V736 took their switches and leases), until step 4
/// of docs/KE-HOACH-DON-SUNWIN.md narrows them: a receiver of the code before still writes their Dealer rows through the relay.
/// </summary>
public sealed class LiveGameListTests(PostgresFixture fixture)
{
    /// <summary>The Live games V736 took out of this line, which the CHECKs still admit.</summary>
    private static readonly int[] Retired = [305, 306, 325, 329];

    /// <summary>Of <see cref="Retired"/>, the jackpot games, which the jackpot money tables' CHECKs and their starts still name.</summary>
    private static readonly short[] RetiredJackpotGames = [305, 306, 329];

    /// <summary>The games that pay a jackpot.</summary>
    private static readonly short[] PayingGames = [324, 327];

    /// <summary>Each CHECK's gids, as "name=gid,gid,…", the four joined by '|' in the names' order.</summary>
    private const string ListsOfTheLiveGames =
        """
        SELECT string_agg(line, '|' ORDER BY line)
          FROM (SELECT c.conname || '=' || string_agg(m[1], ',' ORDER BY m[1]::int) AS line
                  FROM pg_constraint AS c
                 CROSS JOIN LATERAL regexp_matches(pg_get_constraintdef(c.oid), '([0-9]+)', 'g') AS m
                 WHERE c.connamespace = 'game'::regnamespace
                   AND c.conname IN ('ck_live_round_game', 'ck_live_bet_round_game', 'ck_live_tip_game', 'ck_live_video_token_game')
                 GROUP BY c.conname) AS lists
        """;

    [Fact]
    public async Task Every_list_of_the_live_games_holds_the_same_games_and_each_has_its_lease_and_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var games = LiveFakeFeed.Games.Order().ToArray();
        var list = string.Join(',', games.Select(game => game.ToString(CultureInfo.InvariantCulture)));
        var admitted = string.Join(',', games.Concat(Retired).Order().Select(game => game.ToString(CultureInfo.InvariantCulture)));
        var withSunwins316 = string.Join(',', games.Concat(Retired).Append(316).Order().Select(game => game.ToString(CultureInfo.InvariantCulture)));
        var retired = string.Join(',', Retired.Select(game => game.ToString(CultureInfo.InvariantCulture)));

        // It sees what it should: the nine and Đợt Live 2's four less the four V736 took, the gen-B portals' two (2305, 2306: V587), and no
        // game besides.
        Assert.Equal([313, 320, 321, 322, 323, 324, 327, 328, 435, 2305, 2306], games);
        Assert.Empty(games.Intersect(Retired));
        Assert.Equal(
            $"ck_live_bet_round_game={admitted}|ck_live_round_game={admitted}|ck_live_tip_game={admitted}|ck_live_video_token_game={withSunwins316}",
            await db.ScalarAsync<string>(ListsOfTheLiveGames));
        Assert.Equal((long)games.Length, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id IN ({list})"));
        Assert.Equal((long)games.Length, await db.ScalarAsync<long>($"SELECT count(*) FROM game.game_switch WHERE game_id IN ({list})"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT (SELECT count(*) FROM game.lease WHERE game_id IN ({retired})) + (SELECT count(*) FROM game.game_switch WHERE game_id IN ({retired}))"));
    }

    /// <summary>The two jackpot money tables' game CHECKs (V389 → V434 → V435), as "name=gid,gid,…" joined by '|' in the names' order.</summary>
    private const string ListsOfTheJackpotGames =
        """
        SELECT string_agg(line, '|' ORDER BY line)
          FROM (SELECT c.conname || '=' || string_agg(m[1], ',' ORDER BY m[1]::int) AS line
                  FROM pg_constraint AS c
                 CROSS JOIN LATERAL regexp_matches(pg_get_constraintdef(c.oid), '([0-9]+)', 'g') AS m
                 WHERE c.connamespace = 'game'::regnamespace
                   AND c.conname IN ('ck_live_jackpot_pop_game', 'ck_live_guest_close_game')
                 GROUP BY c.conname) AS lists
        """;

    /// <summary>
    /// The games that PAY a jackpot are another list kept twice (the C5 jackpot's step B): in code, the games of
    /// <see cref="LiveJackpotStore.Games"/> whose rules are <see cref="ILiveJackpotRules"/> (only those get the round driver's jackpot store);
    /// in the database, the money tables' two game CHECKs. A game that pays in code but not in the checks rolls every pop's INSERT back — the
    /// round sticks; one the checks admit that does not pay is a door left open. Both hold the C5 324 and 327 (step B1) — and the checks, until
    /// step 4, the three jackpot games V736 took (305, 306, 329), which pay nowhere: no switch, no lease, no rules.
    /// </summary>
    [Fact]
    public async Task The_jackpot_money_tables_admit_exactly_the_games_whose_rules_pay_a_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var catalog = new LiveRulesCatalog();
        var paying = LiveJackpotStore.Games.Where(game => catalog.RulesOf(game) is ILiveJackpotRules).Order().ToArray();
        var list = string.Join(',', paying.Concat(RetiredJackpotGames).Order().Select(game => game.ToString(CultureInfo.InvariantCulture)));

        // It sees what it should: the two paying games, and the two checks.
        Assert.Equal(PayingGames, paying);
        Assert.All(RetiredJackpotGames, game => Assert.Null(catalog.RulesOf(game)));
        // The guests of a close are kept for two games more: 2305 and 2306 share the pops of their source's jackpot on the shared one (V813).
        Assert.Equal($"ck_live_guest_close_game={list},2305,2306|ck_live_jackpot_pop_game={list}", await db.ScalarAsync<string>(ListsOfTheJackpotGames));

        // Each has its jackpot's start (V434, V435): the C5 tables not yet until a host that pays them decides; the three V736 took keep theirs.
        Assert.Equal(
            "305=-infinity,306=-infinity,324=infinity,327=infinity,329=infinity",
            await db.ScalarAsync<string>("SELECT string_agg(game_id || '=' || since::text, ',' ORDER BY game_id) FROM game.live_jackpot_start"));
    }
}
