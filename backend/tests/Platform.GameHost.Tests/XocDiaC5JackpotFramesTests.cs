using System.Text.Json.Nodes;
using Games.XocDia.C5Jackpot;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Jackpot;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.XocDia.C5Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Jackpot's (329) frames, pure (docs/THIET-KE-XOC-DIA-C5.md §7; docs/HOP-DONG-XOC-DIA-C5.md §6): the two meters on every frame they
/// are known; the slot and the pop flag only with the result — 🔴 never while betting (the page would not spin its reels) and never a result
/// without a slot it can read (the page throws stopping its reels, C5XDLJP_JackpotViewController.ts:85) —; a player's own share of a pop at 104;
/// the jackpot history (117) and one pop's winners (118) as the page reads them; its CONFIG and its table.
/// </summary>
public sealed class XocDiaC5JackpotFramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;

    [Fact]
    public void The_meters_ride_every_frame_and_the_slot_only_the_result()
    {
        var betting = Scene(Dealer(5, Now.AddSeconds(20), grand: 625_005_250, minor: 11_743_270), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17)));
        Assert.Equal(
            """{"code":101,"roundNumber":5,"state":"betting","dealerName":"Hemi","players":0,"tableBets":{},"timer":17,"jackpotAmounts":{"grandJP":625005250,"minorJP":11743270}}""",
            XocDiaC5Frames.RoundUpdate(betting).ToJsonString());

        var locked = XocDiaC5Frames.RoundUpdate(Scene(Dealer(5, Now.AddSeconds(-1), grand: 1, minor: 2), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))));
        Assert.False(locked.ContainsKey("jackpot"));
        Assert.False(locked.ContainsKey("isJackpot"));

        var result = Scene(Dealer(5, Now.AddSeconds(-20), grand: 1, minor: 2, result: "1", slot: "6,minorJP,minorJP,2_red"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)));
        Assert.Equal(
            """{"code":101,"roundNumber":5,"state":"result","dealerName":"Hemi","players":0,"tableBets":{},"result":"1","jackpotAmounts":{"grandJP":1,"minorJP":2},"jackpot":["6","minorJP","minorJP","2_red"],"isJackpot":false}""",
            XocDiaC5Frames.RoundUpdate(result).ToJsonString());

        var popped = Scene(Dealer(5, Now.AddSeconds(-20), grand: 1, minor: 2, result: "3", slot: "grandJP,grandJP,grandJP,3_red", popped: true), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)));
        Assert.True(XocDiaC5Frames.RoundUpdate(popped)["isJackpot"]!.GetValue<bool>());

        // A meter not known: none told (the page writes both at once).
        Assert.False(XocDiaC5Frames.RoundUpdate(Scene(Dealer(5, Now.AddSeconds(20), grand: 1, minor: null), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17)))).ContainsKey("jackpotAmounts"));
    }

    [Fact]
    public void A_result_without_a_slot_the_page_can_stop_on_is_not_shown_on_the_jackpot_page_only()
    {
        foreach (var slot in new string?[] { null, "jp", "6,minorJP,minorJP", "6,minorJP,minorJP,2_RED" })
        {
            var scene = Scene(Dealer(5, Now.AddSeconds(-20), grand: 1, minor: 2, result: "1", slot: slot), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)));
            Assert.Equal(("locked", null, null), (scene.State, scene.ResultRaw, scene.JackpotSlot));
        }

        // Xóc Đĩa Techplay (321) has no slot: its result shows.
        var techplay = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), result: "1"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null, jackpot: false);
        Assert.Equal("result", techplay.State);
        Assert.False(XocDiaC5Frames.RoundUpdate(techplay).ContainsKey("jackpot"));
    }

    [Fact]
    public void A_players_own_pop_share_rides_104_under_its_tiers_key()
    {
        Assert.Equal("""{"code":104,"result":"3","win":{"3_red":39000,"odd":19500,"minorJP":42003040}}""",
            XocDiaC5Frames.WinResult("3", new Dictionary<short, long> { [6] = 19_500, [2] = 39_000 }, ("minorJP", 42_003_040)).ToJsonString());
        Assert.Equal("""{"code":104,"result":"3","win":{}}""", XocDiaC5Frames.WinResult("3", new Dictionary<short, long>()).ToJsonString());
    }

    [Fact]
    public void The_jackpot_history_lists_the_pops_as_the_page_reads_them()
    {
        var at = new DateTimeOffset(2026, 11, 16, 13, 22, 17, 295, TimeSpan.Zero);
        LiveJackpotShare[] shares = [new(true, 7, "alice", 500_000, 42_003_040), new(false, 8, "khách", 400_000, 33_602_432), new(true, 9, "bob", 100_000, 0)];
        var ours = new LiveJackpotPop(329, 859_441, 1, [2], "3", "grandJP,grandJP,grandJP,3_red", 625_005_250, 1_000_000, 75_605_472, LiveJackpotReason.Shared, at, shares);
        LiveSunwinPop[] pops =
        [
            new(329, 859_441, at, null, 625_005_250, "3", "grandJP,grandJP,grandJP,3_red", [2], ours),
            new(329, 859_433, at.AddHours(-1), null, 53_875_330, "1", "minorJP,minorJP,minorJP,odd", [6], null),
            new(329, 859_400, at.AddHours(-2), null, null, "1", "minorJP,minorJP,minorJP,odd", [6], null), // no amount: not shown
        ];

        Assert.Equal(
            """{"code":117,"history":{"count":12,"docs":[""" +
            """{"id":"859441","number":859441,"updatedAt":"2026-11-16T13:22:17.295Z","result":"3","jackpot":{"jackpotKey":"grandJP","betType":"3_red","values":["grandJP","grandJP","grandJP","3_red"]},"jackpotProgressiveAmounts":{"grandJP":625005250},"jackpotWinnerCount":2},""" +
            """{"id":"859433","number":859433,"updatedAt":"2026-11-16T12:22:17.295Z","result":"1","jackpot":{"jackpotKey":"minorJP","betType":"odd","values":["minorJP","minorJP","minorJP","odd"]},"jackpotProgressiveAmounts":{"minorJP":53875330},"jackpotWinnerCount":0}]}}""",
            XocDiaC5Frames.JackpotHistory(new LiveSunwinPops(12, pops)).ToJsonString());

        // One pop's winners, the most won first; one our table had no round on: none, when it popped.
        Assert.Equal(
            """{"code":118,"detail":{"id":"859441","number":859441,"players":{"count":2,"docs":[{"displayName":"alice","betAmount":500000,"winJpAmount":42003040},{"displayName":"khách","betAmount":400000,"winJpAmount":33602432}]},"updatedAt":"2026-11-16T13:22:17.295Z"}}""",
            JsonNode.Parse(XocDiaC5Frames.JackpotHistoryDetails(859_441, null, ours, 1).ToJsonString())!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal(
            """{"code":118,"detail":{"id":"859433","number":859433,"players":{"count":0,"docs":[]},"updatedAt":"2026-11-16T12:22:17.295Z"}}""",
            XocDiaC5Frames.JackpotHistoryDetails(859_433, at.AddHours(-1), null, 1).ToJsonString());
        Assert.Empty(XocDiaC5Frames.JackpotHistoryDetails(859_441, null, ours, 2)["detail"]!["players"]!["docs"]!.AsArray());
    }

    /// <summary>
    /// A round whose slot named a multiplier (the owner's (A), 18/11; live-core-15 keeps it in the result, <c>"1|1_red=3"</c>): the page is
    /// told the red faces alone — on 101, 104, its road (100), its bet history (106) and the jackpot history (117) —, while the scene keeps the
    /// result whole, so what each gate brought back is priced on it: the bonus gate at 1 + (3.9 − 1) × 3 = 9.7 the stake. A return the gates
    /// do not add up to — the round paid at the bare rates — is never told.
    /// </summary>
    [Fact]
    public void A_multiplied_round_tells_the_page_its_red_faces_and_the_player_the_multiplied_win()
    {
        var scene = Scene(
            Dealer(5, Now.AddSeconds(-20), grand: 1, minor: 2, result: "1|1_red=3", slot: "3,3,3,1_red", popped: true),
            Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)));
        Assert.Equal(("result", "1|1_red=3"), (scene.State, scene.ResultRaw));
        var frame = XocDiaC5Frames.RoundUpdate(scene);
        Assert.Equal("1", frame["result"]!.GetValue<string>());
        Assert.Equal("""["3","3","3","1_red"]""", frame["jackpot"]!.ToJsonString());

        Assert.True(global::Games.XocDia.C5.XocDiaC5Gates.TryParseWireName("1_red", out var threeWhite));
        Assert.True(global::Games.XocDia.C5.XocDiaC5Gates.TryParseWireName("odd", out var odd));
        Assert.True(global::Games.XocDia.C5.XocDiaC5Gates.TryParseWireName("even", out var even));
        var (bonus, parity, other) = (global::Games.XocDia.C5.XocDiaC5Gates.GateOf(threeWhite), global::Games.XocDia.C5.XocDiaC5Gates.GateOf(odd), global::Games.XocDia.C5.XocDiaC5Gates.GateOf(even));
        var stakes = new Dictionary<short, long> { [bonus] = 1_000_000, [parity] = 1_000_000, [other] = 500_000 };
        var rules = new XocDiaC5JackpotRules();
        var returns = XocDiaC5Frames.GateReturns(rules, scene.ResultRaw!, stakes, 9_700_000 + 1_950_000)!;
        Assert.Equal((9_700_000L, 1_950_000L, 0L), (returns[bonus], returns[parity], returns[other]));
        Assert.Null(XocDiaC5Frames.GateReturns(rules, scene.ResultRaw!, stakes, 3_900_000 + 1_950_000));

        var win = XocDiaC5Frames.WinResult(scene.ResultRaw!, XocDiaC5Frames.Wins(returns));
        Assert.Equal("1", win["result"]!.GetValue<string>());
        Assert.Equal((9_700_000L, 1_950_000L, false), (win["win"]!["1_red"]!.GetValue<long>(), win["win"]!["odd"]!.GetValue<long>(), win["win"]!.AsObject().ContainsKey("even")));

        // The bet history (106): each gate's entry, the round's result as the page reads it.
        LivePlayerRound played = new(1_005, 5, LiveBetRoundStatus.Settled, null, Now.AddSeconds(-40), Now.AddSeconds(-20), stakes, 2_500_000, 11_650_000, 0, "1|1_red=3");
        var bets = XocDiaC5Frames.BetHistory(rules, [played])["bets"]!.AsArray();
        Assert.Equal(3, bets.Count);
        Assert.All(bets, bet => Assert.Equal("1", bet!["roundResult"]!.GetValue<string>()));
        Assert.Equal(9_700_000, bets.Single(bet => bet!["betOption"]!.GetValue<string>() == "1_red")!["winAmount"]!.GetValue<long>());

        // The road (100) and the jackpot history (117) read either form: the rounds before live-core-15 are plain.
        LiveResult[] results = [new(7, "1|1_red=3", Now, null), new(6, "4|", Now, null), new(5, "2", Now, null), new(4, "5|", Now, null)];
        var history = XocDiaC5Frames.Initial(XocDiaC5Jackpot.Table, scene, "an", 0, results, new Dictionary<short, long>())["history"]!.AsArray();
        Assert.Equal(["1", "4", "2"], history.Select(entry => entry!["result"]!.GetValue<string>()));
        Assert.Equal(XocDiaC5Road.From(["1", "3", "1", "3"]), XocDiaC5Road.From(["1|1_red=3", "3|", "1", "3"]));
        Assert.Equal(4, XocDiaC5Road.From(["1|1_red=3", "3|", "1", "3"]).Streak);

        var at = new DateTimeOffset(2026, 11, 18, 4, 38, 28, TimeSpan.Zero);
        LiveSunwinPop[] pops = [new(329, 862_100, at, null, 45_473_620, "3|", "minorJP,minorJP,minorJP,3_red", [4], null)];
        Assert.Equal("3", XocDiaC5Frames.JackpotHistory(new LiveSunwinPops(1, pops))["history"]!["docs"]![0]!["result"]!.GetValue<string>());
    }

    [Fact]
    public void A_page_number_is_one_when_missing_and_never_past_its_most()
    {
        Assert.Equal(1, XocDiaC5Seat<XocDiaC5Jackpot>.PageOf(new JsonObject(), "page", 200));
        Assert.Equal(3, XocDiaC5Seat<XocDiaC5Jackpot>.PageOf(new JsonObject { ["page"] = 3 }, "page", 200));
        Assert.Equal(1, XocDiaC5Seat<XocDiaC5Jackpot>.PageOf(new JsonObject { ["page"] = -4 }, "page", 200));
        Assert.Equal(200, XocDiaC5Seat<XocDiaC5Jackpot>.PageOf(new JsonObject { ["page"] = 99_999 }, "page", 200));
        Assert.Equal(1, XocDiaC5Seat<XocDiaC5Jackpot>.PageOf(new JsonObject { ["page"] = "2" }, "page", 200));
    }

    [Fact]
    public void Version_329_is_served_on_its_pages_names_with_its_jackpot_and_chat_rooms_rules()
    {
        // r008/C5XDLJPConfig.ts:24, 26, 34, 48; its chat box's 128 (scenes/C5XDLJPScene.scene:18714).
        Assert.Equal(new XocDiaC5Table(329, "xd_77785", "77785", "xocdia_77785", 128, "Xóc Đĩa Jackpot", "XocDia:C5Jackpot:Bots", Jackpot: true), XocDiaC5Jackpot.Table);
        Assert.False(XocDiaC5Live.Table.Jackpot);
        var room = XocDiaC5Hosting.ChatRoomOf(XocDiaC5Jackpot.Table);
        Assert.Equal((329, "xocdia_77785", 50_001L, 128, (int?)8), (room.GameId, room.C5RoomId, room.Rules.LeastBalance, room.Rules.MostLength, room.Rules.MostWordLength));
        Assert.Equal(XocDiaC5JackpotRules.Id, XocDiaC5Jackpot.Table.GameId);
    }

    [Fact]
    public void Its_config_gives_the_page_all_five_keys_it_reads_with_no_fallback()
    {
        var urls = new C5Urls(
            "https://game.example/", "https://game.example/gw/live/sport/", "https://game.example/api100/gameapi/public/user/refresh-money",
            "https://game.example/api100/gameapi/public/ranking?gameId=", "wss://game.example/ws/c5-live", "wss://game.example/ws/c5-chat",
            "https://game.example/gw/live/c5/stream-token");

        // The keys of r000/C5XDLJPGameController.ts:78-84: every one, the page keeps no endpoints.json value for them.
        Assert.Equal(
            """{"c5_xocdiajackpot_ws_url":"wss://game.example/ws/c5-live","c5_chat_ws_url":"wss://game.example/ws/c5-chat","c5_stream_token_api_url":"https://game.example/gw/live/c5/stream-token","api_domain":"https://game.example/","sport_domain":"https://game.example/gw/live/sport/"}""",
            XocDiaC5JackpotConfig.Keys(urls).ToJsonString());
        Assert.Single(new C5BundleCatalog().All, bundle => bundle.Bundle == "c5-xocdiajackpot");
    }

    private static XocDiaC5Scene Scene(LiveDealerRound dealer, LiveBetRoundRecord ours) =>
        XocDiaC5Frames.SceneOf(View(dealer, ours), Now, Timing, null, jackpot: true);

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, long? grand = null, long? minor = null, string? result = null, string? slot = null, bool popped = false) =>
        new(session, result is not null, closes, "Hemi", result, result is null ? null : Now, null)
        {
            JackpotAmount = grand,
            JackpotMinor = minor,
            JackpotRaw = slot,
            IsJackpot = popped,
        };

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 329, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round) =>
        new(1, new LiveTableRead(329, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>()), []);
}
