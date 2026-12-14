using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using MessagePack;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.LoadGen;

/// <summary>What a socket's observer is handed for each frame the server sends it (<see cref="SimmsSocket.Observe"/>).</summary>
internal delegate void FrameObserver(in ServerFrame frame);

/// <summary>
/// What a run looks at in a frame the server sends a logged-in socket — an extension response, <c>[5, {cmd, …}]</c>
/// (Define.ts:1139-1144): its <c>cmd</c>; the round a 1002 or a 1005 names (<c>sid</c>) and where a 1005 finds it
/// (<c>gS</c>, <c>rmT</c>, <c>tFB</c>); the words of an error (<c>mgs</c> of cmd 1); the gold of the balances a cmd 310
/// or 100 carries (<c>As.gold</c>). Nothing else of a frame is read.
/// </summary>
/// <remarks>
/// <para><see cref="TryRead(ReadOnlyMemory{byte}, bool, out ServerFrame)"/> reads those few values off the bytes, in
/// either codec, without building the frame's tree. At 10,000 sockets watching Tài Xỉu the narrator's totals (1008) alone
/// are 10,000 frames a second: each decoded into a node tree cost the run 33 GB of garbage in 30 minutes, and its
/// collector's pauses — 11.6 s — landed in the very latencies it measured (V16, 2026-10-09). The idea is
/// <see cref="Heartbeat"/>'s, for the pings.</para>
/// <para>It is a shortcut, never a second judge of what a frame is: it reads a frame only when the strict decoder
/// (<see cref="WireCodec"/>) would accept the same bytes — every value it skips is checked by the decoder's own rules — and
/// then says exactly what <see cref="TryRead(JsonNode?, out ServerFrame)"/> says of the decoded tree. Anything it does not
/// recognise — another shape, a key it reads holding another kind of value, an escaped JSON key, a map of more than
/// <see cref="MaxKeys"/> keys — it leaves, and the caller decodes the frame in full.</para>
/// </remarks>
/// <param name="Cmd">The payload's <c>cmd</c>.</param>
/// <param name="Sid"><c>sid</c>, when the payload has one that is a whole number.</param>
/// <param name="Phase"><c>gS</c> of a snapshot (<see cref="TaiXiuPhase"/>).</param>
/// <param name="RemainingMilliseconds"><c>rmT</c> of a snapshot.</param>
/// <param name="BettingMilliseconds"><c>tFB</c> of a snapshot.</param>
/// <param name="Message"><c>mgs</c> of an error (cmd 1) only: a chat line's own <c>mgs</c> is nobody's to read here.</param>
/// <param name="Gold"><c>As.gold</c>, when the payload carries balances with a gold that is a whole number.</param>
internal readonly record struct ServerFrame(
    long Cmd, long? Sid, long? Phase, long? RemainingMilliseconds, long? BettingMilliseconds, string? Message, long? Gold = null)
{
    /// <summary>The type of an extension response (Define.ts:1139-1144).</summary>
    public const long ExtensionResponse = 5;

    /// <summary>Keys of one map the shortcut tells apart (to refuse a repeated one, as the decoder does); more: left to the decoder.</summary>
    public const int MaxKeys = 32;

    private const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly JsonReaderOptions JsonOptions = new() { MaxDepth = WireCodec.MaxDepth };

    /// <summary>The same of a frame decoded in full: what the shortcut must say whenever it reads a frame.</summary>
    public static bool TryRead(JsonNode? decoded, out ServerFrame frame)
    {
        frame = default;
        if (decoded is not JsonArray { Count: 2 } array || Integer(array[0]) != ExtensionResponse || array[1] is not JsonObject payload
            || Integer(payload["cmd"]) is not { } cmd)
        {
            return false;
        }

        var message = cmd == TaiXiuClassicWire.Error && payload["mgs"] is JsonValue text && text.TryGetValue<string>(out var said) ? said : null;
        var gold = payload["As"] is JsonObject balances ? Integer(balances["gold"]) : null;
        frame = new ServerFrame(cmd, Integer(payload["sid"]), Integer(payload["gS"]), Integer(payload["rmT"]), Integer(payload["tFB"]), message, gold);
        return true;
    }

    /// <summary>
    /// True when <paramref name="message"/> is an extension response this shortcut reads; false for anything else, which
    /// the caller then decodes as any frame.
    /// </summary>
    public static bool TryRead(ReadOnlyMemory<byte> message, bool binary, out ServerFrame frame) =>
        binary ? TryReadMessagePack(message, out frame) : TryReadJson(message.Span, out frame);

    private static long? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var integer) ? integer : null;

    // ---------------------------------------------------------------------------------------------------------------------
    // MessagePack
    // ---------------------------------------------------------------------------------------------------------------------

    private static bool TryReadMessagePack(ReadOnlyMemory<byte> message, out ServerFrame frame)
    {
        frame = default;
        var bytes = message.Span;
        var reader = new MessagePackReader(message);
        try
        {
            if (reader.NextMessagePackType != MessagePackType.Array || reader.ReadArrayHeader() != 2
                || !Integer(ref reader, out var type) || type != ExtensionResponse
                || reader.NextMessagePackType != MessagePackType.Map)
            {
                return false;
            }

            var count = reader.ReadMapHeader();
            if (count > MaxKeys)
            {
                return false;
            }

            Span<int> starts = stackalloc int[MaxKeys];
            Span<int> lengths = stackalloc int[MaxKeys];
            long? cmd = null, sid = null, phase = null, remaining = null, betting = null, gold = null;
            var saidAt = 0;
            var saidLength = 0;
            var hasSaid = false;
            for (var index = 0; index < count; index++)
            {
                if (!Key(ref reader, bytes, starts, lengths, index))
                {
                    return false;
                }

                // A key this reader reads holds what it expects, or the frame is the decoder's.
                if (Named(bytes.Slice(starts[index], lengths[index]), out var which))
                {
                    if (which == Field.Message)
                    {
                        if (!Text(ref reader, out saidAt, out saidLength))
                        {
                            return false;
                        }

                        hasSaid = true;
                        continue;
                    }

                    if (which == Field.Balances)
                    {
                        if (!Balances(ref reader, bytes, out gold))
                        {
                            return false;
                        }

                        continue;
                    }

                    if (!Integer(ref reader, out var value))
                    {
                        return false;
                    }

                    Keep(which, value, ref cmd, ref sid, ref phase, ref remaining, ref betting);
                }
                else if (!Skip(ref reader, bytes, depth: 2))
                {
                    return false;
                }
            }

            if (!reader.End || cmd is not { } command)
            {
                return false;
            }

            var said = command == TaiXiuClassicWire.Error && hasSaid ? Encoding.UTF8.GetString(bytes.Slice(saidAt, saidLength)) : null;
            frame = new ServerFrame(command, sid, phase, remaining, betting, said, gold);
            return true;
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or EndOfStreamException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// <c>As</c>, the balances a cmd 310 or 100 carries: a map, held to the rules of any map this reader passes over
    /// (<see cref="Skip(ref MessagePackReader, ReadOnlySpan{byte}, int)"/>), and the <c>gold</c> in it when it has one.
    /// False for anything else under that key, and for a gold that is no whole number: the frame is the decoder's.
    /// </summary>
    private static bool Balances(ref MessagePackReader reader, ReadOnlySpan<byte> bytes, out long? gold)
    {
        gold = null;
        if (reader.NextMessagePackType != MessagePackType.Map)
        {
            return false;
        }

        var count = reader.ReadMapHeader();
        if (count > MaxKeys)
        {
            return false;
        }

        Span<int> starts = stackalloc int[MaxKeys];
        Span<int> lengths = stackalloc int[MaxKeys];
        for (var index = 0; index < count; index++)
        {
            if (!Key(ref reader, bytes, starts, lengths, index))
            {
                return false;
            }

            if (bytes.Slice(starts[index], lengths[index]).SequenceEqual("gold"u8))
            {
                if (!Integer(ref reader, out var value))
                {
                    return false;
                }

                gold = value;
            }
            else if (!Skip(ref reader, bytes, depth: 3))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A map's next key: a string of valid UTF-8, none of the map's earlier ones. Where it lies in the frame is kept at
    /// <paramref name="index"/>.
    /// </summary>
    private static bool Key(ref MessagePackReader reader, ReadOnlySpan<byte> bytes, scoped Span<int> starts, scoped Span<int> lengths, int index)
    {
        if (!Text(ref reader, out starts[index], out lengths[index]))
        {
            return false;
        }

        var key = bytes.Slice(starts[index], lengths[index]);
        for (var earlier = 0; earlier < index; earlier++)
        {
            if (bytes.Slice(starts[earlier], lengths[earlier]).SequenceEqual(key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A string as the strict decoder accepts one — str (never bin), valid UTF-8 — and where its bytes lie in the frame.</summary>
    private static bool Text(ref MessagePackReader reader, out int start, out int length)
    {
        start = 0;
        length = 0;
        if (reader.NextMessagePackType != MessagePackType.String || !reader.TryReadStringSpan(out var text) || !Utf8.IsValid(text))
        {
            return false;
        }

        length = text.Length;
        start = (int)reader.Consumed - length;
        return true;
    }

    /// <summary>An integer within the JavaScript-safe range, as the strict decoder accepts one.</summary>
    private static bool Integer(ref MessagePackReader reader, out long value)
    {
        value = 0;
        if (reader.NextMessagePackType != MessagePackType.Integer)
        {
            return false;
        }

        value = reader.ReadInt64();
        return value is >= -MaxSafeInteger and <= MaxSafeInteger;
    }

    /// <summary>
    /// Passes over one value, holding it to the strict decoder's rules (WireCodec.Read): nil, booleans, integers and finite
    /// floats within the JavaScript-safe range, strings of valid UTF-8, arrays, maps of distinct string keys, no deeper
    /// than the decoder goes. False for anything the decoder would refuse — and for a map too wide for this reader.
    /// </summary>
    private static bool Skip(ref MessagePackReader reader, ReadOnlySpan<byte> bytes, int depth)
    {
        switch (reader.NextMessagePackType)
        {
            case MessagePackType.Nil:
                reader.ReadNil();
                return true;
            case MessagePackType.Boolean:
                reader.ReadBoolean();
                return true;
            case MessagePackType.Integer:
                return Integer(ref reader, out _);
            case MessagePackType.Float:
                var real = reader.ReadDouble();
                return double.IsFinite(real) && Math.Abs(real) <= MaxSafeInteger;
            case MessagePackType.String:
                return Text(ref reader, out _, out _);
            case MessagePackType.Array:
                if (depth >= WireCodec.MaxDepth)
                {
                    return false;
                }

                for (var items = reader.ReadArrayHeader(); items > 0; items--)
                {
                    if (!Skip(ref reader, bytes, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            case MessagePackType.Map:
                if (depth >= WireCodec.MaxDepth)
                {
                    return false;
                }

                var count = reader.ReadMapHeader();
                if (count > MaxKeys)
                {
                    return false;
                }

                Span<int> starts = stackalloc int[MaxKeys];
                Span<int> lengths = stackalloc int[MaxKeys];
                for (var index = 0; index < count; index++)
                {
                    if (!Key(ref reader, bytes, starts, lengths, index) || !Skip(ref reader, bytes, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            default:
                // bin and ext: the decoder refuses them.
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // JSON
    // ---------------------------------------------------------------------------------------------------------------------

    private static bool TryReadJson(ReadOnlySpan<byte> json, out ServerFrame frame)
    {
        frame = default;
        var reader = new Utf8JsonReader(json, JsonOptions);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray
                || !Integer(ref reader, out var type) || type != ExtensionResponse
                || !reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            Span<int> starts = stackalloc int[MaxKeys];
            Span<int> lengths = stackalloc int[MaxKeys];
            long? cmd = null, sid = null, phase = null, remaining = null, betting = null, gold = null;
            string? said = null;
            var hasSaid = false;
            var keepsSaid = default(Utf8JsonReader);
            for (var index = 0; ; index++)
            {
                if (!reader.Read())
                {
                    return false;
                }

                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (!Key(ref reader, json, starts, lengths, index))
                {
                    return false;
                }

                if (Named(json.Slice(starts[index], lengths[index]), out var which))
                {
                    if (which == Field.Message)
                    {
                        if (!reader.Read() || reader.TokenType != JsonTokenType.String || !Text(ref reader))
                        {
                            return false;
                        }

                        // Read as a string only if the frame turns out to be an error: its cmd may come after.
                        keepsSaid = reader;
                        hasSaid = true;
                        continue;
                    }

                    if (which == Field.Balances)
                    {
                        if (!Balances(ref reader, json, out gold))
                        {
                            return false;
                        }

                        continue;
                    }

                    if (!Integer(ref reader, out var value))
                    {
                        return false;
                    }

                    Keep(which, value, ref cmd, ref sid, ref phase, ref remaining, ref betting);
                }
                else if (!reader.Read() || !Skip(ref reader, json))
                {
                    return false;
                }
            }

            // The array ends with its payload, and nothing but white space follows it.
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray || reader.Read() || cmd is not { } command)
            {
                return false;
            }

            if (command == TaiXiuClassicWire.Error && hasSaid)
            {
                said = keepsSaid.GetString();
            }

            frame = new ServerFrame(command, sid, phase, remaining, betting, said, gold);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// <c>As</c>, as <see cref="Balances(ref MessagePackReader, ReadOnlySpan{byte}, out long?)"/> reads it: an object, held
    /// to the rules of any object this reader passes over, and the <c>gold</c> in it when it has one.
    /// </summary>
    private static bool Balances(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, out long? gold)
    {
        gold = null;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        Span<int> starts = stackalloc int[MaxKeys];
        Span<int> lengths = stackalloc int[MaxKeys];
        for (var index = 0; ; index++)
        {
            if (!reader.Read())
            {
                return false;
            }

            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return true;
            }

            if (!Key(ref reader, json, starts, lengths, index))
            {
                return false;
            }

            if (json.Slice(starts[index], lengths[index]).SequenceEqual("gold"u8))
            {
                if (!Integer(ref reader, out var value))
                {
                    return false;
                }

                gold = value;
            }
            else if (!reader.Read() || !Skip(ref reader, json))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// An object's next key: written without an escape (the server's keys are plain ASCII; an escaped one is the decoder's
    /// to compare), valid UTF-8, none of the object's earlier ones. Where it lies in the frame is kept at <c>index</c>.
    /// </summary>
    private static bool Key(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, scoped Span<int> starts, scoped Span<int> lengths, int index)
    {
        if (reader.TokenType != JsonTokenType.PropertyName || index >= MaxKeys || reader.ValueIsEscaped || !Utf8.IsValid(reader.ValueSpan))
        {
            return false;
        }

        // The token starts at its opening quote; unescaped, its bytes are the key's own.
        starts[index] = (int)reader.TokenStartIndex + 1;
        lengths[index] = reader.ValueSpan.Length;
        var key = json.Slice(starts[index], lengths[index]);
        for (var earlier = 0; earlier < index; earlier++)
        {
            if (json.Slice(starts[earlier], lengths[earlier]).SequenceEqual(key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The string the reader stands on reads as UTF-16, as the strict decoder makes sure of every string: valid UTF-8, and
    /// — escaped — no lone surrogate (only reading it tells; the server escapes whatever is not ASCII, so its Vietnamese
    /// error texts pay for a string here, and nothing else does).
    /// </summary>
    private static bool Text(ref Utf8JsonReader reader) =>
        reader.ValueIsEscaped ? reader.GetString() is not null : Utf8.IsValid(reader.ValueSpan);

    /// <summary>The next token: a number written as an integer within the JavaScript-safe range (TryGetInt64 refuses "1.0").</summary>
    private static bool Integer(ref Utf8JsonReader reader, out long value)
    {
        value = 0;
        return reader.Read() && reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out value)
            && value is >= -MaxSafeInteger and <= MaxSafeInteger;
    }

    /// <summary>
    /// Passes over the value the reader stands on, holding it to the strict decoder's rules (WireCodec.Prescan and
    /// CheckDecoded): strings that read as UTF-16, numbers within the JavaScript-safe range, objects of distinct keys. The
    /// reader itself refuses what is deeper than the decoder goes.
    /// </summary>
    private static bool Skip(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return Text(ref reader);
            case JsonTokenType.Number:
                return reader.TryGetDouble(out var number) && Math.Abs(number) <= MaxSafeInteger;
            case JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null:
                return true;
            case JsonTokenType.StartArray:
                while (true)
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.EndArray)
                    {
                        return true;
                    }

                    if (!Skip(ref reader, json))
                    {
                        return false;
                    }
                }

            case JsonTokenType.StartObject:
                Span<int> starts = stackalloc int[MaxKeys];
                Span<int> lengths = stackalloc int[MaxKeys];
                for (var index = 0; ; index++)
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.EndObject)
                    {
                        return true;
                    }

                    if (!Key(ref reader, json, starts, lengths, index) || !reader.Read() || !Skip(ref reader, json))
                    {
                        return false;
                    }
                }

            default:
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------

    private enum Field
    {
        Cmd,
        Sid,
        Phase,
        Remaining,
        Betting,
        Message,
        Balances,
    }

    /// <summary>The payload's keys this reader reads, as the client spells them (TaiXiuMessageHandler.ts:59-85).</summary>
    private static bool Named(ReadOnlySpan<byte> key, out Field field)
    {
        field = default;
        if (key.SequenceEqual("cmd"u8))
        {
            field = Field.Cmd;
        }
        else if (key.SequenceEqual("sid"u8))
        {
            field = Field.Sid;
        }
        else if (key.SequenceEqual("gS"u8))
        {
            field = Field.Phase;
        }
        else if (key.SequenceEqual("rmT"u8))
        {
            field = Field.Remaining;
        }
        else if (key.SequenceEqual("tFB"u8))
        {
            field = Field.Betting;
        }
        else if (key.SequenceEqual("mgs"u8))
        {
            field = Field.Message;
        }
        else if (key.SequenceEqual("As"u8))
        {
            field = Field.Balances;
        }
        else
        {
            return false;
        }

        return true;
    }

    private static void Keep(Field field, long value, ref long? cmd, ref long? sid, ref long? phase, ref long? remaining, ref long? betting)
    {
        switch (field)
        {
            case Field.Cmd:
                cmd = value;
                break;
            case Field.Sid:
                sid = value;
                break;
            case Field.Phase:
                phase = value;
                break;
            case Field.Remaining:
                remaining = value;
                break;
            case Field.Betting:
                betting = value;
                break;
        }
    }
}
