using System.Collections.Frozen;
using System.Text.Json.Nodes;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The TV of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (docs/cong/go88/HOP-DONG-LIVE.md §6), on the portal's own origin: what both clients load
/// in the table's web view from <c>configLivestream.livestreamGames[&lt;gid&gt;].urlHtml</c> (T099/TXLiveController.ts and
/// XDLiveController.ts, setTVUrl). It frames a second page of the same folder, picture.html, which plays HITCLUB's table and has no origin:
/// the front door (deploy/portal/Caddyfile, <c>@genbTvPicture</c>) gives that one page its own policy, the only one here that lets a page
/// reach outside. The login's tokens the client writes in the TV's query are read by nothing, and no request's query is logged.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The TV's folder: its page, the picture's, and what the two draw with, by their own names; any other is a 404.</summary>
    public const string LiveTvPath = "/live/tv/";

    private static IResult LiveTvFile(HttpContext http, string name) => SimmsJsonPages.Serve(http, SimmsJsonLiveTv.Files, name);
}

/// <summary>The TV's files, embedded (LiveTv/*, but SOURCES.md: where the picture comes from), and its address for each table.</summary>
internal static class SimmsJsonLiveTv
{
    public static FrozenDictionary<string, SimmsJsonPages.PageFile> Files { get; } =
        SimmsJsonPages.Read("SimmsJsonLiveTv.", "tv.html", "tv.js", "tv.css", "gifts.png", "picture.html", "picture.js", "picture.css");

    /// <summary>
    /// <c>livestreamGames</c>, by the client's own gid (GAMEID.TAIXIU_LIVESTREAM and XOCDIA_LIVESTREAM: T643/MessageCardGameHandler.ts:170-171
    /// in Hitclub, T642 :172-173 in Go88): <c>urlHtml</c> after the profile's <c>homeUrl</c>, which is empty, so on the page's own origin; the
    /// client adds the rest of the query after "&amp;". The other two are read whenever the entry is there (WSLiveGamesHandle.ts:50-61): empty,
    /// the client leaves them out, where a key not sent would be written "undefined".
    /// </summary>
    public static JsonObject Games() => new()
    {
        ["vgmn_110"] = Table(2305),
        ["vgmn_109"] = Table(2306),
    };

    private static JsonObject Table(short gameId) => new()
    {
        ["urlHtml"] = $"{SimmsJsonRest.LiveTvPath}tv.html?game={gameId}",
        ["siteKey"] = "",
        ["urlApiAuthLive"] = "",
    };
}
