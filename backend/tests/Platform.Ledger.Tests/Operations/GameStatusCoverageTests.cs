using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The worker's <c>game-status</c> reads every table of rounds a driver runs (<see cref="GameSwitchStore.StatusSql"/>): the
/// deploy's game probe asks it of every game with a switch, and a running game whose rounds it does not read says "no
/// round" — the probe fails, the deploy ends unrecorded. Sicbo did it once game 407 was opened (2026-10-12), Bầu Cua once
/// game 16 was (2026-10-15): each came with a table of its own that the statement did not read. A table of driven rounds
/// is one of the game schema's with a game, a status, an opening and a close; a game its tables deal (game.card_round) has
/// no opening nor close, and the probe knows it by game.card_game.
/// </summary>
public sealed class GameStatusCoverageTests(PostgresFixture fixture)
{
    private const string DrivenRoundTables =
        """
        SELECT string_agg(driven.name, ',' ORDER BY driven.name)
          FROM (SELECT 'game.' || c.table_name AS name
                  FROM information_schema.columns AS c
                 WHERE c.table_schema = 'game' AND c.column_name IN ('game_id', 'status', 'opens_at', 'closes_at')
                 GROUP BY c.table_name
                HAVING count(DISTINCT c.column_name) = 4) AS driven
        """;

    [Fact]
    public async Task Every_table_of_rounds_a_driver_runs_is_one_game_status_reads()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var tables = (await db.ScalarAsync<string>(DrivenRoundTables)).Split(',');

        // The query finds what it should: Tài Xỉu's, Sicbo's and Bầu Cua's, never the rounds the card tables deal.
        Assert.Contains("game.round", tables);
        Assert.Contains("game.sicbo_round", tables);
        Assert.Contains("game.baucua_round", tables);
        Assert.Contains("game.rongho_round", tables);
        Assert.Contains("game.baccarat_round", tables);
        Assert.Contains("game.roulette_round", tables);
        Assert.Contains("game.aviator_round", tables);
        Assert.Contains("game.sunrong_round", tables);
        Assert.Contains("game.qilin_round", tables);
        Assert.Contains("game.blackjack_round", tables);
        Assert.Contains("game.xeng_round", tables);
        Assert.Contains("game.keno_round", tables);
        Assert.Contains("game.keno_twenty_of_eighty_round", tables);
        Assert.Contains("game.batmon_round", tables);
        Assert.Contains("game.tamhoa_round", tables);
        Assert.Contains("game.hachong_round", tables);
        Assert.Contains("game.russianroulette_round", tables);
        Assert.Contains("game.longtu_round", tables);
        Assert.Contains("game.xidach_round", tables);
        Assert.Contains("game.live_bet_round", tables);
        Assert.DoesNotContain("game.card_round", tables);
        foreach (var table in tables)
        {
            Assert.True(
                GameSwitchStore.StatusSql.Contains($"FROM {table} AS n WHERE n.game_id = s.game_id", StringComparison.Ordinal),
                $"{table} holds a driver's rounds and game-status does not read it: its game, once opened, says \"no round\" and the "
                + "deploy's game probe fails. Read its newest round in GameSwitchStore.StatusSql, in the shape of the others.");
        }
    }

    /// <summary>
    /// The probe judges a game by its driver and its rounds, unless the database says that none drives it: hosted by its tables, played spin by
    /// spin, or served by each player's own session (the two questions of deploy/scripts/game-probe.sh). A game with no lease row that is none
    /// of these is "driven by nobody" once it is opened, and the deploy ends red: Plinko 608 came that way, and was closed still (V846).
    /// </summary>
    [Fact]
    public async Task Every_game_of_the_switch_has_a_lease_or_is_one_the_probe_is_told_needs_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var unjudged = await db.ScalarAsync<string>(
            """
            SELECT coalesce(string_agg(s.game_id::text, ', ' ORDER BY s.game_id), 'none')
              FROM game.game_switch AS s
             WHERE s.game_id NOT IN (SELECT game_id FROM game.lease
                                     UNION SELECT game_id FROM game.card_game UNION SELECT game_id FROM game.poker_level
                                     UNION SELECT game_id FROM game.slot_pool UNION SELECT game_id FROM game.session_game)
            """);

        Assert.Equal("none", unjudged);
    }
}
