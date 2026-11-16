using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.TaiXiu.C5Jackpot;

/// <summary>
/// The CONFIG of the Tài Xỉu Jackpot page (bundle <c>c5_taixiujackpot</c>, gid 327; docs/THIET-KE-TAI-XIU-JACKPOT.md §7.2): what its CONFIG_URL
/// answers, every key exactly as its <c>parseConfig</c> reads it (r003/C5TXJP_Initor.ts:92-104). No video key: the video is the core's
/// (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.10); the stream's group and name are the bundle's own, the same the core's feed knows.
/// </summary>
public static class TaiXiuC5JackpotConfig
{
    /// <summary>The bundle's name: its endpoints.json prefix and the last segment of its CONFIG_URL.</summary>
    public const string Bundle = "c5_taixiujackpot";

    /// <summary>The page's keys, built from the core's URLs.</summary>
    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_taixiujackpot_ws_url"] = urls.GameSocket,
            ["c5_taixiujackpot_chat_ws_url"] = urls.ChatSocket,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
            ["refresh_money_api_url"] = urls.RefreshMoney,
            ["chat_ws_room_name"] = "sicbo_77782",
            ["table_id"] = "77782",
        };
    }
}
