using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// A reply of several frames (docs/cong/go88/THIET-KE-SLOT-LON.md D4): the generation-B Thần Tài answers 1300 with 1304 after it, and a
/// pop with 1310 before its 1302. In either codec the frames go out in their order, and whole or not at all: a queue with room for
/// one of them takes none, and one frame the client could not hold sends none.
/// </summary>
public sealed class ZoneRequestReplyTests
{
    public static TheoryData<WebSocketMessageType> BothCodecs => [WebSocketMessageType.Text, WebSocketMessageType.Binary];

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public void A_reply_of_several_frames_is_encoded_in_their_order(WebSocketMessageType codec)
    {
        var encoded = SocketConnection.Encode(codec, Frame(1310), Frame(1302));

        Assert.Equal(
            [Frame(1310).ToJsonString(), Frame(1302).ToJsonString()],
            encoded.Select(outgoing => Decoded(codec, outgoing.Bytes)));
        Assert.All(encoded, outgoing => Assert.Equal((codec, 5L), (outgoing.Codec, outgoing.Type)));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public void A_reply_of_several_frames_is_queued_whole_or_not_at_all(WebSocketMessageType codec)
    {
        // Room for one frame: two do not go in, and the room is still there for one.
        var full = Connection();
        for (var queued = 0; queued < SocketConnection.SendQueueCapacity - 1; queued++)
        {
            Assert.Null(full.Enqueue(SocketConnection.Encode(codec, Frame(1304))));
        }

        Assert.Equal(Closing.TooSlow, Request(full, codec).Reply([Frame(1310), Frame(1302)]));
        Assert.Null(Request(full, codec).Reply([Frame(1302)]));

        // A frame the client could not hold (CLAUDE.md rule 13) after a good one: neither is queued — the queue still has room for every frame.
        var empty = Connection();
        JsonArray unsafeFrame = [5L, new JsonObject { ["cmd"] = 1302L, ["mX"] = 9_007_199_254_740_992L }];
        Assert.Throws<InvalidOperationException>(() => Request(empty, codec).Reply([Frame(1310), unsafeFrame]));
        for (var queued = 0; queued < SocketConnection.SendQueueCapacity; queued++)
        {
            Assert.Null(empty.Enqueue(SocketConnection.Encode(codec, Frame(1304))));
        }
    }

    private static JsonArray Frame(long command) => [5L, new JsonObject { ["cmd"] = command, ["gid"] = 204L }];

    /// <summary>A socket nobody sends for: what is queued stays queued.</summary>
    private static SocketConnection Connection() =>
        new(null!, TimeProvider.System, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);

    private static ZoneRequest Request(SocketConnection connection, WebSocketMessageType codec) =>
        new(null, [], codec, connection, NullLogger.Instance, null);

    private static string Decoded(WebSocketMessageType codec, byte[] bytes) =>
        (codec == WebSocketMessageType.Binary ? WireCodec.DecodeMessagePack(bytes) : WireCodec.DecodeJson(bytes))!.ToJsonString();
}
