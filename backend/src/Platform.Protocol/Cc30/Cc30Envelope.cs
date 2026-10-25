using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>
/// A client request, as the client wraps it in <c>q52</c>: <c>{id, da: {ev, da, v}}</c> (GN:1454-1461).
/// </summary>
/// <param name="MessageId">
/// <c>id</c>: the MessageManager's message id, a 32-digit hex uuid (GN:773, 1983-1988) — the SAME id again when the
/// CommandManager resends an unacknowledged command (GN:346-348); the ack id of the packet is new each time.
/// </param>
/// <param name="Event"><c>da.ev</c>, the command (docs/HOP-DONG-SICBO.md §4).</param>
/// <param name="Data"><c>da.da</c>, the command's data; null when the client sent none (<c>JSON.stringify</c> drops it).</param>
/// <param name="Version"><c>da.v</c>: the message's own <c>version</c> if set, otherwise 1 (GN:1459) — the Sicbo commands set none.</param>
public sealed record Cc30Request(string MessageId, string Event, JsonNode? Data, JsonNode Version);

/// <summary>
/// A server message, <c>{id, da: {ev, ch, svt, sid, eid, da}, v}</c>, which the client turns into
/// <c>{messageId, data: {event, svt, serviceId, eventId, data, channelType}, version}</c> (GN:1280-1291, 1301-1312).
/// </summary>
/// <param name="MessageId"><c>id</c>: the client drops a message whose id it saw among the last 1,000 (GN:702, 928).</param>
/// <param name="Event"><c>da.ev</c>, the event name the game listens for (docs/HOP-DONG-SICBO.md §5).</param>
/// <param name="ChannelType"><c>da.ch</c>: "private" or "presence" (docs/HOP-DONG-SICBO.md §3.2).</param>
/// <param name="ServerTimeMilliseconds"><c>da.svt</c>: the server's clock, epoch ms, when sent.</param>
/// <param name="ServiceId"><c>da.sid</c>: the service, "3979" for Sicbo.</param>
/// <param name="EventId"><c>da.eid</c>: the client drops an event whose id it saw among the last 1,000 (GN:401, 472).</param>
/// <param name="Data"><c>da.da</c>: the client drops an event whose data is null or otherwise falsy (GN:472).</param>
/// <param name="Version"><c>v</c>: read into <c>version</c> and dropped — only <c>t.data</c> goes on to the game (GN:928).</param>
public sealed record Cc30ServerMessage(
    string MessageId,
    string Event,
    string ChannelType,
    long ServerTimeMilliseconds,
    string ServiceId,
    string EventId,
    JsonNode Data,
    string Version);

/// <summary>
/// The cc30 envelope over socket.io: requests in <c>q52</c>, server messages in <c>"2"</c> (XOR) or <c>"1"</c> (+1), and the
/// <c>socket-info</c> that hands the client its key. GN = Client/assets/_restored_scripts/_chunks_common/game-network.ts;
/// contract: docs/HOP-DONG-SICBO.md §3.
/// </summary>
public static class Cc30Envelope
{
    /// <summary><c>SOCKET_REQUEST_EVENT_V5_2</c>: the client's only request event, its server version being "v5" (GN:1196, 1333, 1488, 1592).</summary>
    public const string RequestEvent = "q52";

    /// <summary><c>SOCKET_RESPONSE_EVENT_V5_2</c>: a server message XOR the connection's key (GN:1295-1315, 1588).</summary>
    public const string XorEvent = "2";

    /// <summary><c>SOCKET_RESPONSE_EVENT_V5_1</c>: a server message with every byte + 1, no key (GN:1274-1294, 1587).</summary>
    public const string PlusOneEvent = "1";

    /// <summary>Hands the client its <c>sId</c>, hence its key; only then does it count as connected (GN:1329-1337).</summary>
    public const string SocketInfoEvent = "socket-info";

    /// <summary>The values one request may hold: a bet on all 52 gates is some 160 (WireCodec's frame limit is 64).</summary>
    public const int MaxRequestValues = 512;

    /// <summary>
    /// <c>42["socket-info",{"server":"v5","client":"v5","sId":…}]</c> on "/": the client derives its key from <c>sId</c>
    /// (<see cref="Cc30Key.FromSessionId"/>) and only then emits CONNECTED (GN:1329-1337). <c>server</c> and <c>client</c>
    /// are what the live server sends (docs/HOP-DONG-SICBO.md §3.1); the client reads <c>server</c> and ignores it.
    /// </summary>
    public static Cc30WireMessage SocketInfo(string sessionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        return SocketIoEncoder.Event(
            SocketIoEncoder.Root,
            SocketInfoEvent,
            new JsonObject { ["server"] = "v5", ["client"] = "v5", ["sId"] = sessionId });
    }

