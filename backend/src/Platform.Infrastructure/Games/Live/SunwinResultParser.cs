using System.Globalization;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Parses the upstream result string into the convenience JSON the mirror stores (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3;
/// faithful to the old tool's parseResultRaw, gateway.js). Pure: the authoritative value is always <c>result_raw</c>; this is
/// a readable shadow for the admin view and reconciliation. Tài Xỉu: "345" → three dice and their sum. Xóc Đĩa: "3" → the
/// red-coin count.
/// </summary>
public static class SunwinResultParser
{
    public const int TaiXiu = 305;
    public const int XocDia = 306;

    /// <summary>The parsed JSON for a game's result string, or null when the string does not fit the game's shape.</summary>
    public static string? ToJson(int gameId, string? resultRaw)
    {
        if (string.IsNullOrWhiteSpace(resultRaw))
        {
            return null;
        }

        var raw = resultRaw.Trim();
        return gameId switch
        {
            TaiXiu => TaiXiuJson(raw),
            XocDia => XocDiaJson(raw),
            _ => null,
        };
    }

    private static string? TaiXiuJson(string raw)
    {
        // Three dice, each 1..6: "345" → [3,4,5], sum 12.
        if (raw.Length != 3)
        {
            return null;
        }

        Span<int> dice = stackalloc int[3];
        for (var i = 0; i < 3; i++)
        {
            if (raw[i] is < '1' or > '6')
            {
                return null;
            }

            dice[i] = raw[i] - '0';
        }

        var sum = dice[0] + dice[1] + dice[2];
        // Tài is 11..17, Xỉu is 4..10 (triples are the house's on the upstream; left to Pha C to price).
        return string.Create(CultureInfo.InvariantCulture,
            $"{{\"dice\":[{dice[0]},{dice[1]},{dice[2]}],\"sum\":{sum}}}");
    }

    private static string? XocDiaJson(string raw)
    {
        // The red-coin count, 0..4.
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var reds) || reds is < 0 or > 4)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{{\"reds\":{reds}}}");
    }
}
