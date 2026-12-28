using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The remote FAQ's images (Tài Xỉu MD5 step M6, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3; Tài Xỉu 100's rules, docs/cong/go88/
/// HOP-DONG-TAI-XIU.md §6; Xóc Đĩa 2009's, HOP-DONG-XOC-DIA.md §20; Aviator's, HOP-DONG-AVIATOR.md §1; the Live tables',
/// docs/cong/THIET-KE-C5-DOI-B.md §2.15). The client's PopupFAQRemote loads
/// <c>popupFAQRemoteConfig.url + URLs[i]</c> as an image (T616/PopupFAQRemote.ts fetchImg: Go88 :142-153, Hitclub :151-162).
/// <list type="bullet">
/// <item>Served: <c>GET /faq/&lt;image&gt;-&lt;sha8&gt;.png</c>, the image one of those tools/faq-images draws (Faq/*.png, embedded),
/// <c>sha8</c> the first 8 hex digits of the sha256 of its own bytes. A changed image is a new name, so each is cached for good.</item>
/// <item>Those names only: any other path under <c>/faq/</c> is a 404, and nothing lists them. GET only.</item>
/// <item>On this wire alone (<see cref="RestDialects"/>): Sunwin's api has no such path.</item>
/// </list>
/// The profile's <c>popupFAQRemoteConfig</c> points the help buttons at them (<see cref="SimmsJsonFaq.ProfileEntry(PublicOrigin)"/>).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The images' folder; an image's whole path is this, then its served name.</summary>
    public const string FaqPath = "/faq/";

    /// <summary>An image's bytes never change under its name.</summary>
    private const string FaqCacheControl = "public, max-age=31536000, immutable";

    private static IResult FaqImage(HttpContext http, string name)
    {
        if (!SimmsJsonFaq.Images.TryGetValue(name, out var image))
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = FaqCacheControl;
        return Results.Bytes(image, "image/png");
    }
}

/// <summary>
/// The remote FAQ's images, embedded, by their served name (<see cref="SimmsJsonRest.FaqPath"/>), and the profile's
/// <c>popupFAQRemoteConfig</c> that points the client's help buttons at them.
/// </summary>
internal static class SimmsJsonFaq
{
    /// <summary>
    /// Whether the releases the players run load a remote FAQ image: the client patch FAQ-1, in the Client lane's package X for both
    /// portals, released on 26/12. A server with this true must not run in front of an older release (Go88 6c6370ff7, Hitclub 7c84fc633):
    /// its fetchImg reads <c>getContent</c> off what <c>cc.loader.load</c> gives, which Cocos 2.4.15 never has
    /// (T616/PopupFAQRemote.ts:162), so an entry here is a TypeError and an empty popup there. One switch for both portals.
    /// </summary>
    internal const bool ReleaseLoadsRemoteImages = true;

    private const string ResourcePrefix = "SimmsJsonFaq.";

