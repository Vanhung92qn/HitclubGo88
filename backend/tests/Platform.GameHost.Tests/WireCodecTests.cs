using System.Text;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// Golden frames, byte for byte in MessagePack and character for character in JSON: the names the client reads
/// (<c>As</c>, <c>dn</c>, <c>bcm</c>…) and the encodings @msgpack/msgpack decodes into the types it expects. The expected
/// bytes are written out from the MessagePack spec, not produced by the encoder under test.
/// </summary>
public sealed class WireCodecTests
{
    [Fact]
    public void Short_frames_have_their_exact_messagepack_bytes()
    {
        Assert.Equal("92-01-C3", Hex(ServerFrames.LogInSucceeded()));
        Assert.Equal("93-02-C3-00", Hex(ServerFrames.LoggedOut(0)));
        Assert.Equal("92-06-07", Hex(ServerFrames.Pong(7)));
        // [1, false, 0, "", "", "x"]: index 5 is the text the error popup shows.
        Assert.Equal("96-01-C2-00-A0-A0-A1-78", Hex(ServerFrames.LogInFailed("x")));
    }

    [Fact]
    public void User_info_spells_every_name_the_lobby_reads_in_both_codecs()
    {
        var frame = ServerFrames.UserInfo(7, "abcdef", 10_000_000, 0, Avatars.UrlFor(7));

        Assert.Equal(
            """[5,{"cmd":100,"As":{"gold":10000000,"safe":0},"id":7,"dn":"abcdef","uid":"7","ph":"","em":"","a":"/rs/static/avatar/avatar_08.png","vba":0}]""",
            Encoding.UTF8.GetString(WireCodec.EncodeJson(frame)));
        Assert.Equal(
            "92-05-89-"
            + "A3-63-6D-64-64-"                                   // "cmd": 100
            + "A2-41-73-82-A4-67-6F-6C-64-CE-00-98-96-80-A4-73-61-66-65-00-" // "As": {"gold": 10000000 (uint32), "safe": 0}
            + "A2-69-64-07-"                                      // "id": 7
            + "A2-64-6E-A6-61-62-63-64-65-66-"                    // "dn": "abcdef"
            + "A3-75-69-64-A1-37-"                                // "uid": "7"
            + "A2-70-68-A0-"                                      // "ph": ""
            + "A2-65-6D-A0-"                                      // "em": "" (client patch #64)
            + "A1-61-BF-" + Hex(Encoding.UTF8.GetBytes("/rs/static/avatar/avatar_08.png")) + "-" // "a": str (31 bytes, fixstr)
            + "A3-76-62-61-00",                                   // "vba": 0
            Hex(frame));
    }

