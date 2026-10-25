using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>
/// engine.io protocol 3 packet types (GN:3405-3414, <c>e.protocol = 3</c>). Over a WebSocket a text packet is the type's
/// digit followed by its data (GN:3467-3471, decoded at GN:3497-3516); a binary packet is one byte holding the type
/// followed by the data (GN:3436-3445, decoded at GN:3518-3524) — the client never base64-encodes on a WebSocket, which
/// supports binary (GN:3286, 3301-3302, 3364). GN = Client/assets/_restored_scripts/_chunks_common/game-network.ts.
/// </summary>
public enum EngineIoPacketType
{
    Open = 0,
    Close = 1,
    Ping = 2,
    Pong = 3,
    Message = 4,
    Upgrade = 5,
    Noop = 6,
}

/// <summary>One WebSocket message: UTF-8 text or binary bytes, in the order they must be sent.</summary>
public sealed record Cc30WireMessage(bool IsBinary, ReadOnlyMemory<byte> Payload)
{
    public static Cc30WireMessage Text(string text) => new(false, Encoding.UTF8.GetBytes(text));

    public static Cc30WireMessage Binary(ReadOnlyMemory<byte> bytes) => new(true, bytes);
}

/// <summary>What the server writes at the engine.io level (docs/HOP-DONG-SICBO.md §3.1).</summary>
public static class EngineIo
{
    /// <summary>
    /// The open packet, <c>0{"sid","upgrades","pingInterval","pingTimeout"}</c>: the client takes <c>sid</c>, filters
    /// <c>upgrades</c> (an array — none, the client only runs a WebSocket), and pings every <c>pingInterval</c> ms, closing
    /// when nothing comes back within <c>pingTimeout</c> ms (GN:2614, 2630-2659).
    /// </summary>
    public static Cc30WireMessage Open(string sessionId, int pingIntervalMilliseconds, int pingTimeoutMilliseconds)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pingIntervalMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pingTimeoutMilliseconds);
        var handshake = new JsonObject
        {
            ["sid"] = sessionId,
            ["upgrades"] = new JsonArray(),
            ["pingInterval"] = pingIntervalMilliseconds,
            ["pingTimeout"] = pingTimeoutMilliseconds,
        };
        return Message(EngineIoPacketType.Open, Encoding.UTF8.GetString(WireCodec.EncodeJson(handshake)));
    }

    /// <summary>
    /// The answer to a client's ping (<see cref="Cc30Ping"/>): <c>3</c> followed by the ping's data, if any. The client's
    /// ping carries none (GN:2660-2667); any pong re-arms its ping timer (GN:2616-2618).
    /// </summary>
    public static Cc30WireMessage Pong(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Message(EngineIoPacketType.Pong, data);
    }

    internal static Cc30WireMessage Message(EngineIoPacketType type, string data) =>
        Cc30WireMessage.Text(Digit((int)type) + data);

    internal static char Digit(int value) => (char)('0' + value);
}
