using System.Globalization;
using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// Turns a HITCLUB result frame (or an <c>htr</c> history entry) into the authoritative result string the round mirror
/// stores. Tài Xỉu is the three dice <c>d1 d2 d3</c> (e.g. <c>"236"</c>, like Sunwin's 305), so the dashboard sums them into
/// Tài/Xỉu. Xóc Đĩa's authoritative outcome is the single top-level <c>d1</c> — the number of red coins (0..4), exactly the
/// field the game's own history road (<c>htr:[{d1,sid}]</c>) draws from; <c>d2</c>/<c>d3</c> are always 0 and the per-coin
/// <c>sDi</c> is only the flip animation (cmd 14020), not the settled colours. We store that red count verbatim and the
/// dashboard reads Chẵn/Lẻ off its parity — the same shape Sunwin/789 Xóc Đĩa (306/1306) already uses. Verified live
/// 2026-11-09: sid 979991 is <c>d1:1</c> on both the 14006 result frame and its htr entry. Display only — no money here.
/// </summary>
public static class HitResultParser
{
    public static string? ResultRaw(HitGame game, JsonElement body) => game.ResultKind switch
    {
        HitResultKind.Dice3 => Dice3(body),
        HitResultKind.XocDiaReds => XocDiaReds(body),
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

    private static string? XocDiaReds(JsonElement body)
    {
        // The settled plate is the single top-level d1 (0..4 red coins) — present on both the 14006 result frame and every
        // htr history entry. (sDi:{d1..d4} is the flip animation, not the result; it is absent from history, which is why
        // reading d1 is what backfills the road.)
        var reds = HitFeedClient.Int(body, "d1");
        return reds is >= 0 and <= 4
            ? reds.Value.ToString(CultureInfo.InvariantCulture)
            : null;
    }
}