    /// <summary>
    /// A client request: the BINARY_EVENT <c>["q52", &lt;attachment&gt;]</c> with an ack id, on the root socket
    /// (GN:1449-1503: <c>this._socket</c> is the root socket, GN:1223), its attachment XOR the key, UTF-8 JSON
    /// <c>{id, da: {ev, da, v}}</c>. Answer its <see cref="SocketIoPacket.Id"/> with <see cref="SocketIoEncoder.Ack"/>.
    /// </summary>
    public static bool TryReadRequest(SocketIoPacket packet, Cc30Key key, [NotNullWhen(true)] out Cc30Request? request, out Cc30Rejection rejection)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(key);
        request = null;
        if (packet.Type != SocketIoPacketType.BinaryEvent
            || packet.Namespace != SocketIoEncoder.Root
            || packet.Id is null
            || packet.Data is not JsonArray { Count: 2 } data
            || data[0] is not JsonValue name || !name.TryGetValue<string>(out var eventName) || eventName != RequestEvent
            || !packet.TryGetAttachment(data[1], out var attachment))
        {
            rejection = Cc30Rejection.NotARequest;
            return false;
        }

        JsonNode? root;
        try
        {
            root = WireCodec.DecodeJson(key.Xor(attachment.Span), MaxRequestValues);
        }
        catch (WireFormatException)
        {
            rejection = Cc30Rejection.MalformedRequest;
            return false;
        }

        if (root is not JsonObject envelope
            || envelope["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var messageId) || messageId.Length == 0
            || envelope["da"] is not JsonObject body
            || body["ev"] is not JsonValue evValue || !evValue.TryGetValue<string>(out var command) || command.Length == 0
            || body["v"] is not { } version)
        {
            rejection = Cc30Rejection.MalformedRequest;
            return false;
        }

        // Detached, so the caller may put them in a tree of its own.
        var payload = body["da"];
        body.Remove("da");
        body.Remove("v");
        request = new Cc30Request(messageId, command, payload, version);
        rejection = Cc30Rejection.None;
        return true;
    }

    /// <summary>
    /// The UTF-8 JSON of a server message, fields in this order: <c>{"id","da":{"ev","ch","svt","sid","eid","da"},"v"}</c>.
    /// Written once, then transformed per socket (<see cref="EncodeXor"/>) or once for a channel (<see cref="EncodePlusOne"/>).
    /// </summary>
    public static byte[] ServerMessageJson(Cc30ServerMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrEmpty(message.MessageId);
        ArgumentException.ThrowIfNullOrEmpty(message.Event);
        ArgumentException.ThrowIfNullOrEmpty(message.ChannelType);
        ArgumentException.ThrowIfNullOrEmpty(message.ServiceId);
        ArgumentException.ThrowIfNullOrEmpty(message.EventId);
        ArgumentNullException.ThrowIfNull(message.Data);
        ArgumentNullException.ThrowIfNull(message.Version);
        return WireCodec.EncodeJson(new JsonObject
        {
            ["id"] = message.MessageId,
            ["da"] = new JsonObject
            {
                ["ev"] = message.Event,
                ["ch"] = message.ChannelType,
                ["svt"] = message.ServerTimeMilliseconds,
                ["sid"] = message.ServiceId,
                ["eid"] = message.EventId,
                ["da"] = message.Data.DeepClone(),
            },
            ["v"] = message.Version,
        });
    }

    /// <summary>
    /// Event <c>"2"</c>: the message XOR the connection's key, as one binary attachment. The client drops it until
    /// <see cref="SocketInfo"/> has set its key (GN:1297, 1314) — send that first.
    /// </summary>
    public static IReadOnlyList<Cc30WireMessage> EncodeXor(string namespaceName, ReadOnlySpan<byte> messageJson, Cc30Key key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return SocketIoEncoder.BinaryEvent(namespaceName, XorEvent, key.Xor(messageJson));
    }

    /// <summary>Event <c>"1"</c>: the message with every byte + 1, as one binary attachment — the same bytes for every socket.</summary>
    public static IReadOnlyList<Cc30WireMessage> EncodePlusOne(string namespaceName, ReadOnlySpan<byte> messageJson) =>
        SocketIoEncoder.BinaryEvent(namespaceName, PlusOneEvent, Cc30PlusOne.Encode(messageJson));
}