    [Fact]
    public void News_and_refresh_money_spell_their_names()
    {
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", Json(ServerFrames.MessagesAndNews(0, [], 0)));
        Assert.Equal("""[5,{"cmd":104,"ur":2,"bcm":["a","b"],"na":1}]""", Json(ServerFrames.MessagesAndNews(2, ["a", "b"], 1)));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":5,"safe":6}}]""", Json(ServerFrames.RefreshMoney(5, 6)));
    }

    // ---- Every frame of P4, in both codecs (docs/THIET-KE-P4.md §4.6, V2) ----

    [Fact]
    public void The_table_list_spells_every_key_of_a_row_with_mMBI_and_MMBI_apart_in_both_codecs()
    {
        // One fake row with every key the client reads (TableListView.ts:304-308): P6 sends real ones, the keys are pinned now.
        var frame = ServerFrames.TableList(
        [
            new TableRow(
                Inc: 0, GameId: 6, RoomId: 1001, Bet: 1000, ServerId: 2, MaxUsers: 4, UserCount: 3, MinMoney: 10_000, MinBuyIn: 20_000,
                MaxBuyIn: 200_000, HasPassword: true, IsBigTable: false, new ChanModes(GameMode: 1, ChickyMode: 0)),
        ]);

        Assert.Equal(
            """[5,{"cmd":300,"rs":[{"inc":0,"gid":6,"rid":1001,"b":1000,"sid":2,"Mu":4,"uC":3,"mM":10000,"mMBI":20000,"MMBI":200000,"hpwd":true,"hg":false,"rMt":{"gM":1,"ckM":0}}]}]""",
            Json(frame));
        Assert.Equal(
            "92-05-82-"
            + "A3-63-6D-64-CD-01-2C-"                    // "cmd": 300 (uint16)
            + "A2-72-73-91-8D-"                          // "rs": [ one map of 13 keys
            + "A3-69-6E-63-00-"                          // "inc": 0
            + "A3-67-69-64-06-"                          // "gid": 6
            + "A3-72-69-64-CD-03-E9-"                    // "rid": 1001
            + "A1-62-CD-03-E8-"                          // "b": 1000
            + "A3-73-69-64-02-"                          // "sid": 2
            + "A2-4D-75-04-"                             // "Mu": 4
            + "A2-75-43-03-"                             // "uC": 3
            + "A2-6D-4D-CD-27-10-"                       // "mM": 10000
            + "A4-6D-4D-42-49-CD-4E-20-"                 // "mMBI": 20000, the smallest buy-in
            + "A4-4D-4D-42-49-CE-00-03-0D-40-"           // "MMBI": 200000 (uint32), the largest
            + "A4-68-70-77-64-C3-"                       // "hpwd": true
            + "A2-68-67-C2-"                             // "hg": false
            + "A3-72-4D-74-82-A2-67-4D-01-A3-63-6B-4D-00", // "rMt": {"gM": 1, "ckM": 0}
            Hex(frame));
        // What P4 sends: no row, rs all the same (C13).
        Assert.Equal("""[5,{"cmd":300,"rs":[]}]""", Json(ServerFrames.TableList([])));
        Assert.Equal("92-05-82-A3-63-6D-64-CD-01-2C-A2-72-73-90", Hex(ServerFrames.TableList([])));
    }

    [Theory]
    [InlineData(307, "CD-01-33")]
    [InlineData(308, "CD-01-34")]
    [InlineData(313, "CD-01-39")]
    public void A_request_for_a_table_is_answered_with_d3_f_and_no_ri_in_both_codecs(long command, string packedCommand)
    {
        var frame = ServerFrames.NoTable(command, ZoneCommands.NoTableYetMessage);

        // C14: no ri, so the overlay comes down and mgs shows. Outside ASCII, the JSON codec escapes as \uXXXX.
        Assert.Equal($$"""[5,{"cmd":{{command}},"mgs":"Ch\u01B0a c\u00F3 b\u00E0n ch\u01A1i cho game n\u00E0y."}]""", Json(frame));
        Assert.Equal("92-05-82-A3-63-6D-64-" + packedCommand + "-A3-6D-67-73-" + Str("Chưa có bàn chơi cho game này."), Hex(frame));
    }

    [Fact]
    public void The_balance_push_carries_both_balances_in_both_codecs()
    {
        var frame = ServerFrames.RefreshMoney(600, 400);

        // C12: As always, with gold AND safe. The push and the answer to cmd 310 are the same frame.
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":600,"safe":400}}]""", Json(frame));
        Assert.Equal(
            "92-05-82-A3-63-6D-64-CD-01-36-"                                  // "cmd": 310
            + "A2-41-73-82-A4-67-6F-6C-64-CD-02-58-A4-73-61-66-65-CD-01-90", // "As": {"gold": 600, "safe": 400}
            Hex(frame));
    }

    [Fact]
    public void The_ticker_is_an_array_of_strings_in_both_codecs_even_empty()
    {
        var frame = ServerFrames.MessagesAndNews(0, ["Chào mừng"], 0);

        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Ch\u00E0o m\u1EEBng"],"na":0}]""", Json(frame));
        Assert.Equal("92-05-84-A3-63-6D-64-68-A2-75-72-00-A3-62-63-6D-91-" + Str("Chào mừng") + "-A2-6E-61-00", Hex(frame));
        // FloatStringCmp.ts:35-80 reads .length: an empty ticker is an empty array.
        Assert.Equal("92-05-84-A3-63-6D-64-68-A2-75-72-00-A3-62-63-6D-90-A2-6E-61-00", Hex(ServerFrames.MessagesAndNews(0, [], 0)));
    }

    [Theory]
    [InlineData(0, "93-02-C3-00")]   // signed out elsewhere, past its time: silent
    [InlineData(1, "93-02-C3-01")]   // removed from the system: a replayed refresh token, a lock
    [InlineData(4, "93-02-C3-04")]   // signed in on another device
    public void A_kick_is_a_logout_with_its_reason_in_both_codecs(long reason, string packed)
    {
        Assert.Equal($"[2,true,{reason}]", Json(ServerFrames.LoggedOut(reason)));
        Assert.Equal(packed, Hex(ServerFrames.LoggedOut(reason)));
    }

    [Theory]
    [InlineData(LoginEnd.Replaced, "Tài khoản đã đăng nhập trên thiết bị khác.")]                                       // D3-a
    [InlineData(LoginEnd.SignedOut, "Bạn đã đăng xuất. Vui lòng đăng nhập lại.")]                                        // D3-b
    [InlineData(LoginEnd.RefreshTokenReplayed, "Phiên đăng nhập đã bị thu hồi để bảo vệ tài khoản. Vui lòng đăng nhập lại.")] // D3-c
    [InlineData(LoginEnd.Locked, "Tài khoản đã bị khoá.")]                                                               // D3-d
    [InlineData(LoginEnd.Expired, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]                                // D3-e
    [InlineData(LoginEnd.Idle, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]
    [InlineData(LoginEnd.Unknown, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.")]
    [InlineData(LoginEnd.Maintenance, "Phiên đăng nhập đã kết thúc do bảo trì hệ thống. Vui lòng đăng nhập lại sau.")]   // V561
    public void A_refused_login_says_why_at_index_5_in_both_codecs(LoginEnd end, string text)
    {
        var frame = ServerFrames.LogInFailed(IdentityMessages.WhyLoginEnded(end));

        Assert.Equal($"""[1,false,0,"","","{Escaped(text)}"]""", Json(frame));
        Assert.Equal("96-01-C2-00-A0-A0-" + Str(text), Hex(frame));
    }

    [Fact]
    public void Integers_take_their_smallest_form_up_to_the_largest_javascript_safe_integer_and_no_further()
    {
        Assert.Equal("92-06-FF", Hex(ServerFrames.Pong(-1)));
        Assert.Equal("92-06-CC-80", Hex(ServerFrames.Pong(128)));
        Assert.Equal("92-06-CF-00-1F-FF-FF-FF-FF-FF-FF", Hex(ServerFrames.Pong(9_007_199_254_740_991)));
        Assert.Throws<InvalidOperationException>(() => WireCodec.EncodeMessagePack(ServerFrames.Pong(9_007_199_254_740_992)));
        // Both codecs hold the rule: a JSON-mode client reads numbers as doubles just the same.
        Assert.Equal("[6,9007199254740991]", Json(ServerFrames.Pong(9_007_199_254_740_991)));
        Assert.Throws<InvalidOperationException>(() => WireCodec.EncodeJson(ServerFrames.Pong(-9_007_199_254_740_992)));
    }

    [Fact]
    public void Client_frames_decode_from_both_codecs_into_the_same_tree()
    {
        // [7, "Simms", 2, 0] as @msgpack/msgpack writes it: fixarray, fixints, fixstr.
        var ping = WireCodec.DecodeMessagePack(Bytes("94-07-A5-53-69-6D-6D-73-02-00"));
        // [1, "Simms", "", "", {"signature": "sg_x"}]
        var logIn = WireCodec.DecodeMessagePack(Bytes("95-01-A5-53-69-6D-6D-73-A0-A0-81-A9-73-69-67-6E-61-74-75-72-65-A4-73-67-5F-78"));

        Assert.Equal("""[7,"Simms",2,0]""", ping!.ToJsonString());
        Assert.Equal("""[1,"Simms","","",{"signature":"sg_x"}]""", logIn!.ToJsonString());
        Assert.Equal(logIn.ToJsonString(), WireCodec.DecodeJson(Encoding.UTF8.GetBytes("""[1,"Simms","","",{"signature":"sg_x"}]"""))!.ToJsonString());
    }

    [Theory]
    [InlineData("C4-01-00")]                        // bin
    [InlineData("D4-01-00")]                        // fixext 1
    [InlineData("81-01-01")]                        // map with an integer key
    [InlineData("92-01-C3-00")]                     // trailing bytes after the value
    [InlineData("CF-FF-FF-FF-FF-FF-FF-FF-FF")]      // uint64 above long.MaxValue
    [InlineData("92-01")]                           // truncated
    [InlineData("CF-00-20-00-00-00-00-00-00")]      // uint64 2^53: beyond what JavaScript holds exactly
    [InlineData("D3-FF-E0-00-00-00-00-00-00")]      // int64 -2^53
    [InlineData("CB-7F-F8-00-00-00-00-00-00")]      // float64 NaN
    [InlineData("CB-7F-F0-00-00-00-00-00-00")]      // float64 +Infinity
    [InlineData("CA-FF-80-00-00")]                  // float32 -Infinity
    [InlineData("82-A1-61-01-A1-61-02")]            // {"a": 1, "a": 2}: a key twice
    public void Anything_the_client_cannot_send_is_refused(string hex)
    {
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(Bytes(hex)));
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")]               // a key twice: reading it threw out of the endpoint (review round 1)
    [InlineData("[9007199254740992]")]              // 2^53
    [InlineData("[-9007199254740992]")]
    [InlineData("[1e300]")]
    public void Json_the_client_cannot_send_is_refused(string json)
    {
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void The_largest_safe_integers_still_decode_in_both_codecs()
    {
        Assert.Equal("9007199254740991", WireCodec.DecodeMessagePack(Bytes("CF-00-1F-FF-FF-FF-FF-FF-FF"))!.ToJsonString());
        Assert.Equal("-9007199254740991", WireCodec.DecodeMessagePack(Bytes("D3-FF-E0-00-00-00-00-00-01"))!.ToJsonString());
        Assert.Equal(
            "[9007199254740991,-9007199254740991,1.5]",
            WireCodec.DecodeJson(Encoding.UTF8.GetBytes("[9007199254740991,-9007199254740991,1.5]"))!.ToJsonString());
    }

    [Fact]
    public void A_frame_of_more_than_64_values_is_refused_in_both_codecs_however_they_nest()
    {
        // An array of N zeros holds N + 1 values; a map of N pairs too (keys are not counted).
        Assert.Equal(63, WireCodec.DecodeJson(JsonArrayOf(63))!.AsArray().Count);
        Assert.Equal(63, WireCodec.DecodeJson(JsonMapOf(63))!.AsObject().Count);
        Assert.Equal(63, WireCodec.DecodeMessagePack(PackArrayOf(63))!.AsArray().Count);
        Assert.Equal(63, WireCodec.DecodeMessagePack(PackMapOf(63))!.AsObject().Count);
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(JsonArrayOf(64)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(JsonMapOf(64)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(PackArrayOf(64)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(PackMapOf(64)));
        // Spread over many small containers: 33 arrays of one zero = 67 values (round 1 counted only per container).
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(Encoding.UTF8.GetBytes("[" + string.Join(',', Enumerable.Repeat("[0]", 33)) + "]")));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack((byte[])[0xDC, 0x00, 33, .. Enumerable.Repeat(new byte[] { 0x91, 0x00 }, 33).SelectMany(b => b)]));
    }

    [Fact]
    public void A_reader_of_the_servers_frames_is_given_its_own_limit_on_values_and_every_other_rule_stays()
    {
        // The load generator reads what the server sends, and a Tài Xỉu snapshot holds some 600 values. An array of N
        // zeros holds N + 1.
        Assert.Equal(599, WireCodec.DecodeJson(JsonArrayOf(599), maxNodes: 600)!.AsArray().Count);
        Assert.Equal(599, WireCodec.DecodeMessagePack(PackArrayOf(599), maxNodes: 600)!.AsArray().Count);
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(JsonArrayOf(600), maxNodes: 600));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(PackArrayOf(600), maxNodes: 600));
        // Depth, a key twice, the bytes left over: as for a client's frame.
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(Encoding.UTF8.GetBytes(new string('[', 17) + "0" + new string(']', 17)), maxNodes: 600));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack((byte[])[.. Enumerable.Repeat((byte)0x91, 17), 0x00], maxNodes: 600));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson("""[1,{"a":1,"a":2}]"""u8.ToArray(), maxNodes: 600));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack((byte[])[0x91, 0x00, 0x00], maxNodes: 600));
    }

    [Theory]
    [InlineData("""[7,"\uD800",1,0]""")]           // a lone high surrogate in a value
    [InlineData("""[7,"Simms",1,{"\uDC00":1}]""")] // a lone low surrogate in a key
    [InlineData("""[7,"\uDC00\uD800",1,0]""")]    // a pair in the wrong order
    public void Json_strings_that_are_not_valid_utf16_are_refused(string json)
    {
        // Read lazily from the node tree, these threw InvalidOperationException out of the endpoint (review round 2).
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Json_bytes_that_are_not_utf8_are_refused()
    {
        // ["X(" with X = C3 28: a two-byte lead followed by an ASCII byte.
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(new byte[] { 0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D }));
    }

    [Fact]
    public void A_messagepack_float_beyond_the_javascript_safe_range_is_refused_like_json()
    {
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(PackDouble(1e300)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(PackDouble(-9_007_199_254_740_992.0)));
        Assert.Equal("1.5", WireCodec.DecodeMessagePack(PackDouble(1.5))!.ToJsonString());
    }

    [Fact]
    public void Sixteen_levels_of_nesting_are_accepted_and_seventeen_refused_in_both_codecs()
    {
        // The contract's number, written out; MessagePack let one level more in before review round 3.
        static byte[] Json(int levels) => Encoding.UTF8.GetBytes(new string('[', levels) + "0" + new string(']', levels));
        static byte[] Pack(int levels) => [.. Enumerable.Repeat((byte)0x91, levels), 0x00];

        Assert.NotNull(WireCodec.DecodeJson(Json(16)));
        Assert.NotNull(WireCodec.DecodeMessagePack(Pack(16)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeJson(Json(17)));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(Pack(17)));
    }

    [Fact]
    public void A_messagepack_string_that_is_not_utf8_is_refused_like_json()
    {
        // fixstr of 2 bytes C3 28: a two-byte lead followed by an ASCII byte. Decoded leniently it became U+FFFD.
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(Bytes("92-07-A2-C3-28")));
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeMessagePack(Bytes("81-A2-C3-28-00")));
    }

    // float 64 (CB), big-endian.
    private static byte[] PackDouble(double value)
    {
        var bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }

        return [0xCB, .. bytes];
    }

    private static byte[] JsonArrayOf(int count) => Encoding.UTF8.GetBytes("[" + string.Join(',', Enumerable.Repeat("0", count)) + "]");

    private static byte[] JsonMapOf(int count) =>
        Encoding.UTF8.GetBytes("{" + string.Join(',', Enumerable.Range(0, count).Select(i => $"\"k{i}\":0")) + "}");

    // array 16 (DC) of zeros; map 16 (DE) of "k" + one distinct character -> 0.
    private static byte[] PackArrayOf(int count) => [0xDC, (byte)(count >> 8), (byte)count, .. new byte[count]];

    private static byte[] PackMapOf(int count) =>
        [0xDE, (byte)(count >> 8), (byte)count, .. Enumerable.Range(0, count).SelectMany(i => new byte[] { 0xA2, (byte)'k', (byte)('0' + i), 0x00 })];

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    /// <summary>
    /// A MessagePack str, from the spec: fixstr up to 31 bytes, str 8 up to 255, else str 16 — then the UTF-8 bytes.
    /// </summary>
    private static string Str(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        byte[] head = bytes.Length switch
        {
            <= 31 => [(byte)(0xA0 | bytes.Length)],
            <= 0xFF => [0xD9, (byte)bytes.Length],
            _ => [0xDA, (byte)(bytes.Length >> 8), (byte)bytes.Length],
        };
        return Hex([.. head, .. bytes]);
    }

    /// <summary>Text as the JSON codec writes it inside quotes: every character outside ASCII as \uXXXX (none of these needs more).</summary>
    private static string Escaped(string text) => string.Concat(text.Select(c => c < 0x80 ? c.ToString() : $"\\u{(int)c:X4}"));

    private static string Hex(JsonArray frame) => Hex(WireCodec.EncodeMessagePack(frame));

    private static string Hex(byte[] bytes) => BitConverter.ToString(bytes);

    private static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace("-", "", StringComparison.Ordinal));
}
