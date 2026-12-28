using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Plinko's own bet history (<c>vgs_270</c>; docs/cong/go88/HOP-DONG-PLINKO.md §12.1), the menu's "Lịch sử cược" in the scene, through the real
/// API of a hitclub portal: a row a spin of either kind and, among them by time, a "Thử Vận May" that lost — newest first, a page at a time, the
/// player's own alone —, each as the cell reads it (T648/LSCPlinkoItem.ts), its <c>game_your_bet</c> the JSON string its detail popup reads
/// (T648/LSCPlinkoDetail.ts, LSCPlinkoDetailItem.ts), with every column that popup prints unguarded.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    // Twenty free balls: three in the middle bin, ten at one step (x0.2), four at two (x0.5), two at three (x2), one at four (x6).
    private const string TwentyBalls = "[0,0,0,1,1,1,1,1,1,1,1,1,1,2,2,2,2,3,3,4]";

    [Fact]
    public async Task Plinko_s_history_is_a_row_a_spin_and_a_lost_try_with_the_detail_its_popup_reads()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histpk01", "histshowpk1");
        var other = await SignUpAsync(api, "histpk02", "histshowpk2");
        await PlinkoAsync(api.Db, "UPDATE game.game_switch SET open = true WHERE game_id = 608");

        // Mine, oldest first. A: ten balls of 1,000 that all fell in the middle: nothing back. B: ten of 1,000 (x0.2 twice, x6 once), the wheel's
        // BONUS and its mini game: a first round of one level with a wheel at x0.5, a second of two levels whose last pops 5,000,000. C: a try at
        // 500 that lost. D: a try at 500 that won, its mini game one level. Theirs: a spin, in their history alone.
        await PlinkoSpinAsync(api.Db, 9201, me.PlayerId, 1, 1_000, "{0,0,0,0,0,0,0,0,0,0}", null, null, 0, 0, 0, 0, "2026-12-29T01:00:00Z");
        await PlinkoSpinAsync(
            api.Db, 9202, me.PlayerId, 1, 1_000, "{0,0,0,0,0,0,0,1,1,4}", 0,
            $$"""{"r":[{"l":[{"s":{{TwentyBalls}},"w":5000}],"j":false},{"l":[{"s":{{TwentyBalls}}},{"s":{{TwentyBalls}}}],"j":true}]}""",
            6_400, 0, 42_500, 5_000_000, "2026-12-29T01:01:00Z");
        await PlinkoTryAsync(api.Db, me.PlayerId, 500, "2026-12-29T01:02:00Z");
        await PlinkoSpinAsync(
            api.Db, 9203, me.PlayerId, 2, 500, "{}", null, $$"""{"r":[{"l":[{"s":{{TwentyBalls}}}],"j":false}]}""", 0, 0, 7_000, 0, "2026-12-29T01:03:00Z");
        await PlinkoSpinAsync(api.Db, 9204, other.PlayerId, 1, 100, "{7,0,0,0,0,0,0,0,0,0}", 20_000, null, 100_000, 200, 0, 0, "2026-12-29T01:04:00Z");

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgs_270");
        var (rows, total) = AssertPage(page);
        Assert.Equal(4, total);
        Assert.Equal(4, rows.Count);

        const string Level = """ "nB":20,"wA02M":10,"wA05M":4,"wA2M":2,"wA6M":1,"wA25M":0,"wA150M":0,"wA1000M":0 """;
        AssertPlinkoRow(rows[0], 9203, "2026-12-29T01:03:00Z", 500, 0, 7_000, "Win",
            $$"""{"sid":9203,"b":500,"tWA":7000,"jpa":0,"mNs":{"mNG1":[{ {{Level}},"cLv":1,"wA":7000,"wALw":0}]} }""");
        // A try that lost has no spin: no number, no detail, and "Lose" beside a stake of 0 is what the cell words "Thử vận may" with a 0.
        AssertPlinkoRow(rows[1], 0, "2026-12-29T01:02:00Z", 500, 0, 0, "Lose", yourBet: null);
        AssertPlinkoRow(rows[2], 9202, "2026-12-29T01:01:00Z", 1_000, 10_000, 5_048_900 - 10_000, "Win",
            $$"""
            {"sid":9202,"b":1000,"tWA":5048900,"jpa":5000000,
             "mG":{"nB":10,"wA02M":2,"wA05M":0,"wA2M":0,"wA6M":1,"wA25M":0,"wA150M":0,"wA1000M":0,"wA":6400,"wALw":0,"lWBns":0},
             "mNs":{"mNG1":[{ {{Level}},"cLv":1,"wA":14000,"wALw":500,"lWBns":0.5}],
                    "mNG2":[{ {{Level}},"cLv":1,"wA":14000,"wALw":0},{ {{Level}},"cLv":2,"wA":14000,"wALw":0,"Js":5000000}]} }
            """);
        AssertPlinkoRow(rows[3], 9201, "2026-12-29T01:00:00Z", 1_000, 10_000, -10_000, "Lose",
            """{"sid":9201,"b":1000,"tWA":0,"jpa":0,"mG":{"nB":10,"wA02M":0,"wA05M":0,"wA2M":0,"wA6M":0,"wA25M":0,"wA150M":0,"wA1000M":0,"wA":0,"wALw":0}}""");

        // A page of two, skipping one: the lost try and the spin before it, the same total.
        using var middle = await HistoryAsync(client, me.Session, from: 1, size: 2, "vgs_270");
        var (middleRows, middleTotal) = AssertPage(middle);
        Assert.Equal(4, middleTotal);
        Assert.Equal([0L, 9202L], middleRows.Select(row => row.GetProperty("_source").GetProperty("id").GetInt64()));

        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgs_270");
        AssertPlinkoRow(Assert.Single(AssertPage(theirs).Rows), 9204, "2026-12-29T01:04:00Z", 100, 1_000, 99_200, "Win",
            """{"sid":9204,"b":100,"tWA":100200,"jpa":0,"mG":{"nB":10,"wA02M":0,"wA05M":0,"wA2M":0,"wA6M":0,"wA25M":0,"wA150M":0,"wA1000M":1,"wA":100000,"wALw":200,"lWBns":2}}""");
    }

    /// <summary>A row as the cell reads it: every key and no other, the detail compared as the JSON the popup parses.</summary>
    private static void AssertPlinkoRow(JsonElement row, long id, string at, long betValue, long stake, long net, string ticket, string? yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        string[] keys = ["id", "created_time_ts", "game_stake", "game_winlost", "game_ticket_status", "game_bet_value"];
        AssertKeys(source, yourBet is null ? keys : [.. keys, "game_your_bet"]);
        Assert.Equal(id, source.GetProperty("id").GetInt64());
        Assert.Equal(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(
            (betValue, stake, net, ticket),
            (source.GetProperty("game_bet_value").GetInt64(), source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(),
                source.GetProperty("game_ticket_status").GetString()));
        if (yourBet is not null)
        {
            var told = source.GetProperty("game_your_bet").GetString()!;
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(yourBet), JsonNode.Parse(told)), told);
        }
    }

    /// <summary>One row of game.plinko_spin as its store writes it (V890): <paramref name="steps"/> an array literal, <paramref name="mini"/> its own JSON.</summary>
    private static Task PlinkoSpinAsync(
        TestDatabase db, long id, long playerId, short kind, long stake, string steps, int? wheelBp, string? mini, long bins, long wheel, long miniWon,
        long jackpot, string at)
    {
        var balls = kind == 1 ? 10 : 0;
        return PlinkoAsync(db, $"""
            INSERT INTO game.plinko_spin (id, request_id, kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet, steps,
                                          wheel_bp, mini, bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won, meter_points,
                                          outcome_from, created_at)
            SELECT {id}, gen_random_uuid(), {kind}, 608, {playerId}, l.id, p.id, {stake}, {balls}, {stake * balls}, '{steps}',
                   {(wheelBp is { } bp ? bp : "NULL")}, {(mini is null ? "NULL" : $"'{mini}'::jsonb")}, {bins}, {wheel}, {miniWon}, {kind % 2}, 0, {jackpot},
                   array_fill(0::smallint, ARRAY[{balls}]), 1, '{at}'
              FROM game.plinko_pool AS p
             CROSS JOIN LATERAL (SELECT id FROM identity.login WHERE player_id = {playerId} ORDER BY id LIMIT 1) AS l
             WHERE p.game_id = 608 AND p.stake = {stake}
            """);
    }

    private static Task PlinkoTryAsync(TestDatabase db, long playerId, long stake, string at) => PlinkoAsync(db, $"""
        INSERT INTO game.plinko_try (request_id, game_id, player_id, login_id, stake, spent_points, total_points, won, spin_id, created_at)
        SELECT gen_random_uuid(), 608, {playerId}, l.id, {stake}, 60, 100, false, NULL, '{at}'
          FROM (SELECT id FROM identity.login WHERE player_id = {playerId} ORDER BY id LIMIT 1) AS l
        """);

    private static async Task PlinkoAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
