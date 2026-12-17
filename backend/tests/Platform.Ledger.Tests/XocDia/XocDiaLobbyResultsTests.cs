using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// The road of the Xóc Đĩa lobby tile (phiếu A F2, the lead of the portals 17/12), on real PostgreSQL through the runtime role: the white
/// counts (<c>rt</c>) of ONE table's SETTLED rounds of 2009, oldest first by the table's round number — never a round merely closed, nor one
/// voided, nor another table's or another version's —, the newest ones when there are more, and nothing while the version's switch is closed.
/// </summary>
public sealed class XocDiaLobbyResultsTests(PostgresFixture fixture)
{
    private const short SevenGates = 2009;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_xoc_dia_tiles_road_is_one_tables_settled_white_counts_oldest_first_and_nothing_while_its_switch_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var road = new XocDiaLobbyResults(db.App, SevenGates, room: 0);
        // 2009 comes in closed (V585): no row, whatever its rounds.
        Assert.Null(await road.ReadAsync(10, Ct));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SevenGates, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(Array.Empty<int>(), await road.ReadAsync(10, Ct));

        // Table 0 (the table of 100): settled rounds 1..4 with 0, 3, 4 and 1 white coins, laid out of order; round 5 voided, round 6 closed
        // with its coins (the bowl not yet opened). Table 1 and Xóc Đĩa 9 (the classic, Sunwin's) have settled rounds too.
        await LayRoundsAsync(
            db,
            """
            (2009, 0, 3, 3, 1, 1, 1, 1), (2009, 0, 1, 3, 0, 0, 0, 0), (2009, 0, 4, 3, 0, 1, 0, 0), (2009, 0, 2, 3, 1, 1, 0, 1),
            (2009, 0, 5, 4, 1, 1, 0, 0), (2009, 0, 6, 2, 1, 0, 0, 0),
            (2009, 1, 1, 3, 1, 1, 0, 0), (2009, 1, 2, 3, 1, 1, 0, 0),
            (9, 0, 7, 3, 1, 1, 0, 0)
            """);

        Assert.Equal("0,3,4,1", string.Join(',', (await road.ReadAsync(10, Ct))!));
        // The newest ones when there are more, still oldest first.
        Assert.Equal("4,1", string.Join(',', (await road.ReadAsync(2, Ct))!));
        // Another table's road is its own.
        Assert.Equal("2,2", string.Join(',', (await new XocDiaLobbyResults(db.App, SevenGates, room: 1).ReadAsync(10, Ct))!));

        // Its switch closed: no row at all.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SevenGates, open: false, "the tests", "closed for the tests", Ct));
        Assert.Null(await road.ReadAsync(10, Ct));
    }

    /// <summary>
    /// Rounds laid as they ended, each (game, room, number, status, four coins: 0 red, 1 white), their times, freeze, settlement or void as
    /// the status has them and their commitment the CHECK's (V023) — written by the owner: the store writes a round only from its open.
    /// </summary>
    private static async Task LayRoundsAsync(TestDatabase db, string values)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           closed_at, settled_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
            SELECT g.game_id, g.room, g.gn, g.status, 100,
                   t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds', t + interval '31 seconds',
                   CASE WHEN g.status <> 1 THEN t + interval '23 seconds' END,
                   CASE WHEN g.status = 3 THEN t + interval '23.5 seconds' END,
                   CASE WHEN g.status = 4 THEN t + interval '24 seconds' END,
                   g.c1, g.c2, g.c3, g.c4, k, md5(g.c1::text || '-' || g.c2::text || '-' || g.c3::text || '-' || g.c4::text || '|' || k)
              FROM (VALUES {values}) AS g(game_id, room, gn, status, c1, c2, c3, c4),
                   (SELECT now() - interval '1 hour' AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed
            """);
        Assert.Equal(9, await command.ExecuteNonQueryAsync(Ct));
    }
}
