using System.Globalization;
using System.Text.Json;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// Turns a HITCLUB result frame (or an <c>htr</c> history entry) into the authoritative result string the round mirror
/// stores. Tài Xỉu is the three dice <c>d1 d2 d3</c> (e.g. <c>"236"</c>, like Sunwin's 305), so the dashboard sums them into
/// Tài/Xỉu. Xóc Đĩa's authoritative outcome is the single top-level <c>d1</c>, exactly the field the game's own history road
/// (<c>htr:[{d1,sid}]</c>) draws from; <c>d2</c>/<c>d3</c> are always 0 and the per-coin <c>sDi</c> is only the flip animation
/// (cmd 14020), not the settled colours. That <c>d1</c> is the number of WHITE coins (0..4): measurement 1 of
/// docs/cong/THIET-KE-LIVE-DOI-B.md §7 (2026-12-14) counted the coins on the dealer table's video for five rounds (sids 1022334,
/// 1022336-1022338, 1022340) and found red = 4 − <c>d1</c> on every one, <c>d1</c> 2 showing two of each (1022330, 1022333). We store
/// the RED count, 4 − <c>d1</c>, as Sunwin/789 Xóc Đĩa (306/1306) store theirs and the gen-B rules read it (2306); the dashboard reads
/// Chẵn/Lẻ off its parity, which 4 − <c>d1</c> keeps. Verified live 2026-11-09: sid 979991 is <c>d1:1</c> on both the 14006 result
/// frame and its htr entry. The table's money is the rules' (2306), on this string.
/// </summary>
public static class HitResultParser
{
    /// <summary>The coins on a Xóc Đĩa plate.</summary>
    private const int MostCoins = 4;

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
        // The settled plate is the single top-level d1 (0..4 WHITE coins: measurement 1) — present on both the 14006 result frame
        // and every htr history entry. (sDi:{d1..d4} is the flip animation, not the result; it is absent from history, which is why
        // reading d1 is what backfills the road.) Stored as the red count.
        var whites = HitFeedClient.Int(body, "d1");
        return whites is >= 0 and <= MostCoins
            ? (MostCoins - whites.Value).ToString(CultureInfo.InvariantCulture)
            : null;
    }
}
