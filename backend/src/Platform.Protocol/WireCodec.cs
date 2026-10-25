using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MessagePack;

namespace Platform.Protocol;

/// <summary>
/// The client's two WebSocket codecs over ONE in-memory tree (System.Text.Json.Nodes): a frame is built once, its field
/// names spelled once, then written as MessagePack (binary frames, the client's default) or JSON (text frames, with
/// ?useWSJson / ?useCardGameWSJson). Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
/// <remarks>
/// The client decodes MessagePack with @msgpack/msgpack at its default options (MessagePackUtils.ts; Decoder.ts):
/// map keys must be strings, int64 arrives as a (lossy) Number, bin becomes a Uint8Array and ext an ExtData — so this
/// writer emits only nil, booleans, integers within ±(2^53 − 1), finite doubles, strings, arrays and string-keyed maps,
/// one value per message. Decoding accepts exactly the same subset from the client — no duplicate key, no string that is
/// not valid UTF-16, nothing deeper, wider or bigger than a frame needs — and turns anything else into
/// <see cref="WireFormatException"/>, so a hostile frame closes its socket instead of reaching the handlers (review
/// rounds 1-2: a duplicate JSON key, then a lone surrogate, threw out of the endpoint).
/// </remarks>
public static class WireCodec
{
    /// <summary>The deepest frame the client sends is 3 levels (LogIn: array, payload map, a value); room to spare.</summary>
    public const int MaxDepth = 16;

    /// <summary>
    /// Values in one frame, containers included (keys not counted). The client's largest frame, LogIn, has 10. Counted
    /// BEFORE a JSON tree is built — an 8 KB frame of empty arrays (2,600 of them, 450 KB of nodes) costs nothing — and it
    /// bounds every array and map too (round 1 capped each at 64 items, which still let one frame hold thousands).
    /// </summary>
    public const int MaxNodes = 64;

