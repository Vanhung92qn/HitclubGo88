using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.XocDia.C5Live;

/// <summary>
/// The CONFIG of Xóc Đĩa Techplay's page, bundle <c>c5-xocdialivestream</c> (gid 321; docs/HOP-DONG-XOC-DIA-C5.md §1): the keys its
/// <c>parseConfig</c> reads (r000/C5XDLGameController.ts:77-85), each pointed at the core's URL. The page keeps its endpoints.json value for a
/// key it is not given; the video's two keys (<c>c5_xocdialive_video_app_url</c>, <c>_video_web_url</c>) are the core's, never given here
/// (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.10).
/// </summary>
public static class XocDiaC5LiveConfig
{
    /// <summary>The bundle, as the client spells it: its endpoints.json keys' prefix and its CONFIG_URL's last segment.</summary>
    public const string Bundle = "c5-xocdialivestream";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_xocdialive_ws_url"] = urls.GameSocket,
            ["c5_xocdialive_chat_ws_url"] = urls.ChatSocket,
            ["c5_xocdialive_stream_token_api_url"] = urls.StreamToken,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
        };
    }
}
