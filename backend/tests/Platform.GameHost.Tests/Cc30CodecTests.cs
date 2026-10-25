using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The cc30 transport (Sicbo, docs/HOP-DONG-SICBO.md §3) in golden form. Everything the server writes is checked character
/// for character and byte for byte, the expected values written out by hand; everything it reads is a frame spelled
/// exactly as the client's own code writes it, built here by following that code — GN below is
/// Client/assets/_restored_scripts/_chunks_common/game-network.ts — and transformed by helpers that mirror the client's
/// loops, never by the code under test.
/// </summary>
public sealed class Cc30CodecTests
{
    /// <summary>A live <c>sId</c> shape: <c>substring(9, 13)</c> is "19d9" (GN:1581).</summary>
    private const string SessionId = "e74a7a37-19d9-49a6-a951-fc01c4d25efc";

    /// <summary>"19d9" as <c>charCodeAt % 128</c> (GN:1582): '1' 0x31, '9' 0x39, 'd' 0x64, '9' 0x39.</summary>
    private static readonly byte[] ClientKey = [0x31, 0x39, 0x64, 0x39];

    private static readonly Cc30Key Key = Cc30Key.FromSessionId(SessionId);

    // ---- the key and the two transforms ----

    [Fact]
    public void The_key_is_characters_9_to_12_of_the_session_id_modulo_128()
    {
        Assert.Equal("31396439", Convert.ToHexString(Key.Bytes));
    }

    [Fact]
    public void The_key_falls_back_to_abcd_and_zero_fills_what_substring_clamps()
    {
        // GN:1580-1581: a missing or empty sId takes "abcd".
        Assert.Equal("61626364", Convert.ToHexString(Cc30Key.FromSessionId(null).Bytes));
        Assert.Equal("61626364", Convert.ToHexString(Cc30Key.FromSessionId("").Bytes));
        // substring(9, 13) of a shorter string is shorter or empty: the rest of the ArrayBuffer(4) stays 0 (GN:1582).
        Assert.Equal("00000000", Convert.ToHexString(Cc30Key.FromSessionId("short").Bytes));
        Assert.Equal("39410000", Convert.ToHexString(Cc30Key.FromSessionId("0123456789A").Bytes));
        // U+00E9 is 233; 233 % 128 = 105 = 0x69.
        Assert.Equal("69000000", Convert.ToHexString(Cc30Key.FromSessionId("012345678" + (char)0xE9).Bytes));
    }

    [Fact]
    public void Xor_cycles_the_four_key_bytes_by_index()
    {
        // {"a":1} = 7B 22 61 22 3A 31 7D; XOR 31 39 64 39 31 39 64 (byte i with key[i % 4]), by hand.
        Assert.Equal("4A1B051B0B0819", Convert.ToHexString(Key.Xor(Utf8("""{"a":1}"""))));
        Assert.Equal("""{"a":1}""", Encoding.UTF8.GetString(ClientXor(Key.Xor(Utf8("""{"a":1}""")))));
    }

    [Fact]
    public void Plus_one_adds_one_to_every_byte_and_wraps_and_the_clients_minus_one_undoes_it()
    {
        Assert.Equal("7C2362233B327E", Convert.ToHexString(Cc30PlusOne.Encode(Utf8("""{"a":1}"""))));
        Assert.Equal("01800000", Convert.ToHexString(Cc30PlusOne.Encode([0x00, 0x7F, 0xFF, 0xFF])));
        Assert.Equal("FF7EFEFF", Convert.ToHexString(Cc30PlusOne.Decode([0x00, 0x7F, 0xFF, 0x00])));
        Assert.Equal("00FF", Convert.ToHexString(ClientMinusOne(Cc30PlusOne.Encode([0x00, 0xFF]))));
    }

    // ---- what the server writes ----

    [Fact]
    public void The_open_packet_names_sid_upgrades_and_both_ping_times_in_that_order()
    {
        var open = EngineIo.Open(SessionId, 10_000, 3_000);

        Assert.Equal(
            """0{"sid":"e74a7a37-19d9-49a6-a951-fc01c4d25efc","upgrades":[],"pingInterval":10000,"pingTimeout":3000}""",
            TextOf(open));
    }

