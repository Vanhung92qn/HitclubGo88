using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.RongHo.Live;

/// <summary>
/// The CONFIG of Rồng Hổ Live's page (bundle <c>c5-rongho-livestream</c>; docs/THIET-KE-RONG-HO-LIVE.md §7): the bundle cannot start without
/// it (r002/C5_RHLInitor.ts:76-90) and reads these keys, each spelled exactly as <c>parseConfig</c> reads it (r002/C5_RHLInitor.ts:92-105).
/// Its line in <see cref="C5BundleCatalog"/>. The ranking's URL is not among them — the page reads it from endpoints.json alone
/// (r002/C5_RHLDefine.ts:129) —, nor the video player's page: the core's video ticket brings its own (client patch #38).
/// </summary>
public static class RongHoLiveConfig
{
    /// <summary>The bundle's name: its endpoints.json keys' prefix and the last segment of its CONFIG_URL.</summary>
    public const string Bundle = "c5-rongho-livestream";

    /// <summary>
    /// The page's chat room (r002/C5_RHLDefine.ts:111), named in its CONFIG too so the page and the room registered on the game host can only
    /// be one (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7: family C reads <c>chat_ws_room_name</c>).
    /// </summary>
    public const string ChatRoomId = "dragontiger_314";

    /// <summary>The keys, from the core's URLs.</summary>
    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_rongholive_ws_url"] = urls.GameSocket,
            ["c5_rongholive_chat_ws_url"] = urls.ChatSocket,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
            ["refresh_money_api_url"] = urls.RefreshMoney,
            ["c5_rongholive_stream_token_api_url"] = urls.StreamToken,
            ["chat_ws_room_name"] = ChatRoomId,
        };
    }
}
