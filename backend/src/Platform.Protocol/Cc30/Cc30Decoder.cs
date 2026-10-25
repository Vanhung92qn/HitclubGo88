using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>What one WebSocket message from the client amounts to (<see cref="Cc30Decoder"/>).</summary>
public abstract record Cc30Input;

/// <summary>
/// An engine.io ping, <c>2</c> (GN:2660-2667): answer with <see cref="EngineIo.Pong"/> of the same data within the
/// <c>pingTimeout</c> of the open packet, or the client closes (GN:2650-2658, 2641-2649).
/// </summary>
public sealed record Cc30Ping(string Data) : Cc30Input;

/// <summary>A binary packet's header or one of its attachments was read; more attachments are due.</summary>
public sealed record Cc30AwaitingAttachments(int Received, int Expected) : Cc30Input;

/// <summary>A message the client could not have sent: the connection is closed.</summary>
public sealed record Cc30Rejected(Cc30Rejection Reason) : Cc30Input;

public enum Cc30Rejection
{
    /// <summary>Nothing was rejected.</summary>
    None = 0,

    /// <summary>A text message longer than the decoder's limit.</summary>
    TextTooLong,

    /// <summary>A text message that is not valid UTF-8.</summary>
    InvalidUtf8,

    /// <summary>
    /// An engine.io packet the client never sends on a WebSocket: only ping (<c>2</c>) and message (<c>4</c>) — no
    /// upgrade or noop (it never polls: transports are ["websocket"], GN:1224, 1244), no close (a WebSocket transport closes
    /// the socket instead, GN:3354-3356), no base64 binary (GN:3364) — and binary only as a message.
    /// </summary>
    UnexpectedEnginePacket,

    /// <summary>A socket.io type outside 0..6 (GN:1761).</summary>
    UnknownPacketType,

    /// <summary>An attachment count, namespace or id the client's encoder would not have written (GN:1705-1722).</summary>
    MalformedHeader,

    /// <summary>A binary packet announcing more attachments than the decoder allows.</summary>
    TooManyAttachments,

    /// <summary>The packet's JSON fails the strict reader (<see cref="WireCodec.DecodeJson(ReadOnlyMemory{byte}, int)"/>) or is not an array (GN:1793).</summary>
    MalformedJson,

    /// <summary>A binary packet whose placeholders are not exactly one for each attachment, numbered 0..n−1.</summary>
    PlaceholderMismatch,

    /// <summary>A socket.io text while a binary packet still waits for its attachments.</summary>
    AttachmentExpected,

    /// <summary>A binary message with no binary packet waiting for it (the client's own decoder throws, GN:1800).</summary>
    UnexpectedBinary,

    /// <summary>An attachment longer than the decoder's limit.</summary>
    AttachmentTooLarge,

    /// <summary>A packet that is not the client's <c>q52</c> request (<see cref="Cc30Envelope.TryReadRequest"/>).</summary>
    NotARequest,

    /// <summary>A <c>q52</c> whose attachment does not decode to <c>{id, da:{ev, da, v}}</c>.</summary>
    MalformedRequest,
}

/// <summary>
/// Reads one client connection's WebSocket messages, in order, into engine.io pings and complete socket.io packets —
/// a binary packet's text header and its attachments put back together. Pure and per connection: no I/O, no clock.
/// Everything that does not follow the grammar the client writes is a <see cref="Cc30Rejected"/>, never an exception.
/// GN = Client/assets/_restored_scripts/_chunks_common/game-network.ts; contract: docs/HOP-DONG-SICBO.md §3.
/// </summary>
/// <remarks>
/// What the client sends on its WebSocket: <c>2</c> (ping, GN:2660-2667); <c>40/p-…?token=…&amp;sv=v5,</c> (a channel's
/// CONNECT, GN:1539-1542, 4514, 4681-4690); <c>451-&lt;id&gt;["q52",{"p":1,"n":0}]</c> followed by the attachment as a
/// binary message <c>04 …</c> (every request, GN:1449-1503, 1618-1627, 1736-1750, 3436-3445); <c>41/p-…,</c> (leaving a
/// channel, GN:4780-4784). After a rejection the caller closes the socket; the decoder drops what it was holding.
/// </remarks>
public sealed class Cc30Decoder
{
    /// <summary>A channel CONNECT carries the token in its query; every other client text is a few dozen bytes.</summary>
    public const int DefaultMaxTextBytes = 4096;

