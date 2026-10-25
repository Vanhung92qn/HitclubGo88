using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>socket.io protocol 4 packet types (GN:1693-1701; GN = Client/assets/_restored_scripts/_chunks_common/game-network.ts).</summary>
public enum SocketIoPacketType
{
    Connect = 0,
    Disconnect = 1,
    Event = 2,
    Ack = 3,
    Error = 4,
    BinaryEvent = 5,
    BinaryAck = 6,
}

/// <summary>
/// One complete socket.io packet from the client, its binary attachments collected (<see cref="Cc30Decoder"/>).
/// </summary>
/// <param name="Namespace">"/" when the packet names none; otherwise the namespace without its query.</param>
/// <param name="Query">
/// Only on a CONNECT to a namespace: the query the client appends to it (GN:4514), raw — for a channel subscription
/// <c>token=…&amp;sv=v5</c> (GN:1539-1542). Null when absent.
/// </param>
/// <param name="Id">The ack id: on <c>q52</c> it is the client's packet counter (GN:1462-1469, 1472-1480).</param>
/// <param name="Data">The JSON after the header: an array for every type but ERROR (GN:1793). Placeholders stay in place.</param>
/// <param name="Attachments">A binary packet's attachments, in placeholder order: <see cref="TryGetAttachment"/>.</param>
public sealed record SocketIoPacket(
    SocketIoPacketType Type,
    string Namespace,
    string? Query,
    long? Id,
    JsonNode? Data,
    IReadOnlyList<ReadOnlyMemory<byte>> Attachments) : Cc30Input
{
    /// <summary>
    /// The attachment a placeholder stands for. The client's encoder writes a placeholder as <c>{"p":1,"n":&lt;index&gt;}</c>
    /// (GN:1618-1627, module 53, the binary helper of the socket.io-parser the client actually uses: GN:1184, 1232,
    /// 4359-4361) — not the standard <c>{"_placeholder":true,"num":n}</c> of the unused default parser (GN:4828).
    /// </summary>
    public bool TryGetAttachment(JsonNode? node, out ReadOnlyMemory<byte> attachment)
    {
        if (Type is SocketIoPacketType.BinaryEvent or SocketIoPacketType.BinaryAck
            && SocketIoPlaceholder.TryRead(node, out var index)
            && index < Attachments.Count)
        {
            attachment = Attachments[index];
            return true;
        }

        attachment = default;
        return false;
    }
}

/// <summary>The client's placeholder for a binary attachment: <c>{"p":1,"n":&lt;index&gt;}</c> (GN:1622-1627).</summary>
internal static class SocketIoPlaceholder
{
    public static bool TryRead(JsonNode? node, out int index)
    {
        if (node is JsonObject { Count: 2 } placeholder
            && placeholder["p"] is JsonValue marker && marker.TryGetValue<long>(out var p) && p == 1
            && placeholder["n"] is JsonValue number && number.TryGetValue<long>(out var n) && n is >= 0 and <= int.MaxValue)
        {
            index = (int)n;
            return true;
        }

        index = -1;
        return false;
    }
}

/// <summary>
/// What the server writes at the socket.io level, as the client's own encoder <c>v(t)</c> spells a packet (GN:1705-1722) —
/// the same parser the server side of socket.io uses — and its decoder reads it (GN:1755-1798):
/// <c>&lt;type&gt;[&lt;attachments&gt;-][&lt;nsp&gt;,][&lt;id&gt;][&lt;json&gt;]</c>, a namespace other than "/" always
/// followed by ",". Every text goes out inside an engine.io message (<c>4</c>).
/// </summary>
public static class SocketIoEncoder
{
    /// <summary>The root namespace: never written (GN:1708 <c>t.nsp &amp;&amp; "/" !== t.nsp</c>).</summary>
    public const string Root = "/";

    /// <summary>
    /// CONNECT: <c>40</c> on "/" — the client's root socket counts as connected, and sends, only after it (GN:4705-4706,
    /// 4752-4758, 1452) — and <c>40/p-123,</c> answering a channel's CONNECT (GN:4681-4690), which the client matches by
    /// namespace alone, without the query (GN:1768-1771, 4702).
    /// </summary>
    public static Cc30WireMessage Connect(string namespaceName) =>
        Text(SocketIoPacketType.Connect, namespaceName, attachments: null, id: null, json: null);

