using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a golden frame asserts, in both codecs (docs/THIET-KE-P6.md V3): the JSON text character for character, the
/// MessagePack bytes one by one — the expected bytes are written out from the MessagePack specification, never produced by
/// the encoder under test — and each codec's strict reader makes the same frame of its own bytes.
/// </summary>
internal static class FrameAssert
{
    /// <summary>The strict readers with the limit of a frame the SERVER sends: a table snapshot holds some 60 values.</summary>
    private const int ServerFrameValues = 4096;

    public static void Golden(string json, string messagePackHex, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(messagePackHex, Hex(frame));
        Assert.Equal(json, Json(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), ServerFrameValues)!));
        Assert.Equal(json, Json(WireCodec.DecodeJson(WireCodec.EncodeJson(frame), ServerFrameValues)!));
    }

    public static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    public static string Hex(JsonNode frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));

    /// <summary>Every key of every object of a frame, as "outer.inner": for a test that says a key is NOT there.</summary>
    public static IReadOnlyList<string> Keys(JsonNode? node, string prefix = "")
    {
        var keys = new List<string>();
        switch (node)
        {
            case JsonObject map:
                foreach (var (key, value) in map)
                {
                    keys.Add(prefix + key);
                    keys.AddRange(Keys(value, prefix + key + "."));
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    keys.AddRange(Keys(item, prefix));
                }

                break;
        }

        return keys;
    }
}
