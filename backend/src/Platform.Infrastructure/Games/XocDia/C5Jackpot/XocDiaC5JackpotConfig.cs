using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.XocDia.C5Jackpot;

/// <summary>
/// The CONFIG of Xóc Đĩa Jackpot's page, bundle <c>c5-xocdiajackpot</c> (gid 329; docs/HOP-DONG-XOC-DIA-C5.md §1): the keys its
/// <c>parseConfig</c> reads (r000/C5XDLJPGameController.ts:78-84), each pointed at the core's URL. 🔴 This page keeps NO endpoints.json value
/// for these keys — a key not given is <c>undefined</c> and the page stands still —, so all five are given. The video's keys are the core's,
/// never given here (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.10).
/// </summary>
public static class XocDiaC5JackpotConfig
{
    /// <summary>The bundle, as the client spells it: its endpoints.json keys' prefix and its CONFIG_URL's last segment.</summary>
    public const string Bundle = "c5-xocdiajackpot";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_xocdiajackpot_ws_url"] = urls.GameSocket,
            ["c5_chat_ws_url"] = urls.ChatSocket,
            ["c5_stream_token_api_url"] = urls.StreamToken,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
        };
    }
}