    /// <summary>
    /// ACK of a client packet id, no arguments: <c>43&lt;id&gt;[]</c> on "/", <c>43/p-123,&lt;id&gt;[]</c> on a namespace.
    /// The client calls <c>acks[id]</c> with the (empty) array as arguments (GN:4747-4751) — for <c>q52</c> that marks the
    /// message sent (GN:1463-1467). An ACK must go back on the namespace of the packet it answers (GN:4702).
    /// </summary>
    public static Cc30WireMessage Ack(string namespaceName, long id)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        return Text(SocketIoPacketType.Ack, namespaceName, attachments: null, id, json: "[]");
    }

    /// <summary>
    /// A text EVENT, <c>42["name",argument]</c>: the client calls the handler of <paramref name="name"/> with
    /// <paramref name="argument"/> (GN:4723-4729). The argument is copied, never attached.
    /// </summary>
    public static Cc30WireMessage Event(string namespaceName, string name, JsonNode? argument)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var data = new JsonArray { name, argument?.DeepClone() };
        return Text(SocketIoPacketType.Event, namespaceName, attachments: null, id: null, Json(data));
    }

    /// <summary>
    /// A BINARY_EVENT with one attachment: the text <c>51-["name",{"_placeholder":true,"num":0}]</c> (namespace after the
    /// dash), then the attachment as a binary engine.io message. The client's decoder holds the text until the binary
    /// arrives (GN:1798, 1801, 1808-1815) and puts it back in place of the placeholder (GN:1642, 1659-1664).
    /// </summary>
    /// <remarks>
    /// The two messages must go out back to back: a socket.io text between them replaces the packet the client is putting
    /// together (GN:1798). The name must not start with "b": the client's reconstruction also swaps any string starting
    /// with "b" for an attachment (GN:1643).
    /// </remarks>
    public static IReadOnlyList<Cc30WireMessage> BinaryEvent(string namespaceName, string name, ReadOnlyMemory<byte> attachment)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.StartsWith('b'))
        {
            throw new ArgumentException("The client reads a string starting with \"b\" in a binary packet as an attachment (GN:1643).", nameof(name));
        }

        var data = new JsonArray { name, new JsonObject { ["_placeholder"] = true, ["num"] = 0 } };
        var header = Text(SocketIoPacketType.BinaryEvent, namespaceName, attachments: 1, id: null, Json(data));
        var bytes = new byte[attachment.Length + 1];
        bytes[0] = (byte)EngineIoPacketType.Message;
        attachment.Span.CopyTo(bytes.AsSpan(1));
        return [header, Cc30WireMessage.Binary(bytes)];
    }

    private static Cc30WireMessage Text(SocketIoPacketType type, string namespaceName, int? attachments, long? id, string? json)
    {
        CheckNamespace(namespaceName);
        var text = new StringBuilder();
        text.Append(EngineIo.Digit((int)type));
        if (attachments is { } count)
        {
            text.Append(count.ToString(CultureInfo.InvariantCulture)).Append('-');
        }

        if (namespaceName != Root)
        {
            text.Append(namespaceName).Append(',');
        }

        if (id is { } value)
        {
            text.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        text.Append(json);
        return EngineIo.Message(EngineIoPacketType.Message, text.ToString());
    }

    /// <summary>
    /// A namespace starts with "/" and holds neither "," (the client's decoder ends it at the first one, GN:1769) nor "?"
    /// (a query belongs to the client's CONNECT only).
    /// </summary>
    private static void CheckNamespace(string namespaceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(namespaceName);
        if (namespaceName[0] != '/' || namespaceName.Contains(',', StringComparison.Ordinal) || namespaceName.Contains('?', StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{namespaceName}' is not a namespace the client can read.", nameof(namespaceName));
        }
    }

    private static string Json(JsonNode node) => Encoding.UTF8.GetString(WireCodec.EncodeJson(node));
}