    private const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly JsonDocumentOptions JsonReadOptions = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false };

    // Invalid UTF-8 throws instead of becoming U+FFFD: the JSON reader refuses it too (review round 3).
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // No naming policy anywhere: names come from the frame builders, as spelled there.
    private static readonly JsonSerializerOptions JsonWriteOptions = new() { WriteIndented = false };

    public static JsonNode? DecodeMessagePack(ReadOnlyMemory<byte> message) => DecodeMessagePack(message, MaxNodes);

    /// <summary>
    /// The same reader with another limit on a frame's values, for whoever reads what the SERVER sends — the load generator,
    /// tests: a Tài Xỉu snapshot (1005) holds some 600 values, and read with the limit of a client's frame it is no frame
    /// at all. Every other rule stays.
    /// </summary>
    public static JsonNode? DecodeMessagePack(ReadOnlyMemory<byte> message, int maxNodes)
    {
        try
        {
            var reader = new MessagePackReader(message);
            var nodes = 0;
            var node = Read(ref reader, depth: 0, ref nodes, maxNodes);
            return reader.End ? node : throw new WireFormatException("Bytes left after the MessagePack value.");
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or EndOfStreamException or OverflowException or DecoderFallbackException)
        {
            throw new WireFormatException("Malformed MessagePack frame.", ex);
        }
    }

    public static JsonNode? DecodeJson(ReadOnlyMemory<byte> message) => DecodeJson(message, MaxNodes);

    /// <summary>As <see cref="DecodeMessagePack(ReadOnlyMemory{byte}, int)"/>: a JSON frame of the server's size.</summary>
    public static JsonNode? DecodeJson(ReadOnlyMemory<byte> message, int maxNodes)
    {
        Prescan(message.Span, maxNodes);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(message.Span, documentOptions: JsonReadOptions);
        }
        catch (JsonException ex)
        {
            throw new WireFormatException("Malformed JSON frame.", ex);
        }

        CheckDecoded(root, depth: 0);
        return root;
    }

    /// <summary>
    /// One pass of the reader before any node is built: the frame's size in values, and every string and key read as
    /// UTF-16. A node tree reads strings lazily: an escaped lone surrogate (\uD800) then threw from wherever it was first
    /// read, outside every catch (review round 2).
    /// </summary>
    private static void Prescan(ReadOnlySpan<byte> json, int maxNodes)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = MaxDepth });
        var nodes = 0;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                {
                    _ = reader.GetString();
                }

                if (reader.TokenType is not (JsonTokenType.PropertyName or JsonTokenType.EndArray or JsonTokenType.EndObject))
                {
                    CountNode(ref nodes, maxNodes);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new WireFormatException("Malformed JSON frame.", ex);
        }
    }

    private static void CountNode(ref int nodes, int maxNodes)
    {
        if (++nodes > maxNodes)
        {
            throw new WireFormatException($"Frame holds more than {maxNodes} values.");
        }
    }

    /// <summary>The JSON frame against the same limits the MessagePack reader applies while reading.</summary>
    private static void CheckDecoded(JsonNode? node, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new WireFormatException("JSON frame nested too deep.");
        }

        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    CheckDecoded(item, depth + 1);
                }

                break;
            case JsonObject map:
                foreach (var (_, value) in map)
                {
                    CheckDecoded(value, depth + 1);
                }

                break;
            case JsonValue value when value.GetValueKind() == JsonValueKind.Number:
                // Integral or not, JavaScript holds it as a double: beyond 2^53 it was never a value the client meant.
                if (!value.TryGetValue<double>(out var number) || Math.Abs(number) > MaxSafeInteger)
                {
                    throw new WireFormatException("JSON number outside the JavaScript-safe range.");
                }

                break;
        }
    }

    public static byte[] EncodeMessagePack(JsonNode frame)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        var writer = new MessagePackWriter(buffer);
        Write(ref writer, frame, depth: 0);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    public static byte[] EncodeJson(JsonNode frame)
    {
        CheckIntegers(frame, depth: 0);
        return JsonSerializer.SerializeToUtf8Bytes(frame, JsonWriteOptions);
    }

    /// <summary>The JSON side of the rule MessagePack's writer applies: no integer the client cannot hold exactly.</summary>
    private static void CheckIntegers(JsonNode? node, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidOperationException("Frame nested too deep.");
        }

        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    CheckIntegers(item, depth + 1);
                }

                break;
            case JsonObject map:
                foreach (var (_, value) in map)
                {
                    CheckIntegers(value, depth + 1);
                }

                break;
            case JsonValue value when value.TryGetValue<long>(out var integer):
                CheckSafe(integer);
                break;
        }
    }

    private static JsonNode? Read(ref MessagePackReader reader, int depth, ref int nodes, int maxNodes)
    {

        CountNode(ref nodes, maxNodes);

        switch (reader.NextMessagePackType)
        {
            case MessagePackType.Nil:
                reader.ReadNil();
                return null;
            case MessagePackType.Boolean:
                return JsonValue.Create(reader.ReadBoolean());
            case MessagePackType.Integer:
            {
                // A uint64 above long.MaxValue throws OverflowException; beyond 2^53 the client never sends an integer.
                var integer = reader.ReadInt64();
                return integer is >= -MaxSafeInteger and <= MaxSafeInteger
                    ? JsonValue.Create(integer)
                    : throw new WireFormatException("MessagePack integer outside the JavaScript-safe range.");
            }

            case MessagePackType.Float:
            {
                // The JSON rule too: no number a JavaScript client could not have meant.
                var real = reader.ReadDouble();
                return double.IsFinite(real) && Math.Abs(real) <= MaxSafeInteger
                    ? JsonValue.Create(real)
                    : throw new WireFormatException("MessagePack float is not finite or beyond the JavaScript-safe range.");
            }

            case MessagePackType.String:
                return JsonValue.Create(ReadString(ref reader));
            case MessagePackType.Array:
            {
                CheckNesting(depth);
                var count = reader.ReadArrayHeader();
                var array = new JsonArray();
                for (var i = 0; i < count; i++)
                {
                    array.Add(Read(ref reader, depth + 1, ref nodes, maxNodes));
                }

                return array;
            }

            case MessagePackType.Map:
            {
                CheckNesting(depth);
                var count = reader.ReadMapHeader();
                var map = new JsonObject();
                for (var i = 0; i < count; i++)
                {
                    if (reader.NextMessagePackType != MessagePackType.String)
                    {
                        throw new WireFormatException("MessagePack map keys must be strings.");
                    }

                    var key = ReadString(ref reader);
                    if (map.ContainsKey(key))
                    {
                        throw new WireFormatException("MessagePack map repeats a key.");
                    }

                    map[key] = Read(ref reader, depth + 1, ref nodes, maxNodes);
                }

                return map;
            }

            default:
                // bin and ext: the client never sends them for a frame.
                throw new WireFormatException($"Unsupported MessagePack type {reader.NextMessagePackType}.");
        }
    }

    /// <summary>
    /// A container at <paramref name="depth"/> (the root is 0) is nesting level depth + 1: at most MaxDepth levels, as
    /// the JSON reader allows — one more got in before review round 3.
    /// </summary>
    private static void CheckNesting(int depth)
    {
        if (depth >= MaxDepth)
        {
            throw new WireFormatException("MessagePack frame nested too deep.");
        }
    }

    private static string ReadString(ref MessagePackReader reader) =>
        reader.ReadStringSequence() is { } bytes ? StrictUtf8.GetString(bytes) : throw new WireFormatException("MessagePack string is nil.");

    private static void Write(ref MessagePackWriter writer, JsonNode? node, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidOperationException("Frame nested too deep.");
        }

        switch (node)
        {
            case null:
                writer.WriteNil();
                break;
            case JsonArray array:
                writer.WriteArrayHeader(array.Count);
                foreach (var item in array)
                {
                    Write(ref writer, item, depth + 1);
                }

                break;
            case JsonObject map:
                writer.WriteMapHeader(map.Count);
                foreach (var (key, value) in map)
                {
                    writer.Write(key);
                    Write(ref writer, value, depth + 1);
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                writer.Write(text);
                break;
            case JsonValue value when value.TryGetValue<bool>(out var flag):
                writer.Write(flag);
                break;
            case JsonValue value when value.TryGetValue<long>(out var integer):
                writer.Write(CheckSafe(integer));
                break;
            case JsonValue value when value.TryGetValue<int>(out var small):
                writer.Write(small);
                break;
            case JsonValue value when value.TryGetValue<double>(out var real) && double.IsFinite(real):
                writer.Write(real);
                break;
            default:
                throw new InvalidOperationException($"No MessagePack form for {node.GetValueKind()} value '{node.ToJsonString()}'.");
        }
    }

    private static long CheckSafe(long value) =>
        value is >= -MaxSafeInteger and <= MaxSafeInteger
            ? value
            : throw new InvalidOperationException($"{value} is outside JavaScript's safe integer range.");
}

/// <summary>A frame the client could not have sent: the connection is closed (protocol error).</summary>
public sealed class WireFormatException(string message, Exception? innerException = null) : Exception(message, innerException);
