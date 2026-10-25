using System.Buffers;
using System.Buffers.Text;
using System.Text.Json;
using MessagePack;

namespace Platform.Protocol;

/// <summary>
/// The heartbeat, both ways, without a node tree: a socket at rest sends nothing but its ping every 5 s, so at 20,000
/// sockets these two frames are nearly all the traffic — and through <see cref="WireCodec"/> each round cost ~1.5 KB of
/// garbage, which set how often the game host stopped for a collection (docs/THIET-KE-P4.md §12.2).
/// </summary>
/// <remarks>
/// <para>The client's ping is <c>[7, "Simms", n, 0]</c> on both of its sockets (Define.ts:1147-1153, MGNH:103-114); the
/// pong <c>[6, n]</c> (Define.ts:1139-1144). <see cref="TryReadPing"/> recognizes that exact shape only, and nothing the
/// strict decoder would refuse or read otherwise: anything else — another zone, another length, a float, a number beyond
/// the JavaScript-safe range, a byte after the frame — answers false, and the caller decodes it as any frame. So the
/// reader is a shortcut, never a second judge of what a frame is.</para>
/// <para>The writers produce the same bytes <see cref="WireCodec"/> produces for the same frame (pinned by tests), in one
/// array of the frame's size.</para>
/// </remarks>
public static class Heartbeat
{
    /// <summary>Request type of the ping (Define.ts:1147-1153).</summary>
    public const long PingType = 7;

    /// <summary>Response type of the pong (Define.ts:1139-1144).</summary>
    public const long PongType = 6;

    private const long MaxSafeInteger = 9_007_199_254_740_991;

    // Every frame here is a few bytes; the buffer only keeps its capacity between calls on the same thread.
    [ThreadStatic]
    private static ArrayBufferWriter<byte>? t_buffer;

    /// <summary>The zone the client's ping names, on both sockets.</summary>
    private static ReadOnlySpan<byte> Zone => "Simms"u8;

    /// <summary>
    /// True when <paramref name="message"/> is the client's ping, exactly as it sends it; false for anything else, which
    /// the caller then decodes as any frame (<see cref="WireCodec"/>).
    /// </summary>
    public static bool TryReadPing(ReadOnlyMemory<byte> message, bool binary, out long id) =>
        binary ? TryReadPingMessagePack(message, out id) : TryReadPingJson(message.Span, out id);

    /// <summary><c>[6, id]</c>, as <see cref="WireCodec"/> encodes it.</summary>
    public static byte[] Pong(long id, bool binary) => binary ? PongMessagePack(id) : PongJson(id);

    /// <summary><c>[7, "Simms", id, 0]</c>, as <see cref="WireCodec"/> encodes it: the client's ping, for the tools that act as one.</summary>
    public static byte[] Ping(long id, bool binary)
    {
        CheckSafe(id);
        if (!binary)
        {
            Span<byte> text = stackalloc byte[48];
            var length = Append(text, "[7,\"Simms\","u8);
            length += Format(text[length..], id);
            length += Append(text[length..], ",0]"u8);
            return text[..length].ToArray();
        }

        var buffer = Buffer();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(4);
        writer.Write(PingType);
        writer.WriteString(Zone);
        writer.Write(id);
        writer.Write(0L);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>True when <paramref name="message"/> is a pong, <c>[6, id]</c>; false for anything else.</summary>
    public static bool TryReadPong(ReadOnlyMemory<byte> message, bool binary, out long id)
    {
        id = 0;
        if (!binary)
        {
            var reader = new Utf8JsonReader(message.Span);
            try
            {
                return reader.Read() && reader.TokenType == JsonTokenType.StartArray
                    && ReadJsonInteger(ref reader, out var type) && type == PongType
                    && ReadJsonInteger(ref reader, out id)
                    && reader.Read() && reader.TokenType == JsonTokenType.EndArray
                    && !reader.Read();
            }
            catch (JsonException)
            {
                return false;
            }
        }

        var msgpack = new MessagePackReader(message);
        try
        {
            return msgpack.NextMessagePackType == MessagePackType.Array && msgpack.ReadArrayHeader() == 2
                && ReadMessagePackInteger(ref msgpack, out var type) && type == PongType
                && ReadMessagePackInteger(ref msgpack, out id)
                && msgpack.End;
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or EndOfStreamException or OverflowException)
        {
            return false;
        }
    }

    private static bool TryReadPingMessagePack(ReadOnlyMemory<byte> message, out long id)
    {
        id = 0;
        var reader = new MessagePackReader(message);
        try
        {
            return reader.NextMessagePackType == MessagePackType.Array && reader.ReadArrayHeader() == 4
                && ReadMessagePackInteger(ref reader, out var type) && type == PingType
                && reader.NextMessagePackType == MessagePackType.String && reader.TryReadStringSpan(out var zone) && zone.SequenceEqual(Zone)
                && ReadMessagePackInteger(ref reader, out id)
                && ReadMessagePackInteger(ref reader, out var last) && last == 0
                && reader.End;
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or EndOfStreamException or OverflowException)
        {
            return false;
        }
    }

    private static bool TryReadPingJson(ReadOnlySpan<byte> message, out long id)
    {
        id = 0;
        var reader = new Utf8JsonReader(message);
        try
        {
            return reader.Read() && reader.TokenType == JsonTokenType.StartArray
                && ReadJsonInteger(ref reader, out var type) && type == PingType
                && reader.Read() && reader.TokenType == JsonTokenType.String && reader.ValueSpan.SequenceEqual(Zone)
                && ReadJsonInteger(ref reader, out id)
                && ReadJsonInteger(ref reader, out var last) && last == 0
                && reader.Read() && reader.TokenType == JsonTokenType.EndArray
                && !reader.Read();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>An integer within the JavaScript-safe range, as the strict decoder accepts one.</summary>
    private static bool ReadMessagePackInteger(ref MessagePackReader reader, out long value)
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
    /// A number token written as an integer within the JavaScript-safe range: TryGetInt64 refuses a fraction or an
    /// exponent, even "1.0".
    /// </summary>
    private static bool ReadJsonInteger(ref Utf8JsonReader reader, out long value)
    {
        value = 0;
        return reader.Read() && reader.TokenType == JsonTokenType.Number
            && reader.TryGetInt64(out value)
            && value is >= -MaxSafeInteger and <= MaxSafeInteger;
    }

    private static byte[] PongMessagePack(long id)
    {
        CheckSafe(id);
        var buffer = Buffer();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(2);
        writer.Write(PongType);
        writer.Write(id);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static byte[] PongJson(long id)
    {
        CheckSafe(id);
        Span<byte> text = stackalloc byte[32];
        var length = Append(text, "[6,"u8);
        length += Format(text[length..], id);
        length += Append(text[length..], "]"u8);
        return text[..length].ToArray();
    }

    private static ArrayBufferWriter<byte> Buffer()
    {
        var buffer = t_buffer ??= new ArrayBufferWriter<byte>(64);
        buffer.ResetWrittenCount();
        return buffer;
    }

    private static int Append(Span<byte> destination, ReadOnlySpan<byte> text)
    {
        text.CopyTo(destination);
        return text.Length;
    }

    private static int Format(Span<byte> destination, long value) =>
        Utf8Formatter.TryFormat(value, destination, out var written) ? written : throw new InvalidOperationException("No room for a number.");

    private static void CheckSafe(long id)
    {
        if (id is < -MaxSafeInteger or > MaxSafeInteger)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "The client cannot hold this integer exactly.");
        }
    }
}