    [Fact]
    public void A_pong_echoes_the_pings_data()
    {
        Assert.Equal("3", TextOf(EngineIo.Pong("")));
        Assert.Equal("3probe", TextOf(EngineIo.Pong("probe")));
    }

    [Fact]
    public void Connect_is_40_on_the_root_and_carries_the_namespace_with_its_trailing_comma()
    {
        Assert.Equal("40", TextOf(SocketIoEncoder.Connect("/")));
        // GN:1708: t.nsp + "," — and the client's decoder ends the namespace at that comma (GN:1769).
        Assert.Equal("40/p-39791215743193,", TextOf(SocketIoEncoder.Connect("/p-39791215743193")));
    }

    [Fact]
    public void An_ack_carries_the_packet_id_and_an_empty_argument_array()
    {
        Assert.Equal("430[]", TextOf(SocketIoEncoder.Ack("/", 0)));
        Assert.Equal("4317[]", TextOf(SocketIoEncoder.Ack("/", 17)));
        Assert.Equal("43/p-123,5[]", TextOf(SocketIoEncoder.Ack("/p-123", 5)));
    }

    [Fact]
    public void Socket_info_is_a_text_event_on_the_root_with_the_session_id()
    {
        Assert.Equal(
            """42["socket-info",{"server":"v5","client":"v5","sId":"e74a7a37-19d9-49a6-a951-fc01c4d25efc"}]""",
            TextOf(Cc30Envelope.SocketInfo(SessionId)));
    }

    [Fact]
    public void A_binary_event_is_a_header_with_a_placeholder_then_the_attachment_after_the_message_byte()
    {
        var messages = SocketIoEncoder.BinaryEvent("/p-123", "1", new byte[] { 0xAB, 0x00, 0xFF });

        Assert.Equal(2, messages.Count);
        Assert.Equal("""451-/p-123,["1",{"_placeholder":true,"num":0}]""", TextOf(messages[0]));
        Assert.Equal("04AB00FF", HexOf(messages[1]));
        Assert.Equal("""451-["2",{"_placeholder":true,"num":0}]""", TextOf(SocketIoEncoder.BinaryEvent("/", "2", new byte[] { 1 })[0]));
    }

    [Fact]
    public void A_server_message_spells_its_fields_in_order()
    {
        var json = Cc30Envelope.ServerMessageJson(TableMessage());

        Assert.Equal(
            """{"id":"m-1","da":{"ev":"tsu","ch":"presence","svt":1791732051549,"sid":"3979","eid":"e-1","da":{"tId":"39791215743193","v":18}},"v":"v4"}""",
            Encoding.UTF8.GetString(json));
    }

    [Fact]
    public void Event_2_carries_the_message_xor_the_key_and_the_client_reads_it_back()
    {
        var messages = Cc30Envelope.EncodeXor("/", Utf8("""{"a":1}"""), Key);

        Assert.Equal("""451-["2",{"_placeholder":true,"num":0}]""", TextOf(messages[0]));
        Assert.Equal("044A1B051B0B0819", HexOf(messages[1]));

        // A whole message: what the client's "2" handler does to the attachment (GN:1298) gives the JSON back.
        var json = Cc30Envelope.ServerMessageJson(TableMessage());
        var attachment = Cc30Envelope.EncodeXor("/", json, Key)[1].Payload.ToArray();
        Assert.Equal(Encoding.UTF8.GetString(json), Encoding.UTF8.GetString(ClientXor(attachment[1..])));
    }

