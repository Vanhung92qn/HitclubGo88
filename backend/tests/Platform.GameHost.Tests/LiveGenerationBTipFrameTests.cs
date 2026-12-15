using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;
using Platform.Protocol.TaiXiu.LiveBigSmall;
using Platform.Protocol.XocDia.LiveSevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen-B Live games' tip to the dealer as its frames spell it (docs/cong/go88/HOP-DONG-LIVE.md §2.4): the tab's thirteen gifts, one per
/// sprite and each price its own, in both snapshots' <c>tDC</c>; a tip's line <c>c</c> 999 told live and in a history; the room's tip
/// naming its gift by its amount and its dealer without the brackets of the page's rich text.
/// </summary>
public sealed class LiveGenerationBTipFrameTests
{
    private const string Desk =
        """{"iS":[{"iId":1,"v":1000,"iN":"Hoa hồng","dT":0},{"iId":2,"v":2000,"iN":"Kẹo mút","dT":0},{"iId":3,"v":5000,"iN":"Kem","dT":0},"""
        + """{"iId":4,"v":10000,"iN":"Chuối","dT":0},{"iId":5,"v":20000,"iN":"Dép","dT":0},{"iId":6,"v":50000,"iN":"Trà sữa","dT":0},"""
        + """{"iId":7,"v":100000,"iN":"Bia","dT":0},{"iId":8,"v":200000,"iN":"Nụ hôn","dT":0},{"iId":9,"v":500000,"iN":"Trái tim","dT":0},"""
        + """{"iId":10,"v":1000000,"iN":"Nhẫn kim cương","dT":0},{"iId":11,"v":2000000,"iN":"Điện thoại","dT":0},"""
        + """{"iId":12,"v":5000000,"iN":"Kim cương","dT":0},{"iId":13,"v":10000000,"iN":"Vương miện","dT":0}]}""";

    /// <summary>Vietnamese as the dialect sends it, unescaped.</summary>
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly LiveGenerationBChatLine Tip = new("tipper01", "", 1_765_000_000_123, LiveGenerationBWire.TipLine, new LiveGenerationBTip(3, "Lan"));

    /// <summary>
    /// The lead of the portals, 2026-12-15: every price its own, or a tip's line — its gift read back from its amount alone — would name
    /// another gift. One gift per sprite the atlases hold (1 to 13), cheapest first, each one a tip the core takes.
    /// </summary>
    [Fact]
    public void The_tip_tab_shows_thirteen_gifts_one_per_sprite_each_price_its_own()
    {
        var gifts = LiveGenerationBGifts.All;
        Assert.Equal(Enumerable.Range(1, 13).Select(id => (long)id), gifts.Select(gift => gift.Id));
        Assert.Equal(gifts.Count, gifts.Select(gift => gift.Price).Distinct().Count());
        Assert.Equal(gifts.Select(gift => gift.Price).Order(), gifts.Select(gift => gift.Price));
        Assert.All(gifts, gift => Assert.InRange(gift.Price, 1, LiveTipStore.MostAmount));
        Assert.All(gifts, gift => Assert.Same(gift, LiveGenerationBGifts.ById(gift.Id)));
        Assert.All(gifts, gift => Assert.Same(gift, LiveGenerationBGifts.ByPrice(gift.Price)));
        Assert.Null(LiveGenerationBGifts.ById(0));
        Assert.Null(LiveGenerationBGifts.ById(14));
        Assert.Null(LiveGenerationBGifts.ByPrice(3_000));
        Assert.Equal(Desk, LiveGenerationBGifts.Desk().ToJsonString(Relaxed));
    }

    [Fact]
    public void Both_snapshots_carry_the_tip_tab_and_the_maintenance_ones_none()
    {
        Assert.Equal(Desk, Snapshot(TaiXiuLiveBigSmallFrames.Instance.Table(Table([])))["tDC"]!.ToJsonString(Relaxed));
        Assert.Equal(Desk, Snapshot(XocDiaLiveSevenGatesFrames.Instance.Table(Table([])))["tDC"]!.ToJsonString(Relaxed));
        Assert.False(Snapshot(TaiXiuLiveBigSmallFrames.Instance.Maintenance()).ContainsKey("tDC"));
        Assert.False(Snapshot(XocDiaLiveSevenGatesFrames.Instance.Maintenance()).ContainsKey("tDC"));
    }

