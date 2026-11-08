using System.Globalization;
using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// Turns a HITCLUB result frame (or an <c>htr</c> history entry) into the authoritative result string the round mirror
/// stores. Tài Xỉu is the three dice <c>d1 d2 d3</c> (e.g. <c>"236"</c>, like Sunwin's 305), so the dashboard sums them into
/// Tài/Xỉu. Xóc Đĩa is the four-coin plate, carried as <c>sDi:{d1,d2,d3,d4}</c>; we store those four faces verbatim and the
/// dashboard reads the colours off them. Both are display only — no money is decided here.
/// </summary>
public static class HitResultParser
{
    public static string? ResultRaw(HitGame game, JsonElement body) => game.ResultKind switch
    {
        HitResultKind.Dice3 => Dice3(body),
        HitResultKind.Coins4 => Coins4(body),
        _ => null,
    };

    private static string? Dice3(JsonElement body)
    {
        var d1 = HitFeedClient.Int(body, "d1");
        var d2 = HitFeedClient.Int(body, "d2");
        var d3 = HitFeedClient.Int(body, "d3");
        return d1 is null || d2 is null || d3 is null
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{d1}{d2}{d3}");
    }

    private static string? Coins4(JsonElement body)
    {
        // The plate is sDi:{d1,d2,d3,d4} on the result frame; a history entry may inline the same four faces.
        if (body.TryGetProperty("sDi", out var plate) && plate.ValueKind == JsonValueKind.Object)
        {
            var c1 = HitFeedClient.Int(plate, "d1");
            var c2 = HitFeedClient.Int(plate, "d2");
            var c3 = HitFeedClient.Int(plate, "d3");
            var c4 = HitFeedClient.Int(plate, "d4");
            if (c1 is not null && c2 is not null && c3 is not null && c4 is not null)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{c1}{c2}{c3}{c4}");
            }
        }

        return null;
    }
}