    [Fact]
    public void Event_1_carries_the_message_plus_one_and_the_client_reads_it_back()
    {
        var messages = Cc30Envelope.EncodePlusOne("/p-39791215743193", Utf8("""{"a":1}"""));

        Assert.Equal("""451-/p-39791215743193,["1",{"_placeholder":true,"num":0}]""", TextOf(messages[0]));
        Assert.Equal("047C2362233B327E", HexOf(messages[1]));

        // A whole message: the client's "1" handler (s[c]--, GN:1277) gives the JSON back.
        var json = Cc30Envelope.ServerMessageJson(TableMessage());
        var attachment = Cc30Envelope.EncodePlusOne("/p-39791215743193", json)[1].Payload.ToArray();
        Assert.Equal(Encoding.UTF8.GetString(json), Encoding.UTF8.GetString(ClientMinusOne(attachment[1..])));
    }

    [Fact]
    public void The_encoder_refuses_what_the_client_would_misread()
    {
        // GN:1643: a string starting with "b" in a binary packet is taken for an attachment.
        Assert.Throws<ArgumentException>(() => SocketIoEncoder.BinaryEvent("/", "bet", new byte[] { 1 }));
        // GN:1769: the namespace ends at the first comma.
        Assert.Throws<ArgumentException>(() => SocketIoEncoder.Connect("/p-1,2"));
        Assert.Throws<ArgumentException>(() => SocketIoEncoder.Connect("p-1"));
        // GN:472: an event without data is dropped.
        Assert.Throws<ArgumentNullException>(() => Cc30Envelope.ServerMessageJson(TableMessage() with { Data = null! }));
    }

    // ---- what the client writes ----

    [Fact]
    public void A_q52_request_is_read_as_the_clients_encoder_writes_it()
    {
        // The client's MessageManager wraps a command as {id, da: {ev, da, v}} (GN:1454-1461), JSON.stringify-es it and
        // XORs it with the key (GN:1488, 1495-1500). Its socket.io encoder (GN:1705-1722, 1736-1750) writes BINARY_EVENT
        // "5", "1-" for one buffer, no namespace (the root socket, GN:1223, 1469), the ack id from its packet counter
        // (GN:1119-1125, 1478) and the data with the buffer swapped for {"p":1,"n":0} (GN:1618-1627); engine.io puts "4"
        // before the text (GN:3467-3471) and the byte 4 before the buffer (GN:3436-3445).
        const string Json = """{"id":"0f1e2d3c4b5a69788796a5b4c3d2e1f0","da":{"ev":"client-join-game-request","da":{"serviceId":"3979","token":"tok-1","env":0,"lang":"vi","commandId":"c-1"},"v":1}}""";
        var decoder = new Cc30Decoder();

        Assert.Equal<Cc30Input>(new Cc30AwaitingAttachments(0, 1), decoder.ReadText(Utf8("""451-7["q52",{"p":1,"n":0}]""")));
        var packet = Assert.IsType<SocketIoPacket>(decoder.ReadBinary([0x04, .. ClientXor(Utf8(Json))]));

        Assert.Equal(SocketIoPacketType.BinaryEvent, packet.Type);
        Assert.Equal("/", packet.Namespace);
        Assert.Null(packet.Query);
        Assert.Equal(7L, packet.Id);
        Assert.True(Cc30Envelope.TryReadRequest(packet, Key, out var request, out var rejection));
        Assert.Equal(Cc30Rejection.None, rejection);
        Assert.Equal("0f1e2d3c4b5a69788796a5b4c3d2e1f0", request.MessageId);
        Assert.Equal("client-join-game-request", request.Event);
        Assert.Equal("""{"serviceId":"3979","token":"tok-1","env":0,"lang":"vi","commandId":"c-1"}""", request.Data!.ToJsonString());
        Assert.Equal("1", request.Version.ToJsonString());
    }

    [Fact]
    public void The_first_q52_carries_ack_id_0_and_a_request_without_data_reads_as_null_data()
    {
        // The packet counter starts at 0 (GN:1112, 1119-1120) and id 0 is still written (GN:1708, null != t.id);
        // JSON.stringify leaves out an undefined da.da.
        var decoder = new Cc30Decoder();
        decoder.ReadText(Utf8("""451-0["q52",{"p":1,"n":0}]"""));
        var packet = Assert.IsType<SocketIoPacket>(decoder.ReadBinary([0x04, .. ClientXor(Utf8("""{"id":"m","da":{"ev":"glt","v":1}}"""))]));

        Assert.Equal(0L, packet.Id);
        Assert.True(Cc30Envelope.TryReadRequest(packet, Key, out var request, out _));
        Assert.Equal("glt", request.Event);
        Assert.Null(request.Data);
    }

