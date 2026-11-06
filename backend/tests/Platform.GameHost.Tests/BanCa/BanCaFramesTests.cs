using System.Buffers;
using System.Text.Json.Nodes;
using MessagePack;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's golden frames and credentials (docs/HOP-DONG-BAN-CA.md §2–§3, §14): every id and key as the client reads it, through
/// the one MessagePack codec the socket uses. CC = cc-common/_restored_scripts, F = cc30-fish4-1993/_restored_scripts.
/// </summary>
public sealed class BanCaFramesTests
{
    /// <summary>CC/r056/gfNetworkEvent.ts; gfNetworkSocket.ts:130-138, 191-210; F/r002/Config1993.ts:77.</summary>
    [Fact]
    public void The_numbers_of_the_game_are_the_clients()
    {
        Assert.Equal("/ws/banca", BanCaWire.Path);
        Assert.Equal("IPMaster88", BanCaWire.ConfigKey);
        Assert.Equal(
            [1001, 1002, 1003, 1005, 1006, 1007, 1010, 1031],
            [BanCaWire.LobbyLogin, BanCaWire.SystemMessage, BanCaWire.LobbyWallet, BanCaWire.LobbyResume, BanCaWire.LobbyRoomInfo,
             BanCaWire.LobbyJackpot, BanCaWire.LobbyRefresh, BanCaWire.LobbyOpen]);
        Assert.Equal(
            [2001, 2002, 2003, 2005, 2006, 2007, 2008, 2019, 2029, 2037, 2038, 2052, 2800, 3001, 3000, 3999],
            [BanCaWire.GameLogin, BanCaWire.GameBoard, BanCaWire.GamePlayerEnter, BanCaWire.GameFire, BanCaWire.GameCreateFish,
             BanCaWire.GameCatchFish, BanCaWire.GameExit, BanCaWire.GameIdle, BanCaWire.GameError, BanCaWire.GameWallet,
             BanCaWire.GameShowAgain, BanCaWire.GameHide, BanCaWire.GameUnload, BanCaWire.GameJoinDesk, BanCaWire.Kick, BanCaWire.Ping]);
        Assert.Equal([1, 2, 503], [BanCaWire.KickCodes.Elsewhere, BanCaWire.KickCodes.Unauthenticated, BanCaWire.KickCodes.Maintenance]);
        Assert.Equal(
            [103, 105, 106, 203, 205, 207, 300, 503],
            [BanCaWire.Codes.NoSuchRoom, BanCaWire.Codes.ServerUnavailable, BanCaWire.Codes.NotEnoughToEnter, BanCaWire.Codes.RoomFull,
             BanCaWire.Codes.NotEnoughToFire, BanCaWire.Codes.SentAwayIdle, BanCaWire.Codes.Failed, BanCaWire.Codes.Maintenance]);
    }

    /// <summary>§2.2: binary MessagePack, an integer requestId, a map content; nothing but nil, booleans, integers, strings, arrays and maps.</summary>
    [Fact]
    public void Each_connection_frame_is_an_integer_id_and_a_map()
    {
        Assert.Equal("""{"requestId":3999,"content":{}}""", RoundTrip(BanCaFrames.Pong()));
        Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", RoundTrip(BanCaFrames.Kick(BanCaWire.KickCodes.Unauthenticated)));
        Assert.Equal("""{"requestId":2019,"content":{}}""", RoundTrip(BanCaFrames.SentAwayIdle()));
        Assert.Equal("""{"requestId":1002,"content":{"code":106}}""", RoundTrip(BanCaFrames.SystemMessage(BanCaWire.Codes.NotEnoughToEnter)));

        // The id is a MessagePack integer, not a float: the client compares it with ===.
        var reader = new MessagePackReader(WireCodec.EncodeMessagePack(BanCaFrames.Pong()));
        Assert.Equal(2, reader.ReadMapHeader());
        Assert.Equal("requestId", reader.ReadString());
        Assert.Equal(MessagePackType.Integer, reader.NextMessagePackType);
    }

