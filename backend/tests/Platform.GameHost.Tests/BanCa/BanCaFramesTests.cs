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

        // A jackpot's notice (docs §12.3): typ 1, the winner's name, the boss's kind, the amount; 2033 the room's jackpot.
        Assert.Equal(
            """{"requestId":1008,"content":{"typ":1,"data":["Teo",64,50000000]}}""",
            RoundTrip(BanCaFrames.JackpotNotice(BanCaWire.LobbyNotify, "Teo", 64, 50_000_000)));
        Assert.Equal(
            """{"requestId":2036,"content":{"typ":1,"data":["Teo",32,7]}}""",
            RoundTrip(BanCaFrames.JackpotNotice(BanCaWire.GameNotify, "Teo", 32, 7)));
        Assert.Equal("""{"requestId":2033,"content":{"am":50000010}}""", RoundTrip(BanCaFrames.RoomJackpot(50_000_010)));

        // The dragon (docs §10.1): 2044 empty; 2042 an array of each seat's total; 2043 r always an array, staId only when it popped.
        Assert.Equal("""{"requestId":2044,"content":{}}""", RoundTrip(BanCaFrames.DragonWarning()));
        Assert.Equal("""{"requestId":2042,"content":[{"staId":0,"dgbtyp":3},{"staId":2,"dgbtyp":1}]}""", RoundTrip(BanCaFrames.DragonBalls([(0, 3), (2, 1)])));
        Assert.Equal(
            """{"requestId":2043,"content":{"w":true,"staId":1,"r":[{"staId":0,"wam":48000,"dgbtyp":1},{"staId":1,"wam":50000000,"dgbtyp":6}]}}""",
            RoundTrip(BanCaFrames.DragonEnd(1, [(0, 48_000, 1), (1, 50_000_000, 6)])));
        Assert.Equal("""{"requestId":2043,"content":{"w":false,"r":[]}}""", RoundTrip(BanCaFrames.DragonEnd(null, [])));

        // The golden frog (docs §11): 2042 an object, lf only with the roar; 2043 r and skInf objects; the gun's 2057, 2056.
        Assert.Equal(
            """{"requestId":2042,"content":{"staId":1,"stt":2,"iid":0,"grw":15000,"bmul":1000,"lf":[{"fid":101,"grw":5000},{"fid":102,"grw":10000}]}}""",
            RoundTrip(BanCaFrames.FrogAward(1, 2, 0, 15_000, 1_000, [(101, 5_000), (102, 10_000)])));
        Assert.Equal("""{"requestId":2042,"content":{"staId":0,"stt":4,"iid":2,"grw":140000,"bmul":1000}}""", RoundTrip(BanCaFrames.FrogAward(0, 4, 2, 140_000, 1_000, null)));
        Assert.Equal(
            """{"requestId":2043,"content":{"w":true,"r":{"staId":3,"wam":50000000,"iids":[],"skInf":{"sid":64,"br":100,"bmul":1000,"ttl":1762500300000}}}}""",
            RoundTrip(BanCaFrames.FrogPopped(3, 50_000_000, 100, 1_000, 1_762_500_300_000)));
        Assert.Equal("""{"requestId":2043,"content":{"w":false}}""", RoundTrip(BanCaFrames.FrogGone()));
        Assert.Equal("""{"requestId":2057,"content":{"sid":64,"ttl":1762500300000}}""", RoundTrip(BanCaFrames.FrogGunTime(1_762_500_300_000)));
        Assert.Equal("""{"requestId":2056,"content":{"staId":2,"grw":0}}""", RoundTrip(BanCaFrames.FrogGunGone(2)));

        // A free bullet's catch: its shooter's copy with the gun's count and multiplier, the others' without.
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":9,"staId":0,"grw":16000,"bmul":1000,"wl":77,"skInf":{"sid":64,"br":97},"mulier":2}}""",
            RoundTrip(BanCaFrames.CannonCaught(0, 9, 16_000, 1_000, 77, (97, 2))));
        Assert.Equal("""{"requestId":2007,"content":{"fid":9,"staId":0,"grw":16000,"bmul":1000,"wl":77}}""", RoundTrip(BanCaFrames.CannonCaught(0, 9, 16_000, 1_000, 77, null)));
        Assert.Equal(
            """{"requestId":2005,"content":{"staId":1,"ag":30,"bmul":1000,"lfid":-1,"bid":5,"fty":0,"sid":64}}""",
            RoundTrip(BanCaFrames.Fire(1, 30, 1_000, -1, 5, 0, BanCaWire.FrogGunSkill)));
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

    /// <summary>
    /// The special fish's frames (docs §7.2, §9; plan step G), whole, through the codec: 2007 with <c>lf</c> for the king and the
    /// leaders (FishManager1993.ts:102-108) and <c>sid</c> 1 for the squid (gfBaseFish.ts:176-206); 2014 for the laser (with its
    /// angle) and the bomb (gfEffectLayer.ts:155-174); 2055 (LeaderFish1993.ts:155-201); the king's <c>po</c>/<c>lvl</c> in 2006;
    /// a held laser as <c>skInf</c> (gfGunSkillController.ts:290-302).
    /// </summary>
    [Fact]
    public void The_special_fishs_frames_are_spelled_as_the_client_reads_them()
    {
        Assert.Equal((2014, 2055, 1, 5), (BanCaWire.GameSkill, BanCaWire.GameKingPayout, BanCaWire.LaserSkill, BanCaWire.BombSkill));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":40001,"staId":2,"grw":5300,"bmul":100,"wl":99000,"lf":[{"fid":39993,"grw":1800},{"fid":39994,"grw":1800}]}}""",
            RoundTrip(BanCaFrames.Caught(2, 40_001, 5_300, 100, 99_000, [(39_993, 1_800), (39_994, 1_800)], null)));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":90001,"staId":0,"grw":400,"bmul":100,"wl":1000,"lf":[]}}""",
            RoundTrip(BanCaFrames.Caught(0, 90_001, 400, 100, 1_000, [], null)));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":12,"staId":1,"grw":25000,"bmul":500,"wl":7000,"sid":1}}""",
            RoundTrip(BanCaFrames.Caught(1, 12, 25_000, 500, 7_000, null, BanCaWire.LaserSkill)));
        Assert.Equal(
            """{"requestId":2014,"content":{"sid":1,"staId":1,"lf":[{"fid":31,"grw":50000}],"ttr":50000,"bmul":500,"wl":57000,"ag":-35.5}}""",
            RoundTrip(BanCaFrames.Skill(1, BanCaWire.LaserSkill, -35.5, [(31, 50_000)], 50_000, 500, 57_000)));
        Assert.Equal(
            """{"requestId":2014,"content":{"sid":5,"staId":3,"lf":[],"ttr":0,"bmul":100,"wl":200}}""",
            RoundTrip(BanCaFrames.Skill(3, BanCaWire.BombSkill, null, [], 0, 100, 200)));
        Assert.Equal("""{"requestId":2055,"content":{"fid":40001,"po":151,"lvl":3}}""", RoundTrip(BanCaFrames.KingPayout(40_001, 151, 3)));
        Assert.Equal(
            """{"requestId":2006,"content":[{"fid":40001,"fkd":911,"bt":5,"pos":[{"x":1,"y":2},{"x":3,"y":4}],"tf":0,"etf":0,"po":50,"lvl":1}]}""",
            RoundTrip(BanCaFrames.CreateFish([new BanCaFishShown(40_001, 911, 5, [(1, 2), (3, 4)]) { King = (50, 1) }])));
        Assert.Equal(
            """{"requestId":2003,"content":{"staId":1,"uid":9,"nn":"shooter","av":"avatar_01","wl":10,"bmul":100,"skInf":[{"sid":1,"br":1,"bmul":500}]}}""",
            RoundTrip(BanCaFrames.PlayerEnter(new BanCaSeatShown(1, 9, "shooter", "avatar_01", 10, 100) { LaserBet = 500 })));
    }

    private static string RoundTrip(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 1_000)!.ToJsonString();
}
