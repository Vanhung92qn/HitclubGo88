using Games.TaiXiu.Live;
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

    }

    /// <summary>
    /// One of Sunwin's pops as 1963 lists it (§11.1, live-core-7; the owner's (b)): Sunwin's amount, when its result came, the table's dice then the
    /// mini slot's, the round; its shares those our table paid when it had a round there — a brake's as it left them, never the guests made up
    /// — and the guests given only when it had none. No amount: 0.
    /// </summary>
    [Fact]
    public void A_sunwin_pop_lists_our_tables_shares_or_else_the_guests()
    {
        IReadOnlyList<LiveJackpotShare> shares = [new(Wallet: true, 7, "an", 11_000, 2_000_000), new(Wallet: false, 7_000, "khách", 44_000, 8_000_000)];
        IReadOnlyList<TaiXiuLiveJackpotWinnerShown> guests = [new("ảo", 10_000_000, 30_000)];

        var ours = TaiXiuLiveNarration.SunwinPopShown(SunwinPop(10_000_000, Pop(LiveJackpotReason.Shared, 10_000_000, shares)), guests);
        Assert.Equal((10_000_000L, Now.AddSeconds(-5), "3,3,3,3,3", 9L), (ours.Jackpot, ours.At, ours.JackpotResult, ours.SessionId));
        Assert.Equal([new("an", 2_000_000, 11_000), new TaiXiuLiveJackpotWinnerShown("khách", 8_000_000, 44_000)], ours.Winners);

        // Our round there, the pop held by a brake: its shares as it left them (none), not the guests.
        Assert.Empty(TaiXiuLiveNarration.SunwinPopShown(SunwinPop(10_000_000, Pop(LiveJackpotReason.RoundVoided, 10_000_000, [])), guests).Winners);

        // No round of ours there: the guests given.
        var theirs = TaiXiuLiveNarration.SunwinPopShown(SunwinPop(10_000_000, null), guests);
        Assert.Equal(guests, theirs.Winners);
        Assert.Equal(0, TaiXiuLiveNarration.SunwinPopShown(SunwinPop(null, null), []).Jackpot);
    }

    private static LiveSunwinPop SunwinPop(long? jackpot, LiveJackpotPop? ours) =>
        new(305, 9, Now.AddSeconds(-5), Now.AddSeconds(-60), jackpot, "333", "3,3", [2, 4], ours);

    /// <summary>
    /// The lists 1965 is made of (§4.9): each gate's bets, Tài, Xỉu, Chẵn, Lẻ — the players' (the core's) and the guests' (as the table showed them)
    /// by the time they were put down; a gate nobody bet empty; the guests' cut at <see cref="TaiXiuLiveNarration.MostGuestBetsShown"/>, the
    /// players' never.
    /// </summary>
    [Fact]
    public void A_rounds_lists_hold_its_players_and_its_guests_by_time()
    {
        IReadOnlyList<LiveRoundBet> players =
        [
            new(1, 7, "Lan", (short)TaiXiuLiveGate.Tai, 10_000, Now.AddSeconds(9)),
            new(2, 8, "Minh", (short)TaiXiuLiveGate.Odd, 1_000, Now.AddSeconds(2)),
        ];
        IReadOnlyList<(TaiXiuLiveGuestName Guest, short Gate, long Stake, DateTimeOffset At)> guests =
        [
            (new TaiXiuLiveGuestName(70, "guest70"), (short)TaiXiuLiveGate.Tai, 50_000, Now.AddSeconds(1)),
            (new TaiXiuLiveGuestName(71, "guest71"), (short)TaiXiuLiveGate.Tai, 5_000, Now.AddSeconds(20)),
        ];
        var lists = TaiXiuLiveNarration.AnalyticsBets(players, guests);
        Assert.Equal(4, lists.Count);
        Assert.Equal(
            [new TaiXiuLiveAnalyticsBet(50_000, "guest70", Now.AddSeconds(1)), new(10_000, "Lan", Now.AddSeconds(9)), new(5_000, "guest71", Now.AddSeconds(20))],
            lists[0]);
        Assert.Empty(lists[1]);
        Assert.Empty(lists[2]);
        Assert.Equal([new TaiXiuLiveAnalyticsBet(1_000, "Minh", Now.AddSeconds(2))], lists[3]);

        var many = Enumerable.Range(1, TaiXiuLiveNarration.MostGuestBetsShown + 50)
            .Select(id => (new TaiXiuLiveGuestName(id, $"guest{id}"), (short)TaiXiuLiveGate.Xiu, 1_000L, Now.AddMilliseconds(id)))
            .ToList();
        var crowded = TaiXiuLiveNarration.AnalyticsBets([new LiveRoundBet(3, 9, "Hoa", (short)TaiXiuLiveGate.Xiu, 2_000, Now.AddMinutes(1))], many);
        Assert.Equal(TaiXiuLiveNarration.MostGuestBetsShown + 1, crowded[1].Count);
        Assert.Equal("Hoa", crowded[1][^1].DisplayName);
    }

    /// <summary>
    /// A Sunwin pop our table did not share (§11.1, the owner's (b)): the guests on the popped gates share Sunwin's amount by stake, by the core's
    /// own rule — a guest on both popped gates once with both stakes, a guest elsewhere nothing, the coins the floors leave to the largest
    /// remainder, so the shares add up to the jackpot; best first, at most as many as asked. No amount, or nobody on the gates: nobody.
    /// </summary>
    [Fact]
    public void A_pop_our_table_did_not_share_is_shared_among_the_guests_on_its_gates()
    {
        var an = new TaiXiuLiveGuestName(70, "an");
        var binh = new TaiXiuLiveGuestName(71, "bình");
        var chi = new TaiXiuLiveGuestName(72, "chi");
        IReadOnlyList<(TaiXiuLiveGuestName Guest, short Gate, long Stake, DateTimeOffset At)> shown =
        [
            (an, (short)TaiXiuLiveGate.Xiu, 30_000, Now),
            (an, (short)TaiXiuLiveGate.Odd, 10_000, Now),
            (binh, (short)TaiXiuLiveGate.Tai, 50_000, Now),
            (chi, (short)TaiXiuLiveGate.Odd, 20_000, Now),
        ];
        IReadOnlyList<short> popped = [(short)TaiXiuLiveGate.Xiu, (short)TaiXiuLiveGate.Odd];

        // 1,000,001 over 60,000 staked: an 40,000 ⇒ 666,667.33, chi 20,000 ⇒ 333,333.67, the coin left to chi's larger remainder.
        Assert.Equal(
            [new TaiXiuLiveJackpotWinnerShown("an", 666_667, 40_000), new("chi", 333_334, 20_000)],
            TaiXiuLiveNarration.GuestShares(1_000_001, popped, shown, 25));
        Assert.Equal([new TaiXiuLiveJackpotWinnerShown("an", 666_667, 40_000)], TaiXiuLiveNarration.GuestShares(1_000_001, popped, shown, 1));
        Assert.Empty(TaiXiuLiveNarration.GuestShares(null, popped, shown, 25));
        Assert.Empty(TaiXiuLiveNarration.GuestShares(0, popped, shown, 25));
        Assert.Empty(TaiXiuLiveNarration.GuestShares(1_000_001, [(short)TaiXiuLiveGate.Even], shown, 25));
        Assert.Empty(TaiXiuLiveNarration.GuestShares(1_000_001, popped, [], 25));
    }

    private static LiveJackpotPop Pop(LiveJackpotReason reason, long? jackpot, IReadOnlyList<LiveJackpotShare> shares) =>
        new(305, 9, 1, [2, 4], "333", "3,3", jackpot, 55_000, shares.Where(share => share.Wallet).Sum(share => share.Won), reason, Now, shares);

    private static LiveBetRoundRecord Round(LiveBetRoundStatus status, DateTimeOffset closes, DateTimeOffset dealerCloses) =>
        new(1, 305, 9, status, Now.AddSeconds(-10), closes, dealerCloses, null, null, null, null, null);
}
