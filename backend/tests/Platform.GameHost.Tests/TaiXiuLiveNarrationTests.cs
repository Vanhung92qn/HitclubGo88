using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Tài Xỉu Live's frames are made of, from the core's table read (docs/THIET-KE-TAI-XIU-LIVE.md §4.3–§4.5): the countdown the client
/// stops by, its stop, the road it can read, the gates held, the history items. Pure: no host.
/// </summary>
public sealed class TaiXiuLiveNarrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(35_000, 35)]
    [InlineData(34_999, 34)]
    [InlineData(4_400, 4)]
    [InlineData(3_999, 3)]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    [InlineData(-5_000, 0)]
    public void The_countdown_is_the_dealers_close_rounded_down_so_the_client_stops_no_later_than_the_core(int millisecondsLeft, long seconds) =>
        Assert.Equal(seconds, TaiXiuLiveNarration.CountdownOf(Now.AddMilliseconds(millisecondsLeft), Now));

    [Fact]
    public void The_stop_is_the_margin_between_the_dealers_close_and_ours_rounded_up_or_the_clients_own()
    {
        Assert.Equal(3, TaiXiuLiveNarration.StopBetOf(Round(LiveBetRoundStatus.Open, closes: Now, dealerCloses: Now.AddSeconds(3))));
        Assert.Equal(3, TaiXiuLiveNarration.StopBetOf(Round(LiveBetRoundStatus.Open, closes: Now, dealerCloses: Now.AddSeconds(2.2))));
        Assert.Equal(3, TaiXiuLiveNarration.StopBetOf(null));
    }

    [Fact]
    public void The_road_is_oldest_first_without_the_untold_round_nor_what_the_client_cannot_read()
    {
        var results = new[]
        {
            new LiveResult(7, "666", Now, Now.AddMinutes(-1)),
            new LiveResult(6, "xyz", Now, null),
            new LiveResult(5, "123", Now.AddMinutes(-2), null),
        };

        var road = TaiXiuLiveNarration.History(results, untoldSession: 7);

        Assert.Equal(5, Assert.Single(road).SessionId);
        Assert.Equal(Now.AddMinutes(-2), road[0].StartTime);
        Assert.Equal("5,7", string.Join(',', TaiXiuLiveNarration.History(results, untoldSession: 0).Select(result => result.SessionId)));
        Assert.Equal(Now.AddMinutes(-1), TaiXiuLiveNarration.History(results, untoldSession: 0)[1].StartTime);
    }

    [Theory]
    [InlineData(99, 99)]
    [InlineData(100, 99)]
    [InlineData(101, 101)]
    [InlineData(200, 200)]
    public void The_road_is_never_exactly_a_hundred_rounds_long(int held, int told)
    {
        var results = Enumerable.Range(1, held).Reverse().Select(session => new LiveResult(session, "246", Now, null)).ToList();

        var road = TaiXiuLiveNarration.History(results, untoldSession: 0);

        Assert.Equal(told, road.Count);
        Assert.Equal(held, road[^1].SessionId);
    }

    [Fact]
    public void Only_the_gates_held_are_named_in_gate_order()
    {
        var held = TaiXiuLiveNarration.Held(new Dictionary<short, long> { [4] = 5_000, [2] = 0, [1] = 10_000 });

        Assert.Equal(new[] { new TaiXiuLiveStake("BIG", 10_000), new TaiXiuLiveStake("ODD", 5_000) }, held);
    }

    [Theory]
    [InlineData("456", "BIG,ODD")]
    [InlineData("114", "SMALL,EVEN")]
    [InlineData("111", "SMALL,ODD")]
    [InlineData("666", "BIG,EVEN")]
    [InlineData("1a2", "")]
    public void The_winning_gates_are_the_sides_and_parities_the_dice_win(string resultRaw, string eids) =>
        Assert.Equal(eids, string.Join(',', TaiXiuLiveNarration.WinningEids(resultRaw)));

    [Fact]
    public void A_table_counts_down_only_while_ours_takes_bets_and_not_once_its_result_is_told()
    {
        var open = Round(LiveBetRoundStatus.Open, closes: Now.AddSeconds(20), dealerCloses: Now.AddSeconds(23));
        var read = new LiveTableRead(305, new LiveDealerRound(9, false, Now.AddSeconds(23), "Juni", null, null, Now.AddSeconds(-12)), open,
            new Dictionary<short, long> { [1] = 7_000 }, 1, new Dictionary<short, int> { [1] = 1 });

        var betting = TaiXiuLiveNarration.TableOf(read, [], resultTold: false, new Dictionary<short, long> { [1] = 7_000 }, Now, null);

        Assert.Equal(23, betting.CountdownSeconds);
        Assert.Equal(3, betting.StopBetSeconds);
        Assert.Equal(Now.AddSeconds(-12), betting.StartTime);
        Assert.Equal(new TaiXiuLiveGateTotal("BIG", 7_000, 1), betting.Gates[0]);
        Assert.Equal(new[] { new TaiXiuLiveStake("BIG", 7_000) }, betting.Own);
        Assert.Equal(0, TaiXiuLiveNarration.TableOf(read, [], resultTold: true, new Dictionary<short, long>(), Now, null).CountdownSeconds);
        Assert.Equal(0, TaiXiuLiveNarration.TableOf(read with { Round = open with { Status = LiveBetRoundStatus.Closed } }, [], false, new Dictionary<short, long>(), Now, null).CountdownSeconds);
        Assert.Equal(0, TaiXiuLiveNarration.TableOf(read with { Round = null }, [], false, new Dictionary<short, long>(), Now, null).CountdownSeconds);
        Assert.Equal(new TaiXiuLiveGateTotal("BIG", 0, 0), TaiXiuLiveNarration.TableOf(read with { Round = open with { SessionId = 8 } }, [], false, new Dictionary<short, long>(), Now, null).Gates[0]);
    }

    [Fact]
    public void A_history_item_has_its_dice_once_settled_a_refund_mark_and_its_net()
    {
        var stakes = new Dictionary<short, long> { [1] = 10_000, [3] = 5_000 };
        var settled = TaiXiuLiveNarration.HistoryItemOf(new LivePlayerRound(1, 9, LiveBetRoundStatus.Settled, null, Now, Now, stakes, 15_000, 19_800, 0, "456"));
        var refunded = TaiXiuLiveNarration.HistoryItemOf(new LivePlayerRound(2, 10, LiveBetRoundStatus.Voided, LiveVoidReason.ResultBeforeClose, Now, Now, stakes, 15_000, 15_000, 0, null));

        Assert.Equal(("456", false, 4_800L), (settled.ResultRaw, settled.Refunded, settled.Net));
        Assert.Equal(new[] { new TaiXiuLiveStake("BIG", 10_000), new TaiXiuLiveStake("EVEN", 5_000) }, settled.Stakes);
        Assert.Equal(((string?)null, true, 0L), (refunded.ResultRaw, refunded.Refunded, refunded.Net));
    }

    /// <summary>A chat line as the room is told it: a tag's brackets turned into look-alikes — a Dealer's chat view is a rich text —, nothing else changed.</summary>
    [Fact]
    public void A_chat_line_is_told_without_a_tags_brackets()
    {
        Assert.Equal("‹color=#ff0000›đỏ‹/color› ‹3", TaiXiuLiveNarration.ShownChat("<color=#ff0000>đỏ</color> <3"));
        Assert.Equal("tài 15 nhé ae", TaiXiuLiveNarration.ShownChat("tài 15 nhé ae"));
    }

    /// <summary>
    /// A line of the core's room as 1958 / 1959 tell it: a player's or a guest's under its name, brackets turned in the name too; a tip's with
    /// its Dealer and amount and a string for <c>mgs</c> (the client drops a line without one); a tip naming no Dealer says "Dealer".
    /// </summary>
    [Fact]
    public void A_rooms_line_is_told_as_a_chat_line_or_a_tip()
    {
        var said = TaiXiuLiveNarration.ChatLineOf(new LivestreamChatLine(1, 305, LivestreamChatKind.Line, "<b>an</b>", "tài <3", null, null, Now));
        Assert.Equal(new TaiXiuLiveChatLine("‹b›an‹/b›", "tài ‹3"), said);
        var told = TaiXiuLiveNarration.ChatLineOf(new LivestreamChatLine(null, 305, LivestreamChatKind.Told, "guest", "xỉu đi", null, null, Now));
        Assert.Equal(new TaiXiuLiveChatLine("guest", "xỉu đi"), told);
        var tip = TaiXiuLiveNarration.ChatLineOf(new LivestreamChatLine(2, 305, LivestreamChatKind.Tip, "an", null, 10_000, "Lan", Now));
        Assert.Equal(new TaiXiuLiveChatLine("an", "", new TaiXiuLiveTip("Lan", 10_000)), tip);
        Assert.Equal("Dealer", TaiXiuLiveNarration.ChatLineOf(new LivestreamChatLine(3, 305, LivestreamChatKind.Tip, "an", "x", 1_000, null, Now)).Tip!.DealerName);
    }

    /// <summary>
    /// What 1956 shows of Sunwin's jackpot on our round (live-core-4): its amount when the core shared it here, or found nobody on the gates; 0
    /// when nothing popped or a brake held it — never a number of our own; each player its own share, paid to its wallet, and no guest's.
    /// </summary>
    [Fact]
    public void A_pop_is_shown_as_the_core_decided_it_each_player_its_own_share()
    {
        IReadOnlyList<LiveJackpotShare> shares = [new(Wallet: true, 7, "an", 11_000, 2_000_000), new(Wallet: false, 7_000, "khách", 44_000, 8_000_000)];
        var shared = Pop(LiveJackpotReason.Shared, 10_000_000, shares);

        Assert.Equal(10_000_000, TaiXiuLiveNarration.PoppedAmount(shared));
        Assert.Equal(new TaiXiuLiveJackpotWin(7, 2_000_000), TaiXiuLiveNarration.OwnJackpot(shared, 7));
        Assert.Null(TaiXiuLiveNarration.OwnJackpot(shared, 8));
        Assert.Null(TaiXiuLiveNarration.OwnJackpot(shared, 7_000));
        Assert.Equal(10_000_000, TaiXiuLiveNarration.PoppedAmount(Pop(LiveJackpotReason.Nobody, 10_000_000, [])));
        Assert.Equal(0, TaiXiuLiveNarration.PoppedAmount(null));
        foreach (var brake in new[] { LiveJackpotReason.RoundVoided, LiveJackpotReason.NoAmount, LiveJackpotReason.AmountsDisagree, LiveJackpotReason.GuestsUnknown, LiveJackpotReason.EscrowShort })
        {
            Assert.Equal(0, TaiXiuLiveNarration.PoppedAmount(Pop(brake, 10_000_000, shares)));
            Assert.Null(TaiXiuLiveNarration.OwnJackpot(Pop(brake, 10_000_000, shares), 7));
        }

        var listed = TaiXiuLiveNarration.PopShown(shared);
        Assert.Equal((10_000_000L, "3,3,3,3,3", 9L), (listed.Jackpot, listed.JackpotResult, listed.SessionId));
        Assert.Equal([new("an", 2_000_000, 11_000), new TaiXiuLiveJackpotWinnerShown("khách", 8_000_000, 44_000)], listed.Winners);
        Assert.Equal(0, TaiXiuLiveNarration.PopShown(Pop(LiveJackpotReason.NoAmount, null, [])).Jackpot);
    }

    private static LiveJackpotPop Pop(LiveJackpotReason reason, long? jackpot, IReadOnlyList<LiveJackpotShare> shares) =>
        new(305, 9, 1, [2, 4], "333", "3,3", jackpot, 55_000, shares.Where(share => share.Wallet).Sum(share => share.Won), reason, Now, shares);

    private static LiveBetRoundRecord Round(LiveBetRoundStatus status, DateTimeOffset closes, DateTimeOffset dealerCloses) =>
        new(1, 305, 9, status, Now.AddSeconds(-10), closes, dealerCloses, null, null, null, null, null);
}
