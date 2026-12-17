using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Games.BatMon;
using Platform.Ledger.Tests.BatMon;

namespace Platform.Identity.Tests;

/// <summary>
/// Bát Môn's history and ranking (<c>vgmn_99</c>; docs/cong/go88/HOP-DONG-BAT-MON.md §10) through the real API of a hitclub portal, its rounds
/// played through the real store of 601 — the settlement and the refund the ledger's: a row a round the player bet in, settled with its
/// four cells and X2 balls or refunded whole, none still being played; its <c>game_your_bet</c> the JSON string the cell parses
/// (T058/ItemBetHistory8Gate.ts:50-73), every gate the client's eid (100 + gate).
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    [Fact]
    public async Task Bat_mon_s_history_is_a_row_a_round_settled_with_its_cells_and_x2_balls_or_refunded_and_its_ranking_the_real_winners()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histbm01", "histshowbm1");
        var other = await SignUpAsync(api, "histbm02", "histshowbm2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var world = await BatMonWorld.CreateAsync(api.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // A, settled on gates 2, 2, 5, 7 (cells 2, 10, 21, 31) with the X2 cells on gates 2, 0, 5, 1: balls 0 and 2 stop on their X2 cell.
        // Gate 2 counts 2 + 1 (x4). Mine: gate 2 10,000 in two bets (40,000) and gate 4 3,000 (lost). Theirs: gate 0 1,000, lost.
        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, mine, Ct, (2, 8_000), (4, 3_000));
        await world.TakeAsync(settled.Id, mine, Ct, (2, 2_000));
        await world.TakeAsync(settled.Id, theirs, Ct, (0, 1_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, [2, 2, 5, 7], [2, 0, 5, 1], Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(18), Ct);

        // B, refunded whole while taking bets: gate 6 4,000 and gate 1 1,000 back.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(refunded.Id, mine, Ct, (6, 4_000), (1, 1_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(43), Ct);

        // C, still taking bets: in no history yet.
        var live = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(live.Id, mine, Ct, (3, 1_000));
        Assert.Equal(1_000_000 - 13_000 + 40_000 - 1_000, await world.BalanceAsync(mine.Main, Ct));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 10, "vgmn_99");
        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        Assert.Equal(2, rows.Count);
        await AssertBatMonRowAsync(api, rows[0], refunded, me.PlayerId, 5_000, 0, "REFUND", $$"""{"sid":{{refunded.Counter}},"pBS":[{"eid":101,"b":1000},{"eid":106,"b":4000}]}""");
        await AssertBatMonRowAsync(
            api,
            rows[1],
            settled,
            me.PlayerId,
            13_000,
            27_000,
            "Win",
            $$"""{"sid":{{settled.Counter}},"rs":{"d":[2,10,21,31]},"bs":[{"eid":102,"b":10000},{"eid":104,"b":3000}],"bse":[0,2]}""");

        // A page of one, skipping one: the oldest, the same total.
        using var last = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_99");
        var (lastRows, lastTotal) = AssertPage(last);
        Assert.Equal(2, lastTotal);
        Assert.Equal(settled.Counter, Assert.Single(lastRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one loss.
        using var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 10, "vgmn_99");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        await AssertBatMonRowAsync(
            api,
            Assert.Single(theirRows),
            settled,
            other.PlayerId,
            1_000,
            -1_000,
            "Lose",
            $$"""{"sid":{{settled.Counter}},"rs":{"d":[2,10,21,31]},"bs":[{"eid":100,"b":1000}],"bse":[0,2]}""");

        // The day's ranking: the one real winner of 601's settled rounds, by its display name.
        using var wins = await BonusRankingAsync(client, me.Session, "top/vgmn_99/daily/win");
        var root = wins.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        var row = Assert.Single(root.GetProperty("data").EnumerateArray().ToList());
        AssertKeys(row, "uid", "username", "fullname", "game_winlost");
        Assert.Equal(
            (me.PlayerId.ToString(CultureInfo.InvariantCulture), "histshowbm1", "histshowbm1", 27_000L),
            (row.GetProperty("uid").GetString(), row.GetProperty("username").GetString(), row.GetProperty("fullname").GetString(),
                row.GetProperty("game_winlost").GetInt64()));
    }

    /// <summary>A row of Bát Môn: every key the cell reads and no other, the round's number, the first bet's instant, the amounts, the bet.</summary>
    private static async Task AssertBatMonRowAsync(
        ApiOverDatabase api, JsonElement row, BatMonRoundRecord round, long playerId, long stake, long net, string ticket, string yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        var firstBet = await api.Db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.batmon_round_player WHERE round_id = {round.Id} AND player_id = {playerId}");
        Assert.Equal(round.Counter, source.GetProperty("id").GetInt64());
        Assert.Equal(new DateTimeOffset(firstBet, TimeSpan.Zero).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal((stake, net, ticket), (source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(), source.GetProperty("game_ticket_status").GetString()));
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
    }
}