    /// <summary>The client's only binary packet, <c>q52</c>, carries one attachment (GN:1489).</summary>
    public const int DefaultMaxAttachments = 1;

    /// <summary>A <c>q52</c> request: a full bet on all 52 gates is some 2 KB.</summary>
    public const int DefaultMaxAttachmentBytes = 16 * 1024;

    /// <summary>The client's socket.io JSON is an event name and a placeholder, or an empty ack array.</summary>
    private const int MaxPacketValues = WireCodec.MaxNodes;

    private const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly int _maxTextBytes;
    private readonly int _maxAttachments;
    private readonly int _maxAttachmentBytes;

    private SocketIoPacket? _pending;
    private List<ReadOnlyMemory<byte>>? _received;
    private int _expected;

    public Cc30Decoder(
        int maxTextBytes = DefaultMaxTextBytes,
        int maxAttachments = DefaultMaxAttachments,
        int maxAttachmentBytes = DefaultMaxAttachmentBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTextBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAttachments);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttachmentBytes);
        _maxTextBytes = maxTextBytes;
        _maxAttachments = maxAttachments;
        _maxAttachmentBytes = maxAttachmentBytes;
    }

    /// <summary>One text WebSocket message, as UTF-8 bytes.</summary>
    public Cc30Input ReadText(ReadOnlyMemory<byte> utf8)
    {
        if (utf8.Length > _maxTextBytes)
        {
            return Reject(Cc30Rejection.TextTooLong);
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(utf8.Span);
        }
        catch (DecoderFallbackException)
        {
            return Reject(Cc30Rejection.InvalidUtf8);
        }

        // engine.io: the first character is the packet type (GN:3510-3516).
        var engineType = text.Length > 0 && char.IsAsciiDigit(text[0]) ? (EngineIoPacketType)(text[0] - '0') : (EngineIoPacketType)(-1);
        switch (engineType)
        {
            case EngineIoPacketType.Ping:
                // Handled at the engine.io level, apart from socket.io packets (GN:2610-2628): even mid-packet.
                return new Cc30Ping(text[1..]);
            case EngineIoPacketType.Message:
                return _pending is null ? ReadPacket(text, utf8) : Reject(Cc30Rejection.AttachmentExpected);
            default:
                return Reject(Cc30Rejection.UnexpectedEnginePacket);
        }
    }

    /// <summary>
    /// One binary WebSocket message: the engine.io type byte, 4 (message), then one attachment of the binary packet whose
    /// header came last (GN:3436-3445, 1742-1749: the header, then each buffer, written in one go).
    /// </summary>
    public Cc30Input ReadBinary(ReadOnlySpan<byte> message)
    {
        if (message.IsEmpty || message[0] != (byte)EngineIoPacketType.Message)
        {
            return Reject(Cc30Rejection.UnexpectedEnginePacket);
        }

        if (_pending is null || _received is null)
        {
            return Reject(Cc30Rejection.UnexpectedBinary);
        }

        if (message.Length - 1 > _maxAttachmentBytes)
        {
            return Reject(Cc30Rejection.AttachmentTooLarge);
        }

        // A copy: the caller's receive buffer is reused for the next message.
        _received.Add(message[1..].ToArray());
        if (_received.Count < _expected)
        {
            return new Cc30AwaitingAttachments(_received.Count, _expected);
        }

        var packet = _pending with { Attachments = _received };
        _pending = null;
        _received = null;
        return packet;
    }

    /// <summary>
    /// The socket.io grammar of the client's encoder <c>v(t)</c> (GN:1705-1722) after the engine.io <c>4</c>:
    /// <c>&lt;type&gt;[&lt;attachments&gt;-][&lt;nsp&gt;,][&lt;id&gt;][&lt;json&gt;]</c>. Its decoder (GN:1755-1798) reads it back.
    /// </summary>
    private Cc30Input ReadPacket(string text, ReadOnlyMemory<byte> utf8)
    {
        var i = 1;
        if (i == text.Length)
        {
            return Reject(Cc30Rejection.MalformedHeader);
        }

        var digit = text[i] - '0';
        if (digit is < 0 or > (int)SocketIoPacketType.BinaryAck)
        {
            return Reject(Cc30Rejection.UnknownPacketType);
        }

        var type = (SocketIoPacketType)digit;
        var binary = type is SocketIoPacketType.BinaryEvent or SocketIoPacketType.BinaryAck;
        i++;

        // Attachments: "<count>-", binary types only (GN:1708, 1762-1767).
        var attachments = 0;
        if (binary)
        {
            var dash = text.IndexOf('-', i);
            if (dash < 0 || !TryParseDecimal(text.AsSpan(i, dash - i), out var count))
            {
                return Reject(Cc30Rejection.MalformedHeader);
            }

            if (count > _maxAttachments)
            {
                return Reject(Cc30Rejection.TooManyAttachments);
            }

            attachments = (int)count;
            i = dash + 1;
        }

        // Namespace: "/<name>," when it is not "/", which is never written (GN:1708, 1768-1771). A CONNECT carries its
        // query inside it (GN:4514).
        var namespaceName = SocketIoEncoder.Root;
        string? query = null;
        if (i < text.Length && text[i] == '/')
        {
            var comma = text.IndexOf(',', i);
            if (comma < 0)
            {
                return Reject(Cc30Rejection.MalformedHeader);
            }

            namespaceName = text[i..comma];
            var mark = namespaceName.IndexOf('?');
            if (type == SocketIoPacketType.Connect && mark >= 0)
            {
                query = namespaceName[(mark + 1)..];
                namespaceName = namespaceName[..mark];
            }

            if (namespaceName == SocketIoEncoder.Root || namespaceName.Contains('?', StringComparison.Ordinal))
            {
                return Reject(Cc30Rejection.MalformedHeader);
            }

            i = comma + 1;
        }

        // Id: the digits that follow (GN:1708, 1772-1783).
        long? id = null;
        if (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            var end = i;
            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            if (!TryParseDecimal(text.AsSpan(i, end - i), out var value))
            {
                return Reject(Cc30Rejection.MalformedHeader);
            }

            id = value;
            i = end;
        }

        // Data: the rest, JSON — an array for every type but ERROR (GN:1784-1795).
        JsonNode? data = null;
        if (i < text.Length)
        {
            try
            {
                data = WireCodec.DecodeJson(utf8[Encoding.UTF8.GetByteCount(text.AsSpan(0, i))..], MaxPacketValues);
            }
            catch (WireFormatException)
            {
                return Reject(Cc30Rejection.MalformedJson);
            }

            if (type != SocketIoPacketType.Error && data is not JsonArray)
            {
                return Reject(Cc30Rejection.MalformedJson);
            }
        }

        var packet = new SocketIoPacket(type, namespaceName, query, id, data, []);
        if (!binary)
        {
            return packet;
        }

        if (!PlaceholdersMatch(data, attachments))
        {
            return Reject(Cc30Rejection.PlaceholderMismatch);
        }

        // No attachment: complete at once, as the client's decoder has it (GN:1798).
        if (attachments == 0)
        {
            return packet;
        }

        _pending = packet;
        _received = new List<ReadOnlyMemory<byte>>(attachments);
        _expected = attachments;
        return new Cc30AwaitingAttachments(0, attachments);
    }

    /// <summary>
    /// The client numbers its placeholders 0..n−1, one per attachment (GN:1618-1627, 1647-1657): each number exactly once,
    /// none past the count.
    /// </summary>
    private static bool PlaceholdersMatch(JsonNode? data, int attachments)
    {
        var seen = new bool[attachments];
        var found = 0;
        return Walk(data) && found == attachments;

        bool Walk(JsonNode? node)
        {
            if (SocketIoPlaceholder.TryRead(node, out var index))
            {
                if (index >= attachments || seen[index])
                {
                    return false;
                }

                seen[index] = true;
                found++;
                return true;
            }

            switch (node)
            {
                case JsonArray array:
                    foreach (var item in array)
                    {
                        if (!Walk(item))
                        {
                            return false;
                        }
                    }

                    return true;
                case JsonObject map:
                    foreach (var (_, value) in map)
                    {
                        if (!Walk(value))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return true;
            }
        }
    }

    /// <summary>A number as the client writes one: decimal digits, no sign, no leading zero, JavaScript-safe.</summary>
    private static bool TryParseDecimal(ReadOnlySpan<char> digits, out long value)
    {
        value = 0;
        if (digits.IsEmpty || digits.Length > 16 || (digits[0] == '0' && digits.Length > 1))
        {
            return false;
        }

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }

            value = (value * 10) + (c - '0');
        }

        return value <= MaxSafeInteger;
    }

    private Cc30Rejected Reject(Cc30Rejection reason)
    {
        _pending = null;
        _received = null;
        return new Cc30Rejected(reason);
    }
}
