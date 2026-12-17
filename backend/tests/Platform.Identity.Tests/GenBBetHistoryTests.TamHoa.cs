using System.Text.Json;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Ledger.Tests.TamHoa;

namespace Platform.Identity.Tests;

/// <summary>
/// Tam Hoa's history and ranking (<c>vgmn_89</c>; docs/cong/go88/HOP-DONG-TAM-HOA.md §10) through the real API of a hitclub portal, its rounds
/// played through the real store of 602 — the settlement and the refund the ledger's: a row a round the player bet in, settled with the gate it
/// showed and what came back, or refunded whole, 🔴 none still being played — not even closed, its result written —; its
/// <c>game_your_bet</c> the JSON string the cell parses (DHI:37-57), every gate the client's eid (1..3).
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    [Fact]
    public async Task Tam_hoa_s_history_is_a_row_a_round_settled_with_its_result_or_refunded_and_its_ranking_the_real_winners()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histth01", "histshowth1");
        var other = await SignUpAsync(api, "histth02", "histshowth2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var world = await TamHoaWorld.CreateAsync(api.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // A, settled on gate 2. Mine: gate 2 10,000 in two bets (29,400 back) and gate 3 3,000 (lost). Theirs: gate 1 1,000, lost.
        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, mine, Ct, (2, 8_000), (3, 3_000));
        await world.TakeAsync(settled.Id, mine, Ct, (2, 2_000));
        await world.TakeAsync(settled.Id, theirs, Ct, (1, 1_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, 2, Ct);
        await world.PastEndAsync(settled.Id, Ct);

        // B, refunded whole while taking bets: gate 3 4,000 and gate 1 1,000 back.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(refunded.Id, mine, Ct, (3, 4_000), (1, 1_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(43), Ct);

        // C, closed — its result shown written — and not yet paid: in no history yet.
        var closed = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(closed.Id, mine, Ct, (1, 1_000));
        await world.CloseAsync(lease, closed.Id, Ct);
        Assert.Equal(1_000_000 - 13_000 + 29_400 - 1_000, await world.BalanceAsync(mine.Main, Ct));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_89");
        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        Assert.Equal(2, rows.Count);
        await AssertTamHoaRowAsync(api, rows[0], refunded, me.PlayerId, 5_000, 0, "REFUND", $$"""{"sid":{{refunded.Counter}},"bs":[{"eid":1,"b":1000},{"eid":3,"b":4000}]}""");
        await AssertTamHoaRowAsync(
            api,
            rows[1],
            settled,
            me.PlayerId,
            13_000,
            16_400,
            "Win",
            $$"""{"sid":{{settled.Counter}},"bs":[{"eid":2,"b":10000},{"eid":3,"b":3000}],"rs":{"rs":2},"tW":29400}""");

        // A page of one, skipping one: the oldest, the same total.
        using var last = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_89");
        var (lastRows, lastTotal) = AssertPage(last);
        Assert.Equal(2, lastTotal);
        Assert.Equal(settled.Counter, Assert.Single(lastRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one loss.
        using var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgmn_89");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        await AssertTamHoaRowAsync(
            api,
            Assert.Single(theirRows),
            settled,
            other.PlayerId,
            1_000,
            -1_000,
            "Lose",
            $$"""{"sid":{{settled.Counter}},"bs":[{"eid":1,"b":1000}],"rs":{"rs":2},"tW":0}""");

        // The day's ranking: the one real winner of 602's settled rounds, by its display name — each row the two keys its popup reads
        // (T056/DWBXHItem.ts:25, 27: fullname, total), not the other games' uid/username/game_winlost.
        using var wins = await BonusRankingAsync(client, me.Session, "top/vgmn_89/daily/win");
        var root = wins.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var row = Assert.Single(root.GetProperty("data").EnumerateArray().ToList());
        AssertKeys(row, "fullname", "total");
        Assert.Equal(("histshowth1", 16_400L), (row.GetProperty("fullname").GetString(), row.GetProperty("total").GetInt64()));
    }

    /// <summary>A row of Tam Hoa: every key the cell reads and no other, the round's number, the first bet's instant, the amounts, the bet.</summary>
    private static async Task AssertTamHoaRowAsync(
        ApiOverDatabase api, JsonElement row, TamHoaRoundRecord round, long playerId, long stake, long net, string ticket, string yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        var firstBet = await api.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.tamhoa_round_player WHERE round_id = {round.Id} AND player_id = {playerId}");
        Assert.Equal(round.Counter, source.GetProperty("id").GetInt64());
        Assert.Equal(new DateTimeOffset(firstBet, TimeSpan.Zero).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal((stake, net, ticket), (source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(), source.GetProperty("game_ticket_status").GetString()));
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
    }
}