    /// <summary>§3.2–§3.4: CC/r044/gfMainController.ts:259-281; F/r005/LobbyLayer1993.ts:135-170; CC/r055/gfBaseConfig.ts:330-333.</summary>
    [Fact]
    public void The_lobby_frames_carry_what_the_lobby_reads()
    {
        var login = BanCaFrames.LobbyLogin(new BanCaLobbyPlayer(9_001, "Tèo", "avatar_02", 1_234_567), 1_762_500_000_000, [100, 200, 500], BanCaFrames.NoDragonJackpots);

        // Compared as values: the decoder writes "è" back as an escape, the frame carries the character.
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"requestId":1001,"content":{"st":1762500000000,"nn":"Tèo","wl":1234567,"av":"avatar_02","uid":9001,"toc":"VND","cr":1,"jpif":[0,0,0,0,0,0],"iuig":false,"bc":[100,200,500]}}"""),
            WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(login), 1_000)));
        Assert.Equal(
            """{"requestId":1005,"content":{"wl":77,"toc":"VND","cr":1,"jpif":[0,0,0,0,0,0]}}""",
            RoundTrip(BanCaFrames.LobbyResume(77, BanCaFrames.NoDragonJackpots)));
        Assert.Equal(
            """{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":0},{"kind":4,"am":0}]}""",
            RoundTrip(BanCaFrames.LobbyJackpots(BanCaFrames.NoJackpots)));
        Assert.Equal(
            """{"requestId":1006,"content":{"url":"wss://game.example/ws/banca","tok":"bc10123456789abcdef0123456789abcdef","kind":1}}""",
            RoundTrip(BanCaFrames.RoomInfo("wss://game.example/ws/banca", "bc10123456789abcdef0123456789abcdef", 1)));
    }

    /// <summary>§2.3: CC/r044/gfMainController.ts:95 (lobby); CC/r056/gfNetworkParser.ts:69-74 (desk).</summary>
    [Theory]
    [InlineData("ws_abcdefghijklmnopqrstuv%7C5%7C1%7C1%7C1", BanCaCredentialKind.Lobby, "ws_abcdefghijklmnopqrstuv")]
    [InlineData("eyJhbGciOi.eyJzdWIi.c2ln%7c5%7c1%7c1%7c1", BanCaCredentialKind.Lobby, "eyJhbGciOi.eyJzdWIi.c2ln")]
    [InlineData("bc10123456789abcdef0123456789abcdef", BanCaCredentialKind.Desk, "bc10123456789abcdef0123456789abcdef")]
    [InlineData("bc10123456789ABCDEF0123456789abcdef", BanCaCredentialKind.Invalid, "")]
    [InlineData("bc10123456789abcdef0123456789abcde", BanCaCredentialKind.Invalid, "")]
    [InlineData("ws_abcdefghijklmnopqrstuv", BanCaCredentialKind.Invalid, "")]
    [InlineData("%7C5%7C1%7C1%7C1", BanCaCredentialKind.Invalid, "")]
    [InlineData("", BanCaCredentialKind.Invalid, "")]
    [InlineData(null, BanCaCredentialKind.Invalid, "")]
    public void A_subprotocol_says_lobby_or_desk(string? subprotocol, BanCaCredentialKind kind, string value)
    {
        var credential = BanCaCredential.Read(subprotocol);

        Assert.Equal(kind, credential.Kind);
        Assert.Equal(value, credential.Value ?? string.Empty);
    }

    [Fact]
    public void A_new_ticket_is_a_desk_credential_and_only_its_hash_is_kept()
    {
        var ticket = BanCaCredential.NewTicket();

        Assert.Equal(BanCaCredentialKind.Desk, BanCaCredential.Read(ticket).Kind);
        Assert.NotEqual(ticket, BanCaCredential.NewTicket());
        Assert.Equal(32, BanCaCredential.HashOf(ticket).Length);
        Assert.Equal(BanCaCredential.HashOf(ticket), BanCaCredential.HashOf(ticket));
    }

    /// <summary>§2.2: msgpack-lite sends every number outside int32, and every fraction, as float64 (msgpack.min.js:1125).</summary>
    [Fact]
    public void A_whole_float64_is_an_integer_and_a_fraction_is_not()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteMapHeader(2);
        writer.Write("requestId");
        writer.Write(2005);
        writer.Write("content");
        writer.WriteMapHeader(4);
        writer.Write("bid");
        writer.Write(1_762_500_000_123d);
        writer.Write("bmul");
        writer.Write(100);
        writer.Write("ag");
        writer.Write(37.5d);
        writer.Write("kind");
        writer.Write("1");
        writer.Flush();
        var frame = WireCodec.DecodeMessagePack(buffer.WrittenMemory);

        var request = BanCaRequest.Of(frame)!;

        Assert.Equal(2005, request.RequestId);
        Assert.Equal(1_762_500_000_123L, request.Whole("bid"));
        Assert.Equal(100L, request.Whole("bmul"));
        Assert.Null(request.Whole("ag"));
        Assert.Null(request.Whole("kind"));
        Assert.Equal("1", request.Text("kind"));
        Assert.Null(request.Text("bmul"));
    }

    [Fact]
    public void A_frame_without_an_integer_id_or_with_a_content_that_is_no_map_is_no_frame()
    {
        Assert.Null(BanCaRequest.Of(JsonNode.Parse("""{"content":{}}""")));
        Assert.Null(BanCaRequest.Of(JsonNode.Parse("""{"requestId":"1031","content":{}}""")));
        Assert.Null(BanCaRequest.Of(JsonNode.Parse("""{"requestId":1031.5,"content":{}}""")));
        Assert.Null(BanCaRequest.Of(JsonNode.Parse("""{"requestId":1031,"content":[1]}""")));
        Assert.Null(BanCaRequest.Of(JsonNode.Parse("""[1031,{}]""")));
        Assert.Equal(new BanCaRequest(1010, null), BanCaRequest.Of(JsonNode.Parse("""{"requestId":1010,"content":null}""")));
        Assert.Equal(1031, BanCaRequest.Of(JsonNode.Parse("""{"requestId":1031,"content":{"promC":"","lang":"en"}}"""))!.RequestId);
    }

    private static string RoundTrip(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 1_000)!.ToJsonString();
}
