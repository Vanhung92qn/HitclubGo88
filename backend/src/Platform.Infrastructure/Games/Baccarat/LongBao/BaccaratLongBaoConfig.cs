using System.Text.Json.Nodes;
using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Baccarat.Live;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.Baccarat.LongBao;

/// <summary>
/// The CONFIG of the bundle <c>c5_baccaratlongbao</c> (docs/THIET-KE-BACCARAT-LONG-BAO.md §8.1): every key its <c>parseConfig</c> reads that
/// the core serves, named exactly as it reads them (r001/C5_Initor2.ts:48-60 — its own <c>c5_bacclivelongbao_</c> keys, not 324's). Its ONE
/// line in C5BundleCatalog.
/// <list type="bullet">
/// <item>The two sockets, bare: the page adds <c>?token=…&amp;tableId=…&amp;gameId=…</c> and <c>?access_token=…&amp;room_id=…</c> itself
///   (r001/C5BCRLLB_Define.ts:180-186).</item>
/// <item><c>api_domain</c>, <c>sport_domain</c>: the page adds <c>id</c> and <c>?command=get-token</c> (C5BCRLLB_Define.ts:160-178).</item>
/// <item><c>sub_api_domain</c>: the page builds its balance and its ranking as <c>sub_api_domain</c> + path, straight (C5BCRLLB_Define.ts:172-174,
///   188-190), so it is the core's <c>/api100/</c> as Baccarat Live's.</item>
/// <item>The stream-token URL the page asks its Dealer video's ticket at (the core's; the video itself is the core's).</item>
/// <item><c>entries_ratio</c>: what the five gates the page prints "1:" + N on return when they win, the stake included, from the rules the
///   money layer pays by. The bundle's own default is Baccarat Live's (Tie 10, pairs 13: C5BCRLLB_Define.ts:196-202) — wrong for this table:
///   without this the page would print ratios it is not paid.</item>
/// </list>
/// The stream's name and group stay the page's own (they are the core's <c>C5GameOptions</c> 328); the video page keys are the core's.
/// </summary>
public static class BaccaratLongBaoConfig
{
    /// <summary>The bundle, as endpoints.json and its CONFIG_URL name it.</summary>
    public const string Bundle = "c5_baccaratlongbao";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_bacclivelongbao_ws_url"] = urls.GameSocket,
            ["c5_bacclivelongbao_chat_ws_url"] = urls.ChatSocket,
            ["api_domain"] = urls.ApiDomain,
            ["sub_api_domain"] = urls.ApiDomain + BaccaratLiveConfig.SubApiPath,
            ["sport_domain"] = urls.SportDomain,
            ["c5_bacclivelongbao_stream_token_api_url"] = urls.StreamToken,
            ["entries_ratio"] = EntriesRatio(),
        };
    }

    /// <summary>Each listed gate's return as a plain number of stakes (2, 1.95, 9, 12, 12), keyed by its wire name.</summary>
    public static JsonObject EntriesRatio()
    {
        var ratios = new JsonObject();
        foreach (var (gate, returned) in BaccaratLongBaoRules.ListedReturns.OrderBy(entry => entry.Key))
        {
            ratios[BaccaratLongBaoGates.WireName(gate)] = (decimal)returned / LiveSettlement.BasisPoints;
        }

        return ratios;
    }
}