    /// <summary>
    /// Each help button's entry: the key the client asks with, the prefab it opens in landscape and in portrait
    /// (CommonPrefabsManager.showPopupFAQRemote: <c>path</c>, <c>pathPortrait</c> in portrait, Hitclub T642 :2131-2142, Go88 T641 :1983-1994),
    /// and the images each shows, page after page, as tools/faq-images names them (each manifest's <c>key</c> says the same). No portrait
    /// image: fetchImg takes <c>URLs</c> when <c>URLsPortrait</c> is empty (T616/PopupFAQRemote.ts fetchImg, both clients).
    /// <list type="bullet">
    /// <item><c>taixiuBalance</c>: Tài Xỉu 100's "?" (TXController.ts:516, both clients), in the popup the client opens with no path of
    /// its own; its images are the size of MD5's check image, measured whole in that popup (HOP-DONG-TAI-XIU-MD5.md §11 item 3).</item>
    /// <item><c>taiXiuMD5</c>: Tài Xỉu MD5's rules (TaiXiuMd5Controller.ts:550-552), in MD5's own popups, measured on 15/12.</item>
    /// <item><c>taiXiuMD5GuideCheck</c>: the button drawn in MD5's rules, the FAQ button and Thống kê phiên's help
    /// (TaiXiuMd5Controller.ts:1803-1805, TKPTXMD5.ts:400, TaiXiuMD5FAQ.ts:17).</item>
    /// <item><c>lodeST</c>: Lô Đề Siêu Tốc MD5's "?" in the back menu (T590/InGameBackPopupLode.ts:37, both clients), in the popup the
    /// client opens with no path of its own, as <c>taixiuBalance</c>.</item>
    /// <item><c>xocDia</c>: Xóc Đĩa 2009's three pages, which the client opens by their index: 0 the rules (the room's "?",
    /// GameConfigManager.ts:318), 1 the MD5 check (XocDiaController.ts:1700), 2 "Hũ Phụng" (:1709; PopupBauCuaLSHu.ts:136). The game is
    /// played in landscape alone.</item>
    /// <item><c>aviator</c>: the "Luật chơi" of Aviator's side menu (PopupBackAviator.ts:59-65), in the popup of <c>taixiuBalance</c>,
    /// which it opens in landscape alone (<c>showPopupFAQRemote</c>'s default).</item>
    /// <item><c>bauCuaBonus</c>: Bầu Cua Bonus 3012's one page, the "?" of its back menu (Hitclub T015/BauCuaBonusMainMenu.ts:18, Go88
    /// T016/BauCuaBonusMainMenu.ts:18), asked for with no orientation, so the popup of <c>taixiuBalance</c> in landscape. The game is
    /// played in landscape alone.</item>
    /// <item><c>daovang</c>: Đào Vàng 607's one page, the "?" of its back menu (subgames/daovang/scripts/T047/PopupBackDaoVang.ts
    /// onClickFaq, the same lines on both portals), asked for with no orientation, so the popup of <c>taixiuBalance</c> in landscape.</item>
    /// <item><c>plinko</c>: Plinko 608's one page, the "Luật chơi" of its back menu (Hitclub subgames/plinko/scripts/T650/PopupBackPlinko.ts:62-68,
    /// Go88 subgames/plinko/scripts/T649/PopupBackPlinko.ts:62-68), asked for with no orientation, so the popup of <c>taixiuBalance</c> in
    /// landscape. The game is played in landscape alone.</item>
    /// <item><c>8Gates</c>: Bát Môn's two pages, the rules and the jackpot, in a popup of its own (8Gates/PopupFAQ, the same prefab on both
    /// portals; the "?", T058/EightGateController.ts), which shows an image 1140 wide as it is. In landscape alone.</item>
    /// <item><c>hacHong</c>: Hắc Hồng 610's two pages, the rules and the jackpot, in a popup of its own: HHPopupManager.showHelpPopup holds
    /// the prefab (its popupFAQ, a HHPopupFAQRemote) and only calls <c>setGameID("hacHong")</c> (T125/HHPopupManager.ts:45-50, the same on
    /// both portals; the "?" is T125/HHMainMenu.ts:19), so no <c>path</c> of this entry is ever loaded — they carry the common popup's, which
    /// nothing reads. In landscape alone, 1040 wide as the prefab shows it.</item>
    /// <item><c>tamhoa</c>: Tam Hoa 602's one page, in a popup of its own, as Hắc Hồng's: DWPopupManager.showHelpPopup holds the prefab and
    /// only calls <c>setGameID("tamhoa")</c> (T057/DWPopupManager.ts:62-67, the same on both portals), so no <c>path</c> of this entry is
    /// read. One page on purpose: that prefab's page arrows name Hắc Hồng's class, so nobody could turn to a second
    /// (docs/cong/go88/HOP-DONG-TAM-HOA.md §12, TH6). In landscape alone.</item>
    /// <item><c>taixiuLive</c>: Live Tài Xỉu 2305's "?" (TXLiveController.ts, Go88 T099 :604, Hitclub :602), in the popup of <c>taixiuBalance</c>.
    /// Live Xóc Đĩa 2306 opens the client's own popup and asks for no key.</item>
    /// <item><c>vgmn_203</c>: Long Tu 612's "Luật chơi" (LongTuFunction.onRulesClick, both clients), which asks under the client's own
    /// <c>GAMEID.LONG_TU</c> and in landscape alone. Its <c>path</c> and <c>pathPortrait</c> go unread: the game instantiates its own
    /// prefab (<c>longtu/_frompack/PopupFAQLongTu.prefab</c>, the same in both clients) and only sets the id on it. That prefab's scroll
    /// view shows 1255x535 with the sprite in RAW size, so the image is shown whole and unscaled.</item>
    /// <item><c>RussianRoulette</c>: Cò Quay Nga 611's rules button (RRPopupManager.showHelpPopup, T668 of both clients), in landscape
    /// alone. Like Long Tu, the game instantiates its own prefab (<c>russianroulette/_frompack/RRPopupFAQRemote.prefab</c>) and only sets
    /// the id on it, so neither path is read; that prefab shows the image in RAW size, unscaled, in a content node 1130x510.</item>
    /// <item>The eight C5 tables' "LUẬT CHƠI" (T067/C5GameAdapter.ts showGuide :320-334, both clients), in landscape alone, each under the key
    /// the client falls back to while its <c>c5Config</c> entry sends an empty <c>faqKey</c>: its FAQ_KEY table (:59-65, note the capital C of
    /// <c>C5XocDiaLiveBigWin</c>), or "c5" and the table's name in C5Game (:20-31, :311-318).</item>
    /// </list>
    /// </summary>
    private static readonly (string Key, string Path, string PathPortrait, string[] Landscape, string[] Portrait)[] Entries =
    [
        ("taixiuBalance", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["taixiu-rules-landscape"], ["taixiu-rules-portrait"]),
        ("taiXiuMD5", "PopupFAQ/PopupFAQRemoteTXMD5", "PopupFAQ/PopupFAQRemoteTXMD5_portrait", ["txmd5-rules-landscape"], ["txmd5-rules-portrait"]),
        ("taiXiuMD5GuideCheck", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["txmd5-check-landscape"], ["txmd5-check-portrait"]),
        ("lodeST", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["lodest-rules-landscape"], ["lodest-rules-portrait"]),
        ("xocDia", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["xocdia-rules-landscape", "xocdia-md5-landscape", "xocdia-hu-landscape"], []),
        ("aviator", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["aviator-rules-landscape"], []),
        ("bauCuaBonus", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["baucuabonus-rules-landscape"], []),
        ("daovang", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["daovang-rules-landscape"], []),
        ("plinko", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["plinko-rules-landscape"], []),
        ("8Gates", "8Gates/PopupFAQ", "8Gates/PopupFAQ", ["batmon-rules-landscape", "batmon-hu-landscape"], []),
        ("hacHong", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote", ["hachong-rules-landscape", "hachong-hu-landscape"], []),
        ("tamhoa", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote", ["tamhoa-rules-landscape"], []),
        ("taixiuLive", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-taixiu-landscape"], ["live-taixiu-portrait"]),
        ("vgmn_203", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["longtu-rules-landscape"], []),
        ("RussianRoulette", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["russianroulette-rules-landscape"], []),
        ("c5BaccaratLongBao", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-baccarat-long-bao-landscape"], []),
        ("c5BaccaratBigWin", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-baccarat-landscape"], []),
        ("c5RongHo", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-rongho-landscape"], []),
        ("c5BauCua", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-baucua-landscape"], []),
        ("C5XocDiaLiveBigWin", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-xocdia-landscape"], []),
        ("c5SicboBigWin", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-sicbo-landscape"], []),
        ("c5Roulette", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-roulette-landscape"], []),
        ("c5TaiXiuJp", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", ["live-taixiu-jackpot-landscape"], []),
    ];

    /// <summary>Every embedded image by its served name, <c>&lt;image&gt;-&lt;sha8&gt;.png</c>.</summary>
    public static FrozenDictionary<string, byte[]> Images { get; } = Load();

    /// <summary>The profile's <c>popupFAQRemoteConfig</c>, by <see cref="ReleaseLoadsRemoteImages"/>.</summary>
    public static JsonObject ProfileEntry(PublicOrigin origin) => ProfileEntry(origin, ReleaseLoadsRemoteImages);

    /// <summary>
    /// <c>{}</c>, or, once the releases load remote images, <c>url</c> (the images' folder, on the portal's origin: fetchImg loads
    /// <c>url + URLs[i]</c>) and one entry per help button (<see cref="Entries"/>). The client takes an entry whole, with no defaults merged
    /// (a missing <c>URLsPortrait</c> is a TypeError in portrait), so each has all twelve fields of its own class, in that class's order
    /// (T616/PopupFAQRemote.ts:14-25), the values MD5's measuring run gave (15/12): no scrolling, the prefab's own title, nothing clickable but
    /// what the prefab has; the page numbers where there are pages to turn.
    /// </summary>
    internal static JsonObject ProfileEntry(PublicOrigin origin, bool releaseLoadsRemoteImages)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (!releaseLoadsRemoteImages)
        {
            return [];
        }

        var config = new JsonObject { ["url"] = origin.Https(SimmsJsonRest.FaqPath) };
        foreach (var entry in Entries)
        {
            config[entry.Key] = new JsonObject
            {
                ["URLs"] = ServedNamesOf(entry.Landscape),
                ["URLsPortrait"] = ServedNamesOf(entry.Portrait),
                ["path"] = entry.Path,
                ["pathPortrait"] = entry.PathPortrait,
                ["isShowPage"] = entry.Landscape.Length > 1,
                ["isChangeTitleContent"] = false,
                ["titleContent"] = string.Empty,
                ["isScrollView"] = false,
                ["isScrollViewPortrait"] = false,
                ["isStackImages"] = false,
                ["openLinksAction"] = null,
                ["openLinksActionPortrait"] = null,
            };
        }

        return config;
    }

    private static JsonArray ServedNamesOf(string[] images) => new([.. images.Select(image => (JsonNode)ServedNameOf(image))]);

    /// <summary>An image's served name by the name tools/faq-images gave it; none embedded is an error, never a name that 404s.</summary>
    private static string ServedNameOf(string image) =>
        Images.Keys.SingleOrDefault(name => name.Length == image.Length + "-00000000.png".Length && name.StartsWith(image + "-", StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"No FAQ image {image} is embedded.");

    private static FrozenDictionary<string, byte[]> Load()
    {
        var assembly = typeof(SimmsJsonFaq).Assembly;
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var bytes = copy.ToArray();
            var image = resource[ResourcePrefix.Length..^".png".Length];
            images.Add($"{image}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}.png", bytes);
        }

        return images.Count > 0 ? images.ToFrozenDictionary(StringComparer.Ordinal) : throw new InvalidOperationException("No FAQ image is embedded.");
    }
}
