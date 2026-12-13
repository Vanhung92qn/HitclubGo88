using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.GameHost.Realtime;

/// <summary>Reading the values of a decoded frame, as the client writes them.</summary>
internal static class FrameValues
{
    public static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue number)
        {
            return false;
        }

        if (number.TryGetValue(out value))
        {
            return true;
        }

        // JSON numbers parse as doubles when written with a fraction or exponent ("2.0"): accept whole ones.
        if (number.TryGetValue<double>(out var real) && real == Math.Floor(real) && Math.Abs(real) <= 9_007_199_254_740_991)
        {
            value = (long)real;
            return true;
        }

        return false;
    }

    /// <summary>
    /// A whole number written as a number or as its digits in a string: the gen-B clients send <c>"6"</c> for a type and
    /// <c>"1007"</c>, <c>"1"</c> for a cmd, an aid and a sid (docs/cong/go88/HOP-DONG-TAI-XIU.md section 1, TRH:54-74). Digits
    /// only — no sign, no space, at most <paramref name="maxDigits"/> of them.
    /// </summary>
    public static bool TryIntegerOrDigits(JsonNode? node, out long value, int maxDigits = 18)
    {
        if (TryInteger(node, out value))
        {
            return true;
        }

        return TryText(node, out var text)
            && text.Length > 0 && text.Length <= maxDigits
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryText(JsonNode? node, out string value)
    {
        value = "";
        return node is JsonValue text && text.TryGetValue(out value!);
    }
}
