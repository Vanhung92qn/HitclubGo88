using System.Text.Json.Nodes;
using Games.Baccarat;
using Games.Baccarat.Live;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.Baccarat.Live;

/// <summary>
/// The CONFIG of the bundle <c>c5_baccaratlivestream</c> (docs/THIET-KE-BACCARAT-LIVE.md §8.1): every key its <c>parseConfig</c> reads that
/// the core serves, named exactly as it reads them (r001/C5_Initor.ts:48-59). Its ONE line in C5BundleCatalog.
/// <list type="bullet">
/// <item>The two sockets, bare: the page adds <c>?token=…&amp;tableId=…&amp;gameId=…</c> and <c>?access_token=…&amp;room_id=…</c> itself
///   (r001/C5BCRL_Define.ts:182-188).</item>
/// <item><c>api_domain</c>, <c>sport_domain</c>: the page adds <c>id</c> and <c>?command=get-token</c> (C5BCRL_Define.ts:162-180).</item>
/// <item><c>sub_api_domain</c>: the page builds its balance and its ranking as <c>sub_api_domain</c> + path, straight (C5BCRL_Define.ts:174-176,
///   190-192 — unlike Sicbo, nothing cut from <c>api_domain</c>), so it is the core's <c>/api100/</c>: the two URLs it builds are the core's.</item>
/// <item>The stream-token URL the page asks its Dealer video's ticket at (the core's; the video itself is the core's, C3a.2).</item>
/// <item><c>entries_ratio</c>: what each gate returns when it wins, the stake included — the ratios the page writes "1:" + N on its boxes and
///   in its rules (r000/C5_BaccaratLiveController.ts:329-345), taken from the rules the money layer pays by, so the page never shows a ratio
///   other than the one paid.</item>
/// </list>
/// The stream's name and group stay the page's own (they are the core's <c>C5GameOptions</c> 324); the native video page key is the core's.
/// </summary>
public static class BaccaratLiveConfig
{
    /// <summary>The bundle, as endpoints.json and its CONFIG_URL name it.</summary>
    public const string Bundle = "c5_baccaratlivestream";

    /// <summary>The path under the core's origin the page's balance and ranking paths are added to.</summary>
    public const string SubApiPath = "api100/";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_bacclive_ws_url"] = urls.GameSocket,
            ["c5_bacclive_chat_ws_url"] = urls.ChatSocket,
            ["api_domain"] = urls.ApiDomain,
            ["sub_api_domain"] = urls.ApiDomain + SubApiPath,
            ["sport_domain"] = urls.SportDomain,
            ["c5_bacclive_stream_token_api_url"] = urls.StreamToken,
            ["entries_ratio"] = EntriesRatio(),
        };
    }

    /// <summary>Each gate's listed return as a plain number of stakes (2, 1.95, 10, 13, 13), keyed by its wire name.</summary>
    public static JsonObject EntriesRatio()
    {
        var ratios = new JsonObject();
        foreach (var gate in BaccaratLiveGates.All)
        {
            ratios[BaccaratLiveGates.WireName(gate)] = (decimal)BaccaratLiveRules.ListedReturns[gate] / LiveSettlement.BasisPoints;
        }

        return ratios;
    }
}
