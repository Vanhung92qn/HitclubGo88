using System.Text.Json.Nodes;
using static Platform.Protocol.Live.LiveGenerationBFrame;

namespace Platform.Protocol.Live;

/// <summary>
/// One gift of the dealer's tip tab (<c>tDC.iS</c>, docs/cong/go88/HOP-DONG-LIVE.md §2.4): its <c>iId</c> — the page draws it as the sprites
/// <c>tipDealerItem_&lt;iId&gt;</c> and <c>chatTipItem_&lt;iId&gt;</c> of its atlases (_atlas/TaiXiuLive.plist, _atlas/GameLiveGeneral.plist:7-207,
/// 1 to 13) —, its price <c>v</c> in coins and its name <c>iN</c>.
/// </summary>
public sealed record LiveGenerationBGift(long Id, long Price, string Name);

/// <summary>
/// The gifts both games' tip tabs show, the same thirteen (the lead of the portals, 2026-12-15): one per sprite of the atlases, cheapest first,
/// every price its own — a tip's line names its gift by its price (<see cref="ByPrice"/>), as the tip keeps only its amount.
/// </summary>
public static class LiveGenerationBGifts
{
    /// <summary>The gifts in the order the tab lays them out (T640/TabTipDealerControler.ts:123-147: the n-th cell is the n-th gift).</summary>
    public static IReadOnlyList<LiveGenerationBGift> All { get; } =
    [
        new(1, 1_000, "Hoa hồng"),
        new(2, 2_000, "Kẹo mút"),
        new(3, 5_000, "Kem"),
        new(4, 10_000, "Chuối"),
        new(5, 20_000, "Dép"),
        new(6, 50_000, "Trà sữa"),
        new(7, 100_000, "Bia"),
        new(8, 200_000, "Nụ hôn"),
        new(9, 500_000, "Trái tim"),
        new(10, 1_000_000, "Nhẫn kim cương"),
        new(11, 2_000_000, "Điện thoại"),
        new(12, 5_000_000, "Kim cương"),
        new(13, 10_000_000, "Vương miện"),
    ];

    /// <summary>The gift a page names by its <c>iId</c>, or null for one the tab never shows.</summary>
    public static LiveGenerationBGift? ById(long id) => All.FirstOrDefault(gift => gift.Id == id);

    /// <summary>The gift a tip of <paramref name="price"/> was, or null for an amount that is no gift's.</summary>
    public static LiveGenerationBGift? ByPrice(long price) => All.FirstOrDefault(gift => gift.Price == price);

    /// <summary>
    /// <c>tDC</c> of a snapshot: the tab's gifts, <c>{iId, v, iN, dT}</c> each (T640/TabTipDealerControler.ts:135-138); <c>dT</c> 0, no wait
    /// after a gift (T640/ItemTipDealer.ts:33 counts down only another value).
    /// </summary>
    public static JsonObject Desk() => new()
    {
        ["iS"] = new JsonArray([.. All.Select(gift => (JsonNode)new JsonObject
        {
            ["iId"] = Whole(gift.Id),
            ["v"] = Whole(gift.Price),
            ["iN"] = gift.Name,
            ["dT"] = Whole(0),
        })]),
    };
}
