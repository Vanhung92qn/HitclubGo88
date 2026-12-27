using System.Collections.Frozen;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The C5 tables' video page (docs/cong/THIET-KE-C5-DOI-B.md §2.14), on the portal's own origin: what the eight bundles load in their
/// iframe (C5LiveStream._loadIframe, XD:5417-5455) from <c>c5Config</c>'s <c>urlLive + urlLivePath</c>. It asks the table's ticket
/// (<see cref="Live.LiveEndpoints.StreamTokenPath"/>) and frames the operator's player page. The player's token rides in its query: nothing
/// here reads it, and no request's query is logged (PlatformHostingExtensions).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The page's folder: the page, its script, its style and its one image, by their own names; any other is a 404.</summary>
    public const string C5PlayerPath = "/live/c5/";

    private static IResult C5PlayerFile(HttpContext http, string name) => SimmsJsonPages.Serve(http, SimmsJsonC5Player.Files, name);
}

/// <summary>The video page's files, embedded (C5Player/player.*).</summary>
internal static class SimmsJsonC5Player
{
    /// <summary>The page itself, under <see cref="SimmsJsonRest.C5PlayerPath"/>.</summary>
    public const string Page = "player.html";

    public static FrozenDictionary<string, SimmsJsonPages.PageFile> Files { get; } =
        SimmsJsonPages.Read("SimmsJsonC5Player.", Page, "player.js", "player.css", "player.png");
}