    [Fact]
    public void A_tip_line_is_told_with_c_999_its_tipper_its_gift_and_the_dealer_and_its_stamp()
    {
        Assert.Equal(
            """[5,{"cmd":15008,"fu":"tipper01","mgs":"","c":999,"tU":"tipper01","dlN":"Lan","dN":"Lan","iId":3,"tst":1765000000123}]""",
            TaiXiuLiveBigSmallFrames.Instance.Chat(Tip).ToJsonString(Relaxed));
        Assert.Equal(
            """[5,{"cmd":14008,"fu":"tipper01","mgs":"","c":999,"tU":"tipper01","dlN":"Lan","dN":"Lan","iId":3,"tst":1765000000123}]""",
            XocDiaLiveSevenGatesFrames.Instance.Chat(Tip).ToJsonString(Relaxed));

        // A player's line as before: no tip field.
        Assert.Equal(
            """[5,{"cmd":15008,"fu":"writer01","mgs":"chào","tst":7,"c":0}]""",
            TaiXiuLiveBigSmallFrames.Instance.Chat(new LiveGenerationBChatLine("writer01", "chào", 7, LiveGenerationBWire.PlayerLine)).ToJsonString(Relaxed));
    }

    /// <summary>Xóc Đĩa Live's history shows a line with <c>iB</c> 0 only, and reads such a tip's dealer from <c>dN</c> (T774/ChatXDLiveController.ts:206-222).</summary>
    [Fact]
    public void A_tip_line_in_a_history_carries_its_writer_text_and_both_dealer_fields()
    {
        var said = new LiveGenerationBChatLine("writer01", "chào", null, LiveGenerationBWire.PlayerLine);
        var tip = Tip with { Stamp = null };
        Assert.Equal(
            """[{"fu":"writer01","mgs":"chào"},{"fu":"tipper01","mgs":"","c":999,"tU":"tipper01","dlN":"Lan","dN":"Lan","iId":3}]""",
            Snapshot(TaiXiuLiveBigSmallFrames.Instance.Table(Table([said, tip])))["cH"]!.ToJsonString(Relaxed));
        Assert.Equal(
            """[{"fu":"writer01","mgs":"chào","iB":0},{"fu":"tipper01","mgs":"","c":999,"tU":"tipper01","dlN":"Lan","dN":"Lan","iId":3,"iB":0}]""",
            Snapshot(XocDiaLiveSevenGatesFrames.Instance.Table(Table([said, tip])))["cH"]!.ToJsonString(Relaxed));
    }

    /// <summary>
    /// A tip the room kept keeps its amount and dealer (LiveTipStore): its line names the gift of that price, and the dealer — the live source's
    /// name — without a bracket the page's rich text would read as a tag's (T099/ItemChatLive.ts:60); none named, "Dealer". An amount that is
    /// no gift's is not told.
    /// </summary>
    [Fact]
    public void A_room_tip_names_its_gift_by_its_amount_and_its_dealer_without_brackets()
    {
        var game = new TaiXiuLiveBigSmallGame();
        Assert.Equal(
            new LiveGenerationBChatLine("tipper01", "", 9, LiveGenerationBWire.TipLine, new LiveGenerationBTip(3, "color=#ff0000Lan/color")),
            LiveGenerationBNarration.ChatLineOf(game, TipLine(5_000, "<color=#ff0000>Lan</color>"), 9));
        Assert.Equal(new LiveGenerationBTip(13, "Dealer"), LiveGenerationBNarration.ChatLineOf(game, TipLine(10_000_000, null), 9)!.Tip);
        Assert.Equal(new LiveGenerationBTip(1, "Dealer"), LiveGenerationBNarration.ChatLineOf(game, TipLine(1_000, " <> "), 9)!.Tip);
        Assert.Null(LiveGenerationBNarration.ChatLineOf(game, TipLine(3_000, "Lan"), 9));
        Assert.Null(LiveGenerationBNarration.ChatLineOf(game, TipLine(null, "Lan"), 9));

        // A player's line as before.
        var said = new LivestreamChatLine(1, 2305, LivestreamChatKind.Line, "writer01", "txl", null, null, DateTimeOffset.UnixEpoch);
        Assert.Equal(new LiveGenerationBChatLine("writer01", "TXL", 9, LiveGenerationBWire.PlayerLine), LiveGenerationBNarration.ChatLineOf(game, said, 9));
    }

    private static LivestreamChatLine TipLine(long? amount, string? dealer) =>
        new(1, 2305, LivestreamChatKind.Tip, "tipper01", null, amount, dealer, DateTimeOffset.UnixEpoch);

    private static LiveGenerationBTable Table(IReadOnlyList<LiveGenerationBChatLine> chat) =>
        new(7_001, LiveGenerationBPhase.Betting, 30_000, 45_000, [], [], null, 0, "Lan", chat, 2);

    private static JsonObject Snapshot(JsonArray frame) => frame[1]!.AsObject();
}