    [Fact]
    public void A_channel_connect_is_read_into_namespace_and_query()
    {
        // subscribe("presence-3979…") opens "/p-…" with "?token=…&sv=v5" (GN:1537-1542); the Manager appends the query to
        // a CONNECT's namespace (GN:4514) and the encoder adds the comma (GN:1708).
        var packet = Assert.IsType<SocketIoPacket>(new Cc30Decoder().ReadText(Utf8("40/p-39791215743193?token=abc.def-1&sv=v5,")));

        Assert.Equal(SocketIoPacketType.Connect, packet.Type);
        Assert.Equal("/p-39791215743193", packet.Namespace);
        Assert.Equal("token=abc.def-1&sv=v5", packet.Query);
        Assert.Null(packet.Id);
        Assert.Null(packet.Data);
    }

    [Fact]
    public void Pings_leaving_a_channel_and_acks_are_read()
    {
        var decoder = new Cc30Decoder();

        // engine.io ping without data (GN:2660-2667, 3467-3471).
        Assert.Equal<Cc30Input>(new Cc30Ping(""), decoder.ReadText(Utf8("2")));
        Assert.Equal<Cc30Input>(new Cc30Ping("probe"), decoder.ReadText(Utf8("2probe")));

        // unSubscribe closes the namespace socket: DISCONNECT (GN:1548-1551, 4780-4784).
        var leave = Assert.IsType<SocketIoPacket>(decoder.ReadText(Utf8("41/p-123,")));
        Assert.Equal((SocketIoPacketType.Disconnect, "/p-123"), (leave.Type, leave.Namespace));

        // The ack of a server event that asked for one: the handler calls n() with no argument (GN:1276, 4730-4745).
        var ack = Assert.IsType<SocketIoPacket>(decoder.ReadText(Utf8("4312[]")));
        Assert.Equal((SocketIoPacketType.Ack, "/", 12L, "[]"), (ack.Type, ack.Namespace, ack.Id, ack.Data!.ToJsonString()));
    }

    [Fact]
    public void A_ping_between_a_header_and_its_attachment_is_answered_and_the_packet_still_completes()
    {
        var decoder = new Cc30Decoder();
        decoder.ReadText(Utf8("""451-3["q52",{"p":1,"n":0}]"""));

        Assert.Equal<Cc30Input>(new Cc30Ping(""), decoder.ReadText(Utf8("2")));
        Assert.Equal(3L, Assert.IsType<SocketIoPacket>(decoder.ReadBinary([0x04, 0x01])).Id);
    }

    [Fact]
    public void Each_placeholder_takes_the_attachment_its_number_names()
    {
        var decoder = new Cc30Decoder(maxAttachments: 2);
        Assert.Equal<Cc30Input>(new Cc30AwaitingAttachments(0, 2), decoder.ReadText(Utf8("""452-4["x",{"p":1,"n":1},{"p":1,"n":0}]""")));
        Assert.Equal<Cc30Input>(new Cc30AwaitingAttachments(1, 2), decoder.ReadBinary([0x04, 0xA0]));
        var packet = Assert.IsType<SocketIoPacket>(decoder.ReadBinary([0x04, 0xB1, 0xB2]));
        var data = Assert.IsType<JsonArray>(packet.Data);

        Assert.True(packet.TryGetAttachment(data[1], out var second));
        Assert.True(packet.TryGetAttachment(data[2], out var first));
        Assert.Equal("B1B2", Convert.ToHexString(second.Span));
        Assert.Equal("A0", Convert.ToHexString(first.Span));
        Assert.False(packet.TryGetAttachment(data[0], out _));
    }

