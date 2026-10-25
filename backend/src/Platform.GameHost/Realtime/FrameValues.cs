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

    public static bool TryText(JsonNode? node, out string value)
    {
        value = "";
        return node is JsonValue text && text.TryGetValue(out value!);
    }
}
