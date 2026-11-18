using System.Text.Json.Nodes;

namespace Platform.Infrastructure.Games.Live.Shell;

/// <summary>
/// The paths of the C5 live pages' two sockets (docs/THIET-KE-LIVE.md §6.2): served by the game host (C5LiveHosting), handed out by the
/// Api (LiveEndpoints, get-bid's <c>c5_config</c>) — one definition for both processes, so they cannot drift apart.
/// </summary>
public static class C5Paths
{
    /// <summary>The game socket; the page adds <c>?token=&amp;tableId=&amp;gameId=</c> in its own order.</summary>
    public const string GameSocket = "/ws/c5-live";

    /// <summary>The chat socket; the page adds <c>?access_token=&amp;room_id=</c>.</summary>
    public const string ChatSocket = "/ws/c5-chat";

    /// <summary>
    /// The win ranking every C5 page asks (<c>?gameId=&lt;gid&gt;</c>), on the Api's <c>/api100</c> — served by the game host, where the lanes'
    /// racers live: Caddy routes this one path there (live-core-7).
    /// </summary>
    public const string Ranking = "/api100/gameapi/public/ranking";
}

/// <summary>
/// The absolute URLs the core serves a C5 live page on (docs/THIET-KE-LIVE.md §6.2), built by the Api from
/// <c>Platform:PublicOrigin</c>: what a bundle's CONFIG points its keys at. Whether a bundle reads a URL from its CONFIG or from
/// endpoints.json is its own (each family reads other keys); the URLs are the same.
/// </summary>
/// <param name="ApiDomain"><c>https://host/</c>: the bundles add <c>id</c> (<c>C5SBL_Define.ts:200-210</c>, <c>C5BCLConfig.ts:45-55</c>).</param>
/// <param name="SportDomain">
/// <c>https://host/gw/live/sport/</c>: the bundles add <c>?command=get-token</c> (<c>C5BCLConfig.ts:57-59</c>, <c>C5SBL_Define.ts:216-218</c>).
/// </param>
/// <param name="RefreshMoney">The balance a page shows (<c>C5BCLCallAPI.ts:95-103</c>, <c>C5_RHLViewController.ts:752-763</c>).</param>
/// <param name="Ranking">The ranking, the game's id appended by the page (<c>C5BCLConfig.ts:77-79</c>, <c>C5_RHLDefine.ts:187-189</c>).</param>
/// <param name="GameSocket">The game socket (C3b step 3); the page adds <c>?token=&amp;tableId=&amp;gameId=</c>.</param>
/// <param name="ChatSocket">The chat socket (C3b step 4); the page adds <c>?access_token=&amp;room_id=</c>.</param>
/// <param name="StreamToken">The video ticket (C3a.2).</param>
public sealed record C5Urls(
    string ApiDomain,
    string SportDomain,
    string RefreshMoney,
    string Ranking,
    string GameSocket,
    string ChatSocket,
    string StreamToken);

/// <summary>
/// One C5 bundle's CONFIG — what its CONFIG_URL answers, the base64 of this JSON (every family decodes it with <c>atob</c>:
/// <c>C5SBL_Initor.ts:36-47</c>, <c>C5_RHLInitor.ts:76-90</c>, <c>C5XDLGameController.ts:65-75</c>): its keys, built from the core's URLs.
/// </summary>
/// <param name="Bundle">
/// The bundle's name: the prefix of its endpoints.json keys and the last segment of its CONFIG_URL — <c>c5-sicbo-livestream</c>,
/// <c>c5_baccaratlivestream</c>, exactly as the client spells it.
/// </param>
/// <param name="Keys">Its keys, every name exactly as the bundle reads it (<c>c5_sicbolive_ws_url</c>, <c>api_domain</c>…).</param>
public sealed record C5BundleConfig(string Bundle, Func<C5Urls, JsonObject> Keys);

/// <summary>The C5 bundles whose CONFIG the Api serves.</summary>
public interface IC5BundleCatalog
{
    /// <summary>Every bundle a game lane has given its CONFIG.</summary>
    IReadOnlyCollection<C5BundleConfig> All { get; }
}

/// <summary>
/// The C5 bundles' CONFIG, each added by its game lane — ONE line per bundle, its keys living in the family's version folder
/// (docs/HUONG-DAN-VIET-GAME-LIVE.md): e.g. <c>new("c5-sicbo-livestream", Sicbo.C5Live.SicboC5LiveConfig.Keys),</c>. A bundle not
/// listed answers 404 with nothing in the body: its page waits for its CONFIG and loads no further.
/// </summary>
public sealed class C5BundleCatalog : IC5BundleCatalog
{
    private static readonly IReadOnlyCollection<C5BundleConfig> Bundles =
    [
        // The game lanes add their bundle here, in gid order.
        new(RongHo.Live.RongHoLiveConfig.Bundle, RongHo.Live.RongHoLiveConfig.Keys),
        new(XocDia.C5Live.XocDiaC5LiveConfig.Bundle, XocDia.C5Live.XocDiaC5LiveConfig.Keys),
        new(global::Platform.Infrastructure.Games.Sicbo.Live.SicboLiveConfig.Bundle, global::Platform.Infrastructure.Games.Sicbo.Live.SicboLiveConfig.Keys),
        new(Baccarat.Live.BaccaratLiveConfig.Bundle, Baccarat.Live.BaccaratLiveConfig.Keys),
        new(global::Platform.Infrastructure.Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotConfig.Bundle, global::Platform.Infrastructure.Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotConfig.Keys),
        new(Baccarat.LongBao.BaccaratLongBaoConfig.Bundle, Baccarat.LongBao.BaccaratLongBaoConfig.Keys),
        new(XocDia.C5Jackpot.XocDiaC5JackpotConfig.Bundle, XocDia.C5Jackpot.XocDiaC5JackpotConfig.Keys),
        new(global::Platform.Infrastructure.Games.Roulette.Live.RouletteLiveConfig.Bundle, global::Platform.Infrastructure.Games.Roulette.Live.RouletteLiveConfig.Keys),
    ];

    public IReadOnlyCollection<C5BundleConfig> All => Bundles;
}