    [Fact]
    public void A_q52_sent_before_the_key_is_set_has_no_attachment_and_is_no_request()
    {
        // Without a key _encrypt_5_2 returns null (GN:1497-1502): the encoder finds no buffer, writes "0-", and the packet
        // is complete at once (GN:1798).
        var packet = Assert.IsType<SocketIoPacket>(new Cc30Decoder().ReadText(Utf8("""450-2["q52",null]""")));

        Assert.Empty(packet.Attachments);
        Assert.False(Cc30Envelope.TryReadRequest(packet, Key, out _, out var rejection));
        Assert.Equal(Cc30Rejection.NotARequest, rejection);
    }

    // ---- what the client could not have sent ----

    [Theory]
    [InlineData("""451-0["q52",{"p":1,"n":1}]""", Cc30Rejection.PlaceholderMismatch)]
    [InlineData("""451-0["q52",null]""", Cc30Rejection.PlaceholderMismatch)]
    [InlineData("""451-0["q52",{"p":1,"n":0},{"p":1,"n":0}]""", Cc30Rejection.PlaceholderMismatch)]
    [InlineData("""452-0["q52",{"p":1,"n":0},{"p":1,"n":1}]""", Cc30Rejection.TooManyAttachments)]
    [InlineData("""451-0["q52",{"p":1,"n":0}""", Cc30Rejection.MalformedJson)]
    [InlineData("""42{"a":1}""", Cc30Rejection.MalformedJson)]
    [InlineData("""42["a",{"a":1,"a":2}]""", Cc30Rejection.MalformedJson)]
    [InlineData("47[]", Cc30Rejection.UnknownPacketType)]
    [InlineData("4", Cc30Rejection.MalformedHeader)]
    [InlineData("""45x-0["q52"]""", Cc30Rejection.MalformedHeader)]
    [InlineData("""451-01["q52",{"p":1,"n":0}]""", Cc30Rejection.MalformedHeader)]
    [InlineData("41/p-1", Cc30Rejection.MalformedHeader)]
    [InlineData("""42/,["a"]""", Cc30Rejection.MalformedHeader)]
    [InlineData("""42/p-1?token=x,["a"]""", Cc30Rejection.MalformedHeader)]
    [InlineData("""4299999999999999999["a"]""", Cc30Rejection.MalformedHeader)]
    [InlineData("", Cc30Rejection.UnexpectedEnginePacket)]
    [InlineData("1", Cc30Rejection.UnexpectedEnginePacket)]
    [InlineData("5", Cc30Rejection.UnexpectedEnginePacket)]
    [InlineData("b4AAE=", Cc30Rejection.UnexpectedEnginePacket)]
    public void A_text_the_client_would_not_write_is_rejected(string text, Cc30Rejection reason)
    {
        Assert.Equal<Cc30Input>(new Cc30Rejected(reason), new Cc30Decoder().ReadText(Utf8(text)));
    }

