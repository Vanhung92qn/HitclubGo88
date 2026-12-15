using System.Globalization;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Classic;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page's match socket frames (docs/HOP-DONG-VOLTA.md §4), in the provider's own shape (the capture of 2026-11-18): a league
/// object <c>{"0":2008,"1":"Volta League","2":[match]}</c>, a match an object of string-number keys. Only the fields the page reads are
/// written — 0 start · 1 playing · 2/3 teams · 7 the one market · 8 the match number · 19/20 logos · 24 the totals · 25 the winner and 28
/// the finish once there is a result — never field "31" (the provider's own players' bets). Pure.
/// </summary>
internal static class VoltaClassicFrames
{
    /// <summary>The league's name as the provider sends it.</summary>
    public const string LeagueName = "Volta League";

    /// <summary>The frame of the page's match socket: <c>{"t":"current","d":"&lt;the leagues, as a JSON string&gt;"}</c> (r006/VoltaSocket.ts:63-76).</summary>
    public static string Current(VoltaMatchShown? match, DateTimeOffset now) => Current(match is null ? null : Match(match, now));

    /// <summary>The frame of the page's match socket with <paramref name="match"/> as a wire wrote it (<see cref="IVoltaClassicWire.MatchOf"/>).</summary>
    public static string Current(JsonObject? match) =>
        new JsonObject { ["t"] = "current", ["d"] = Leagues(match).ToJsonString() }.ToJsonString();

    /// <summary>
    /// The leagues: the one Volta league with the match the page is shown, or with none before the feed saw one. The REST list
    /// (<c>/volta</c>) is this same array, sent as it is (r006/VoltaSocket.ts:69-76).
    /// </summary>
    public static JsonArray Leagues(VoltaMatchShown? match, DateTimeOffset now) => Leagues(match is null ? null : Match(match, now));

    /// <summary>The leagues with <paramref name="match"/> as a wire wrote it (<see cref="IVoltaClassicWire.MatchOf"/>), or with none.</summary>
    public static JsonArray Leagues(JsonObject? match) =>
    [
        new JsonObject
        {
            ["0"] = VoltaFeedLeague,
            ["1"] = LeagueName,
            ["2"] = match is null ? new JsonArray() : new JsonArray(match),
        },
    ];

    /// <summary>The answer to a ping (<c>"ping_N"</c>): <c>{"pong":N}</c> — the page pings again 5 s later (r004/VoltaBaseWebSocket.ts:156-171).</summary>
    public static string Pong(long n) => new JsonObject { ["pong"] = n }.ToJsonString();

    /// <summary>The ping number of a page's ping (<c>"ping_7"</c> ⇒ 7), or null when the text is no ping.</summary>
    public static long? PingOf(string text) =>
        text is { Length: > 5 } && text.StartsWith("ping_", StringComparison.Ordinal)
        && long.TryParse(text.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? n
            : null;

    /// <summary>One match as the page reads it (r006/VoltaSocket.ts:94-150).</summary>
    public static JsonObject Match(VoltaMatchShown match, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(match);
        var frame = new JsonObject
        {
            ["0"] = Iso(match.ShownStart),
            ["1"] = now >= match.StartsAt,
            ["2"] = match.Home,
            ["3"] = match.Away,
            ["7"] = new JsonObject { ["16"] = new JsonArray(VoltaClassicMarket.OddsLine(match.EventId)) },
            ["8"] = match.EventId,
            ["19"] = match.HomeLogo ?? "",
            ["20"] = match.AwayLogo ?? "",
            ["24"] = new JsonObject
            {
                ["0"] = match.Totals.HomeMoney,
                ["1"] = match.Totals.AwayMoney,
                ["2"] = match.Totals.HomeUsers,
                ["3"] = match.Totals.AwayUsers,
            },
        };
        if (match.Winner is { } winner)
        {
            // As the provider: the winner and the finish come together (14 of 14 matches of the capture); the page shows the result until
            // the finish + 4 s, then drops the match (r006/VoltaPopup.ts:225-228).
            frame["25"] = (int)winner;
            frame["28"] = Iso(match.FinishesAt ?? match.StartsAt);
        }

        return frame;
    }

    /// <summary>An instant as the provider writes it: ISO 8601, UTC, to the second — <c>"2026-11-18T03:12:45Z"</c>.</summary>
    public static string Iso(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>The league number the page keeps (<c>voltaLeagueId</c>, r006/VoltaSocket.ts:154).</summary>
    private const int VoltaFeedLeague = 2008;
}
