using System.Text.Json;
using Games.TaiXiu;
using Games.TaiXiu.LiveBigSmall;
using Games.XocDia.LiveSevenGates;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.Identity.Tests;

/// <summary>
/// Live L4d: the gen-B Live games' bet history (docs/cong/go88/HOP-DONG-LIVE.md §5) through the real API of a hitclub portal, on rounds
/// played through the real money path on each game's own rules — Tài Xỉu Live (2305) as <c>vgmn_110</c>, Xóc Đĩa Live (2306) as
/// <c>vgmn_109</c>. Settled, refunded and in-play rounds, newest first, the session holder's alone; Tài Xỉu Live's dice in <c>result</c>,
/// Xóc Đĩa Live's result in its text.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    private const short Tai = (short)Side.Tai;
    private const short Xiu = (short)Side.Xiu;

    [Fact]
    public async Task Tai_xiu_live_s_history_is_the_session_holders_rounds_the_settled_with_their_dice_the_refunded_and_those_in_play()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histtxl01", "histshowtl1");
        var other = await SignUpAsync(api, "histtxl02", "histshowtl2");
        var table = await GenBLiveTable.CreateAsync(api, TaiXiuLiveBigSmallRules.Gid);

        // 7001: Tài 10,000 on 4-5-6 = 15 comes back 19,700 (1.97, no rake); the other player's Xỉu 20,000 is lost.
        var settled = await table.OpenAsync(7_001);
        await table.BetAsync(settled, me.PlayerId, (Tai, 10_000));
        await table.BetAsync(settled, other.PlayerId, (Xiu, 20_000));
        await table.SettleAsync(settled, "456");
        // 7002: Xỉu 5,000, no Dealer result in time: refunded whole. 7003: Tài 3,000, still open.
        var refunded = await table.OpenAsync(7_002);
        await table.BetAsync(refunded, me.PlayerId, (Xiu, 5_000));
        await table.RefundAsync(refunded);
        var open = await table.OpenAsync(7_003);
        await table.BetAsync(open, me.PlayerId, (Tai, 3_000));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_110");

        var (rows, total) = AssertPage(page);
        Assert.Equal(3, total);
        Assert.Equal(3, rows.Count);
        await AssertLiveRowAsync(api, rows[0], open, me.PlayerId, 3_000, 0, "Đặt Tài 3,000\nChờ kết quả", "Running", null);
        await AssertLiveRowAsync(api, rows[1], refunded, me.PlayerId, 5_000, 0, "Đặt Xỉu 5,000\nVán huỷ - Hoàn trả 5,000", "Draw", null);
        // The cell draws the dice and writes Tài itself (T101/LSCTXLiveItem.ts:22-43): the text is one line.
        await AssertLiveRowAsync(api, rows[2], settled, me.PlayerId, 10_000, 9_700, "Đặt Tài 10,000", "Win", (4, 5, 6));

        // Paged: the second row alone, the count the same.
        using var second = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_110");
        var (paged, count) = AssertPage(second);
        Assert.Equal(3, count);
        Assert.Equal(7_002, Assert.Single(paged).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's page: its round alone. And no round of Tài Xỉu Live is Xóc Đĩa Live's.
        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgmn_110");
        var (otherRows, otherTotal) = AssertPage(theirs);
        Assert.Equal(1, otherTotal);
        await AssertLiveRowAsync(api, Assert.Single(otherRows), settled, other.PlayerId, 20_000, -20_000, "Đặt Xỉu 20,000", "Lose", (4, 5, 6));
        using var xocDia = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_109");
        Assert.Equal(0, AssertPage(xocDia).Total);
    }

    [Fact]
    public async Task Xoc_dia_live_s_history_tells_the_result_in_the_bets_text_and_never_a_result_of_dice()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histxdl01", "histshowxl1");
        var table = await GenBLiveTable.CreateAsync(api, XocDiaLiveSevenGatesRules.Gid);
        const short Even = (short)XocDiaLiveSevenGate.Even;
        const short Odd = (short)XocDiaLiveSevenGate.Odd;
        const short FourRed = (short)XocDiaLiveSevenGate.FourRed;

        // 8001: Lẻ 10,000 on three reds comes back 20,000, 2% of the 10,000 won raked: +9,800.
        var settled = await table.OpenAsync(8_001);
        await table.BetAsync(settled, me.PlayerId, (Odd, 10_000));
        await table.SettleAsync(settled, "3");
        // 8002: Chẵn 1,000 and 4 Đỏ 2,000, closed, waiting for the Dealer.
        var closed = await table.OpenAsync(8_002);
        await table.BetAsync(closed, me.PlayerId, (Even, 1_000), (FourRed, 2_000));
        await table.CloseAsync(closed);

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_109");

        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        await AssertLiveRowAsync(api, rows[0], closed, me.PlayerId, 3_000, 0, "Đặt 2 cửa: 3,000\nChờ kết quả", "Running", null);
        await AssertLiveRowAsync(api, rows[1], settled, me.PlayerId, 10_000, 9_800, "Đặt Lẻ 10,000\nKết quả: 3 Đỏ - 1 Trắng (Lẻ)", "Win", null);
    }

    /// <summary>
    /// A Live round's row against the round as the store wrote it: the Dealer's round number, the player's first bet's instant, the stake,
    /// the net, the text, the ticket — and the dice in <c>result</c>, or no <c>result</c> at all.
    /// </summary>
    private static async Task AssertLiveRowAsync(
        ApiOverDatabase api, JsonElement row, LiveBetRoundRecord round, long playerId, long stake, long net, string yourBet, string ticket,
        (int First, int Second, int Third)? dice)
    {
        if (dice is { } shown)
        {
            AssertKeys(row, "_source", "result");
            var result = row.GetProperty("result");
            AssertKeys(result, "dice1", "dice2", "dice3");
            Assert.Equal(shown, (result.GetProperty("dice1").GetInt32(), result.GetProperty("dice2").GetInt32(), result.GetProperty("dice3").GetInt32()));
        }
        else
        {
            AssertKeys(row, "_source");
        }

        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        Assert.Equal(round.SessionId, source.GetProperty("id").GetInt64());
        Assert.Equal(
            await api.Db.ScalarAsync<long>(
                $"SELECT floor(extract(epoch FROM first_bet_at) * 1000)::bigint FROM game.live_bet_player WHERE round_id = {round.Id} AND player_id = {playerId}"),
            source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
        Assert.Equal(ticket, source.GetProperty("game_ticket_status").GetString());
    }

    /// <summary>
    /// A gen-B Live game's rounds through the real money path on the game's own rules (<see cref="LiveRulesCatalog"/>): the store opens,
    /// takes, closes, settles and refunds; the Dealer's rounds and the moves back in time are <see cref="LiveWorld"/>'s.
    /// </summary>
    private sealed class GenBLiveTable(LiveWorld world, LiveBetStore store, LiveLease lease)
    {
        public static async Task<GenBLiveTable> CreateAsync(ApiOverDatabase api, short game)
        {
            var world = await LiveWorld.CreateAsync(api.Db, Ct, game: game);
            var store = new LiveBetStore(api.Db.App, api.Db.Ledger, new LiveRulesCatalog(), TimeProvider.System);
            var lease = await store.TryAcquireLeaseAsync(game, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
                ?? throw new InvalidOperationException("No lease.");
            return new GenBLiveTable(world, store, lease);
        }

        public async Task<LiveBetRoundRecord> OpenAsync(long session)
        {
            await world.DealerOpensAsync(session, TimeSpan.FromMinutes(1), Ct);
            return await store.OpenNextAsync(lease, LiveWorld.Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
        }

        public async Task BetAsync(LiveBetRoundRecord round, long playerId, params (short Gate, long Amount)[] lines)
        {
            var login = await world.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}");
            var request = new LiveBetRequest(Guid.NewGuid(), login, playerId, [.. lines.Select(line => new LiveBetLine(line.Gate, line.Amount))]);
            var outcome = await store.PostBetBatchAsync(LiveWorld.Batch(round.Id, request), Ct);
            Assert.All(outcome.Answers.Values, answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
        }

        public async Task CloseAsync(LiveBetRoundRecord round)
        {
            await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await store.CloseDueAsync(lease, Ct));
        }

        /// <param name="lightning">A lightning table's multipliers (Roulette C5), told with the result; null at the others.</param>
        public async Task SettleAsync(LiveBetRoundRecord round, string raw, string? lightning = null)
        {
            await CloseAsync(round);
            var told = lightning is null
                ? await world.DealerResultAsync(round.SessionId, raw, Ct)
                : await world.DealerResultWithLightningAsync(round.SessionId, raw, lightning, Ct);
            Assert.Equal(LiveSettleResult.Settled, told.Result);
            Assert.True(await store.SettleAsync(lease, round.Id, Ct));
        }

        public async Task RefundAsync(LiveBetRoundRecord round)
        {
            await CloseAsync(round);
            await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);
            Assert.True(await store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, LiveWorld.Timing, null, Ct));
            Assert.True(await store.RefundAsync(lease, round.Id, Ct));
        }
    }
}