    [Fact]
    public void Binary_out_of_order_or_too_big_and_oversized_or_invalid_text_are_rejected()
    {
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.UnexpectedBinary), new Cc30Decoder().ReadBinary([0x04, 0x01]));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.UnexpectedEnginePacket), new Cc30Decoder().ReadBinary([0x02, 0x01]));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.UnexpectedEnginePacket), new Cc30Decoder().ReadBinary([]));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.InvalidUtf8), new Cc30Decoder().ReadText(new byte[] { 0x34, 0xFF }));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.TextTooLong), new Cc30Decoder(maxTextBytes: 8).ReadText(Utf8("2ABCDEFGH")));
        Assert.IsType<Cc30Ping>(new Cc30Decoder(maxTextBytes: 8).ReadText(Utf8("2ABCDEFG")));

        var decoder = new Cc30Decoder(maxAttachmentBytes: 2);
        decoder.ReadText(Utf8("""451-0["q52",{"p":1,"n":0}]"""));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.AttachmentTooLarge), decoder.ReadBinary([0x04, 0x01, 0x02, 0x03]));
    }

    [Fact]
    public void A_text_while_an_attachment_is_due_is_rejected_and_the_pending_packet_dropped()
    {
        var decoder = new Cc30Decoder();
        decoder.ReadText(Utf8("""451-0["q52",{"p":1,"n":0}]"""));

        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.AttachmentExpected), decoder.ReadText(Utf8("""451-1["q52",{"p":1,"n":0}]""")));
        Assert.Equal<Cc30Input>(new Cc30Rejected(Cc30Rejection.UnexpectedBinary), decoder.ReadBinary([0x04, 0x01]));
    }

    [Fact]
    public void A_packet_that_is_not_the_clients_request_or_a_request_that_does_not_decode_is_rejected()
    {
        Assert.Equal(Cc30Rejection.NotARequest, RequestRejection("""42["q52",{"p":1,"n":0}]""", null));
        Assert.Equal(Cc30Rejection.NotARequest, RequestRejection("""451-0["q51",{"p":1,"n":0}]""", [0x04, 0x01]));
        Assert.Equal(Cc30Rejection.NotARequest, RequestRejection("""451-/p-1,0["q52",{"p":1,"n":0}]""", [0x04, 0x01]));
        Assert.Equal(Cc30Rejection.NotARequest, RequestRejection("""451-["q52",{"p":1,"n":0}]""", [0x04, 0x01]));

        // The right shape under the wrong key is not JSON; JSON without da.ev or v is no request.
        Assert.Equal(Cc30Rejection.MalformedRequest, RequestRejection("""451-0["q52",{"p":1,"n":0}]""", [0x04, .. Utf8("""{"id":"m","da":{"ev":"x","v":1}}""")]));
        Assert.Equal(Cc30Rejection.MalformedRequest, RequestRejection("""451-0["q52",{"p":1,"n":0}]""", [0x04, .. ClientXor(Utf8("""{"id":"m","da":{"v":1}}"""))]));
        Assert.Equal(Cc30Rejection.MalformedRequest, RequestRejection("""451-0["q52",{"p":1,"n":0}]""", [0x04, .. ClientXor(Utf8("""{"id":"m","da":{"ev":"x"}}"""))]));
        Assert.Equal(Cc30Rejection.MalformedRequest, RequestRejection("""451-0["q52",{"p":1,"n":0}]""", [0x04, .. ClientXor(Utf8("""{"id":7,"da":{"ev":"x","v":1}}"""))]));
    }

    private static Cc30Rejection RequestRejection(string header, byte[]? attachment)
    {
        var decoder = new Cc30Decoder();
        var input = decoder.ReadText(Utf8(header));
        if (attachment is not null)
        {
            input = decoder.ReadBinary(attachment);
        }

        Assert.False(Cc30Envelope.TryReadRequest(Assert.IsType<SocketIoPacket>(input), Key, out var request, out var rejection));
        Assert.Null(request);
        return rejection;
    }

    private static Cc30ServerMessage TableMessage() =>
        new("m-1", "tsu", "presence", 1_791_732_051_549, "3979", "e-1", new JsonObject { ["tId"] = "39791215743193", ["v"] = 18 }, "v4");

    /// <summary>GN:1498 (and 1298): byte r XOR keyAB[r % keyAB.length], with the key written out by hand.</summary>
    private static byte[] ClientXor(byte[] data)
    {
        var output = new byte[data.Length];
        for (var r = 0; r < data.Length; r++)
        {
            output[r] = (byte)(data[r] ^ ClientKey[r % ClientKey.Length]);
        }

        return output;
    }

    /// <summary>GN:1277: <c>s[c]--</c> on a Uint8Array, 0 wrapping to 255.</summary>
    private static byte[] ClientMinusOne(byte[] data)
    {
        var output = new byte[data.Length];
        for (var c = 0; c < data.Length; c++)
        {
            output[c] = data[c] == 0 ? (byte)255 : (byte)(data[c] - 1);
        }

        return output;
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static string TextOf(Cc30WireMessage message)
    {
        Assert.False(message.IsBinary);
        return Encoding.UTF8.GetString(message.Payload.Span);
    }

    private static string HexOf(Cc30WireMessage message)
    {
        Assert.True(message.IsBinary);
        return Convert.ToHexString(message.Payload.Span);
    }
}
