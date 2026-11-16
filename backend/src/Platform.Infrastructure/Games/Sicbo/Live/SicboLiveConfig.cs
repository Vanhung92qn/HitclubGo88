using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.Sicbo.Live;

/// <summary>
/// The CONFIG of the Sicbo live page (bundle <c>c5-sicbo-livestream</c>, docs/THIET-KE-SICBO-LIVE.md §7.1): every key its <c>parseConfig</c> reads
/// (c5-sicbo-livestream r000/C5SBL_Initor.ts:48-57), spelled as it reads them, pointed at the core's URLs. Two keys are new — the page reads
/// them after the lane's client patch #46: the balance and the ranking, whose original URLs are cut out of <c>api_domain</c> by its dots and
/// cannot point at our domain (r000/C5SBL_Define.ts:212-214, 228-238). No video page key: the video is the core's (C3a.2).
/// </summary>
public static class SicboLiveConfig
{
    /// <summary>The bundle's name: its endpoints.json keys' prefix and its CONFIG_URL's last segment.</summary>
    public const string Bundle = "c5-sicbo-livestream";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_sicbolive_ws_url"] = urls.GameSocket,
            ["c5_sicbolive_chat_ws_url"] = urls.ChatSocket,
            ["c5_sicbolive_stream_token_api_url"] = urls.StreamToken,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
            ["refresh_money_url"] = urls.RefreshMoney,
            ["ranking_url"] = urls.Ranking,
        };
    }
}
