using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Infrastructure.Games.Roulette.Live;

/// <summary>
/// The CONFIG of Roulette C5's page, bundle <c>c5-roullet</c> (gid 435; docs/HOP-DONG-ROULETTE-C5.md §1): the keys its <c>parseConfig</c>
/// reads (r000/C5RoulletGameController.ts:80-86), each pointed at the core's URL. The page reads its CONFIG_URL, not get-bid: get-bid's
/// way runs only when <c>c5Config.c5_roullet_ws_url</c> and the lobby's <c>api_domain</c> are both there (:68), and neither is. 🔴
/// <c>api_domain</c> and <c>sport_domain</c> overwrite the endpoints.json values with no fallback — a key not given is <c>undefined</c> and the
/// page stands still —, and the socket is <c>c5_roulletlive_ws_url</c> (not the gate's <c>c5_roullet_ws_url</c>). The video's keys are the
/// core's, never given here (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.10).
/// </summary>
public static class RouletteLiveConfig
{
    /// <summary>The bundle, as the client spells it: its endpoints.json keys' prefix and its CONFIG_URL's last segment.</summary>
    public const string Bundle = "c5-roullet";

    public static JsonObject Keys(C5Urls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["c5_roulletlive_ws_url"] = urls.GameSocket,
            ["c5_chat_ws_url"] = urls.ChatSocket,
            ["c5_stream_token_api_url"] = urls.StreamToken,
            ["api_domain"] = urls.ApiDomain,
            ["sport_domain"] = urls.SportDomain,
        };
    }
}
