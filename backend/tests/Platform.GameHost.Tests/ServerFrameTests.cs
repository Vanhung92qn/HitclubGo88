using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.LoadGen;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator's shortcut for the frames the server sends (Platform.LoadGen.ServerFrame) against the strict codec
/// it stands in for: it reads every frame the host sends around Tài Xỉu without building a tree, says of it exactly what
/// the decoded frame says, and never reads a frame the strict decoder would refuse or read otherwise.
/// </summary>
public sealed class ServerFrameTests
{
    /// <summary>The generator reads the server's frames with the decoder's limit raised to a frame's size (SimmsSocket).</summary>
    private const int ServerFrameValues = 64 * 1024;

    public static TheoryData<bool> Codecs => [true, false];

    /// <summary>A snapshot as a host sends it once the game has run a while: 100 results, 15 chat lines, the player's own bet.</summary>
    private static readonly JsonArray FullSnapshot = TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(
        Sid: 4_217,
        TaiXiuPhase.Betting,
        RemainingMilliseconds: 31_500,
        BettingMilliseconds: 50_000,
        PayingMilliseconds: 15_000,
        [.. Enumerable.Range(0, 100).Select(i => new TaiXiuPastResult(4_117 + i, 1 + (i % 6), 1 + (i * 7 % 6), 1 + (i * 11 % 6)))],
        new TaiXiuSideTotals(1_250_000, 37),
        new TaiXiuSideTotals(980_000, 41),
        new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 20_000),
        [.. Enumerable.Range(0, 15).Select(i => new TaiXiuChatLine($"người chơi {i}", "Chúc cả nhà may mắn " + i))]));

    /// <summary>Every frame the host sends a logged-in socket around Tài Xỉu, and the lobby's balance.</summary>
    private static JsonArray[] HostFrames() =>
    [
        TaiXiuClassicFrames.NewRound(4_217),
        TaiXiuClassicFrames.Result(2, 5, 6),
        TaiXiuClassicFrames.SettlementForBettor(returned: 39_600, refund: 0, stake: 20_000, matched: 980_000),
        TaiXiuClassicFrames.SettlementForWatcher(matched: 980_000),
        TaiXiuClassicFrames.Totals(new TaiXiuSideTotals(1_250_000, 37), new TaiXiuSideTotals(980_000, 41)),
        TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Xiu, playerSideStake: 20_000, sideStake: 1_000_000, sidePlayers: 42),
        TaiXiuClassicFrames.Chat("ldabc0000001", "load 12"),
        TaiXiuClassicFrames.Chat("người chơi", "Chúc cả nhà may mắn"),
        TaiXiuClassicFrames.Error(TaiXiuMessages.BettingClosed),
        TaiXiuClassicFrames.Error(TaiXiuMessages.Voided(4_216)),
        TaiXiuClassicFrames.Error(TaiXiuMessages.ChatTooFast),
        TaiXiuClassicFrames.SessionNotEnded(),
        TaiXiuClassicFrames.BetHistory([new TaiXiuHistoryItem(4_216, TaiXiuClassicWire.Tai, 1, 2, 3, 20_000, 0, 39_600, 1_760_000_000_000)]),
        ServerFrames.RefreshMoney(gold: 9_980_000, safe: 0),
        ServerFrames.MessagesAndNews(unread: 0, ["một dòng tin"], newNews: 0),
        FullSnapshot,
    ];

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Every_frame_the_host_sends_is_read_off_its_bytes_and_says_what_the_decoded_frame_says(bool binary)
    {
        foreach (var frame in HostFrames())
        {
            var bytes = Encode(frame, binary);

            Assert.True(ServerFrame.TryRead(bytes, binary, out var read), $"left to the decoder: {Show(bytes, binary)}");
            Assert.True(ServerFrame.TryRead(Decode(bytes, binary), out var decoded));
            Assert.Equal(decoded, read);
        }
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void A_frame_says_its_cmd_the_round_it_names_where_a_snapshot_finds_it_and_the_words_of_an_error_only(bool binary)
    {
        Assert.Equal(new ServerFrame(TaiXiuClassicWire.NewRound, 4_217, null, null, null, null), Read(TaiXiuClassicFrames.NewRound(4_217), binary));
        Assert.Equal(new ServerFrame(TaiXiuClassicWire.Totals, null, null, null, null, null), Read(HostFrames()[4], binary));
        // cmd 310 REFRESH_MONEY: the lobby's balance, an answer or a push — and the gold it carries.
        Assert.Equal(new ServerFrame(310, null, null, null, null, null, Gold: 1), Read(ServerFrames.RefreshMoney(1, 2), binary));
        Assert.Equal(
            new ServerFrame(TaiXiuClassicWire.Subscribe, 4_217, (long)TaiXiuPhase.Betting, 31_500, 50_000, null),
            Read(FullSnapshot, binary));
        Assert.Equal(
            new ServerFrame(TaiXiuClassicWire.Error, null, null, null, null, TaiXiuMessages.BettingClosed),
            Read(TaiXiuClassicFrames.Error(TaiXiuMessages.BettingClosed), binary));
        // A chat line's own mgs is nobody's to read: no string is made of it, at 10,000 sockets a line.
        Assert.Equal(new ServerFrame(TaiXiuClassicWire.Chat, null, null, null, null, null), Read(TaiXiuClassicFrames.Chat("ldabc0000001", "load 12"), binary));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Reading_the_narrators_frames_allocates_nothing(bool binary)
    {
        // The frames every watching socket gets, the totals several times a second: through the node tree each cost a
        // kilobyte of garbage, 10,000 sockets wide.
        foreach (var frame in new[] { HostFrames()[4], TaiXiuClassicFrames.NewRound(4_217), TaiXiuClassicFrames.Result(2, 5, 6), TaiXiuClassicFrames.SettlementForWatcher(980_000),
                                      TaiXiuClassicFrames.Chat("ldabc0000001", "load 12"), ServerFrames.RefreshMoney(9_980_000, 0) })
        {
            var bytes = Encode(frame, binary);
            Assert.True(ServerFrame.TryRead(bytes, binary, out _));

            Assert.Equal(0, BytesPerCall(() => ServerFrame.TryRead(bytes, binary, out _)));
        }

        // A snapshot — some 600 values, once a login: nothing in MessagePack; in JSON only the strings the server escaped
        // (whatever is not ASCII: the 15 chat lines here), each read once to make sure of it. Its tree is 50 KB.
        var snapshot = Encode(FullSnapshot, binary);
        Assert.True(ServerFrame.TryRead(snapshot, binary, out _));
        var perSnapshot = BytesPerCall(() => ServerFrame.TryRead(snapshot, binary, out _));
        Assert.True(binary ? perSnapshot == 0 : perSnapshot < 4_096, $"{perSnapshot} bytes per snapshot");
    }

    /// <summary>
    /// The gold of the balances a frame carries (As.gold: cmd 310, cmd 100), wherever it stands among its keys — and none
    /// when the balances have none. The run compares it with the gold of a lobby's first login (review B-3).
    /// </summary>
    [Theory]
    [MemberData(nameof(Codecs))]
    public void The_gold_of_the_balances_a_frame_carries_is_read_off_its_bytes_as_the_decoded_frame_says_it(bool binary)
    {
        JsonArray Balances(JsonObject balances) => [5, new JsonObject { ["As"] = balances, ["cmd"] = 310 }];
        foreach (var (frame, gold) in new (JsonArray, long?)[]
                 {
                     (ServerFrames.RefreshMoney(gold: 9_980_000, safe: 0), 9_980_000),
                     (Balances(new JsonObject { ["safe"] = 5, ["vip"] = new JsonArray(1, new JsonObject { ["x"] = 2 }), ["gold"] = 7 }), 7),
                     (Balances(new JsonObject { ["gold"] = 0 }), 0),
                     (Balances(new JsonObject { ["safe"] = 5 }), null),
                     (Balances([]), null),
                 })
        {
            var bytes = Encode(frame, binary);

            Assert.True(ServerFrame.TryRead(bytes, binary, out var read), $"left to the decoder: {Show(bytes, binary)}");
            Assert.True(ServerFrame.TryRead(Decode(bytes, binary), out var decoded));
            Assert.Equal(decoded, read);
            Assert.Equal((310L, gold), (read.Cmd, read.Gold));
        }
    }

    [Theory]
    // Accepted by the strict decoder, but not what the shortcut knows: it is read from the decoded frame.
    [InlineData("""[5,{"\u0063md":1002,"sid":7}]""", true)]          // an escaped key
    [InlineData("""[5,{"cmd":1002,"sid":7.0}]""", true)]              // a value it reads, written otherwise
    [InlineData("""[5,{"cmd":1,"mgs":17}]""", true)]
    [InlineData("""[5,{"cmd":1002,"sid":null}]""", true)]
    [InlineData("""[5,{"cmd":310,"As":7}]""", true)]                  // balances that are no object
    [InlineData("""[5,{"cmd":310,"As":{"gold":1.5}}]""", true)]       // a gold that is no whole number
    [InlineData("""[5,{"cmd":310,"As":{"gold":"1"}}]""", true)]
    [InlineData("""[5,{"cmd":310,"As":{"\u0067old":1}}]""", true)]    // an escaped key inside them
    [InlineData("""[1,true]""", true)]                                // not an extension response
    [InlineData("""[2,true,4]""", true)]
    [InlineData("""[5,{"sid":7}]""", true)]                           // no cmd
    [InlineData("""[5,{"cmd":1002},0]""", true)]
    [InlineData("""[5.0,{"cmd":1002}]""", true)]
    [InlineData("""[5,[1002]]""", true)]
    // Refused by the strict decoder: never read here either.
    [InlineData("""[5,{"cmd":1002,"cmd":1003}]""", false)]            // a key twice
    [InlineData("""[5,{"cmd":1002,"\u0063md":1003}]""", false)]       // … the second time escaped
    [InlineData("""[5,{"cmd":1002,"gi":[{"aid":1,"aid":2}]}]""", false)]
    [InlineData("""[5,{"cmd":310,"As":{"gold":1,"gold":2}}]""", false)]            // a key twice inside the balances
    [InlineData("""[5,{"cmd":310,"As":{"gold":9007199254740993}}]""", false)]      // a gold beyond the JavaScript-safe range
    [InlineData("""[5,{"cmd":310,"As":{"gold":1,"x":"\ud800"}}]""", false)]        // a lone surrogate beside the gold
    [InlineData("""[5,{"cmd":1002,"x":9007199254740993}]""", false)]  // beyond the JavaScript-safe range, in a value passed over
    [InlineData("""[5,{"cmd":1002,"x":1e999}]""", false)]
    [InlineData("""[5,{"cmd":1002,"x":"\ud800"}]""", false)]          // a lone surrogate
    [InlineData("""[5,{"cmd":1002}]x""", false)]
    [InlineData("""[5,{"cmd":1002}""", false)]
    [InlineData("""[5,{"cmd":1002,}]""", false)]
    [InlineData("", false)]
    public void Any_other_json_text_is_left_to_the_strict_decoder(string text, bool decodes)
    {
        var bytes = Encoding.UTF8.GetBytes(text);

        Assert.False(ServerFrame.TryRead(bytes, binary: false, out _));
        Assert.Equal(decodes, Decodes(bytes, binary: false));
    }

    [Theory]
    [InlineData("92-05-81-A3-63-6D-64-CB-40-8F-50-00-00-00-00-00", true)]        // cmd 1002.0, a float64
    [InlineData("92-05-81-A3-73-69-64-07", true)]                                // no cmd
    [InlineData("93-05-81-A3-63-6D-64-01-00", true)]                             // three items
    [InlineData("92-01-C3", true)]                                               // [1, true]
    [InlineData("92-05-82-A3-63-6D-64-CD-01-36-A2-41-73-07", true)]              // cmd 310, As: 7 — balances that are no map
    [InlineData("92-05-82-A3-63-6D-64-CD-01-36-A2-41-73-81-A4-67-6F-6C-64-CB-3F-F8-00-00-00-00-00-00", true)] // As.gold 1.5
    [InlineData("92-05-82-A3-63-6D-64-CD-01-36-A2-41-73-82-A4-67-6F-6C-64-01-A4-67-6F-6C-64-02", false)]       // gold twice
    [InlineData("92-05-82-A3-63-6D-64-CD-01-36-A2-41-73-81-A4-67-6F-6C-64-C4-01-00", false)]                   // a bin gold
    [InlineData("92-05-82-A3-63-6D-64-01-A3-63-6D-64-02", false)]                // cmd twice
    [InlineData("92-05-82-A3-63-6D-64-01-A1-78-C4-01-00", false)]                // a bin value
    [InlineData("92-05-82-A3-63-6D-64-01-A1-78-CF-00-20-00-00-00-00-00-01", false)] // 2^53 + 1 in a value passed over
    [InlineData("92-05-82-A3-63-6D-64-01-A1-78-A2-C3-28", false)]                // invalid UTF-8 in a string passed over
    [InlineData("92-05-81-A3-63-6D-64-01-00", false)]                            // a byte after the frame
    [InlineData("92-05-81-A3-63-6D-64", false)]                                  // cut short
    [InlineData("", false)]
    public void Any_other_messagepack_is_left_to_the_strict_decoder(string hex, bool decodes)
    {
        var bytes = hex.Length == 0 ? [] : hex.Split('-').Select(b => Convert.ToByte(b, 16)).ToArray();

        Assert.False(ServerFrame.TryRead(bytes, binary: true, out _));
        Assert.Equal(decodes, Decodes(bytes, binary: true));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void A_map_too_wide_or_a_frame_too_deep_for_the_shortcut_is_the_decoders(bool binary)
    {
        var wide = new JsonObject { ["cmd"] = TaiXiuClassicWire.NewRound };
        for (var key = 0; key < ServerFrame.MaxKeys; key++)
        {
            wide["k" + key] = key;
        }

        var bytes = Encode(new JsonArray(5, wide), binary);
        Assert.False(ServerFrame.TryRead(bytes, binary, out _));
        Assert.True(ServerFrame.TryRead(Decode(bytes, binary), out var decoded));
        Assert.Equal(TaiXiuClassicWire.NewRound, decoded.Cmd);

        // As deep as the decoder goes (16 levels), read; one deeper, refused by both.
        Assert.True(ServerFrame.TryRead(Encode(Nested(WireCodec.MaxDepth), binary), binary, out _));
        var deeper = binary ? MessagePackNested(WireCodec.MaxDepth + 1) : Encoding.UTF8.GetBytes(JsonNested(WireCodec.MaxDepth + 1));
        Assert.False(ServerFrame.TryRead(deeper, binary, out _));
        Assert.False(Decodes(deeper, binary));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Whatever_the_shortcut_reads_the_strict_decoder_reads_the_same(bool binary)
    {
        var random = new Random(5_5_3);
        var hostFrames = HostFrames();
        var read = 0;
        var left = 0;
        for (var round = 0; round < 60_000; round++)
        {
            var frame = round % 3 == 0 ? hostFrames[random.Next(hostFrames.Length)] : RandomFrame(random);
            var bytes = Encode(frame, binary);
            if (round % 2 == 0)
            {
                bytes = Mutate(bytes, random);
            }

            if (!ServerFrame.TryRead(bytes, binary, out var shortcut))
            {
                left++;
                continue;
            }

            read++;
            JsonNode? decoded;
            try
            {
                decoded = Decode(bytes, binary);
            }
            catch (WireFormatException ex)
            {
                throw new InvalidOperationException($"The shortcut read a frame the strict decoder refuses: {Show(bytes, binary)}", ex);
            }

            Assert.True(ServerFrame.TryRead(decoded, out var strict), Show(bytes, binary));
            Assert.True(strict == shortcut, $"{shortcut} read off the bytes, {strict} from the decoded frame: {Show(bytes, binary)}");
        }

        // Both happened: frames read off their bytes — mutated ones among them — and frames left to the decoder.
        Assert.True(read > 10_000 && left > 5_000, $"{read} frames read, {left} left to the decoder");
    }

    private static ServerFrame Read(JsonArray frame, bool binary)
    {
        Assert.True(ServerFrame.TryRead(Encode(frame, binary), binary, out var read));
        return read;
    }

    /// <summary>
    /// A frame of the server's shape, or near it: mostly [5, {…}] with the keys the shortcut reads — holding what it expects,
    /// or something else — among others, nested as the game's frames are.
    /// </summary>
    private static JsonArray RandomFrame(Random random)
    {
        if (random.Next(20) == 0)
        {
            return random.Next(2) == 0 ? [1, true] : [2, true, random.Next(5)];
        }

        string[] keys = ["cmd", "sid", "gS", "rmT", "tFB", "mgs", "gi", "htr", "cH", "aid", "fu", "x", "tên"];
        var payload = new JsonObject();
        foreach (var key in keys)
        {
            if (random.Next(3) != 0)
            {
                payload[key] = key is "cmd" or "sid" or "gS" or "rmT" or "tFB" && random.Next(8) != 0
                    ? random.Next(2) == 0 ? random.Next(2_000) : random.NextInt64(-9_007_199_254_740_991, 9_007_199_254_740_992)
                    : RandomValue(random, depth: 0);
            }
        }

        var frame = new JsonArray(random.Next(30) == 0 ? random.Next(8) : 5, payload);
        if (random.Next(30) == 0)
        {
            frame.Add(RandomValue(random, depth: 0));
        }

        return frame;
    }

    private static JsonNode? RandomValue(Random random, int depth) => random.Next(depth < 3 ? 9 : 6) switch
    {
        0 => null,
        1 => random.Next(2) == 0,
        2 => random.NextInt64(-9_007_199_254_740_991, 9_007_199_254_740_992),
        3 => random.Next(-100, 100) / 8.0,
        4 => random.Next(3) == 0 ? "" : "load " + random.Next(1_000),
        5 => "Chúc may mắn \"" + (char)random.Next(0x20, 0x250) + "\\",
        6 => new JsonArray([.. Enumerable.Range(0, random.Next(4)).Select(_ => RandomValue(random, depth + 1))]),
        _ => new JsonObject(Enumerable.Range(0, random.Next(4)).Select(i => KeyValuePair.Create("k" + i, RandomValue(random, depth + 1)))),
    };

    /// <summary>[5, {cmd, x: [[…]]}] nested <paramref name="levels"/> deep in all, the two outer containers counted.</summary>
    private static JsonArray Nested(int levels)
    {
        JsonNode? inner = 1;
        for (var level = 2; level < levels; level++)
        {
            inner = new JsonArray(inner);
        }

        return [5, new JsonObject { ["cmd"] = TaiXiuClassicWire.NewRound, ["x"] = inner }];
    }

    private static string JsonNested(int levels) =>
        """[5,{"cmd":1002,"x":""" + new string('[', levels - 2) + "1" + new string(']', levels - 2) + "}]";

    private static byte[] MessagePackNested(int levels) =>
    [
        0x92, 0x05, 0x82, 0xA3, (byte)'c', (byte)'m', (byte)'d', 0x01, 0xA1, (byte)'x',
        .. Enumerable.Repeat((byte)0x91, levels - 2), 0x01,
    ];

    /// <summary>One to three edits: a byte changed, inserted or removed, or the end cut off (as HeartbeatTests mutates).</summary>
    private static byte[] Mutate(byte[] bytes, Random random)
    {
        var mutated = new List<byte>(bytes);
        for (var edits = random.Next(1, 4); edits > 0 && mutated.Count > 0; edits--)
        {
            var at = random.Next(mutated.Count);
            switch (random.Next(4))
            {
                case 0:
                    mutated[at] = (byte)random.Next(256);
                    break;
                case 1:
                    mutated.Insert(at, (byte)random.Next(256));
                    break;
                case 2:
                    mutated.RemoveAt(at);
                    break;
                default:
                    mutated.RemoveRange(at, mutated.Count - at);
                    break;
            }
        }

        return [.. mutated];
    }

    /// <summary>
    /// On this thread, averaged over many calls, after as many to warm up (the JIT's tiers): the LEAST of several such
    /// runs — what a call allocates is in every run, what the runtime allocates on this thread once is in one
    /// (HeartbeatTests.BytesPerCall says how that was met).
    /// </summary>
    private static double BytesPerCall(Action call)
    {
        const int Calls = 10_000;
        const int Runs = 5;
        for (var i = 0; i < Calls; i++)
        {
            call();
        }

        var least = double.MaxValue;
        for (var run = 0; run < Runs; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Calls; i++)
            {
                call();
            }

            least = Math.Min(least, (GC.GetAllocatedBytesForCurrentThread() - before) / (double)Calls);
        }

        return least;
    }

    private static byte[] Encode(JsonArray frame, bool binary) => binary ? WireCodec.EncodeMessagePack(frame) : WireCodec.EncodeJson(frame);

    private static JsonNode? Decode(byte[] bytes, bool binary) =>
        binary ? WireCodec.DecodeMessagePack(bytes, ServerFrameValues) : WireCodec.DecodeJson(bytes, ServerFrameValues);

    private static bool Decodes(byte[] bytes, bool binary)
    {
        try
        {
            Decode(bytes, binary);
            return true;
        }
        catch (WireFormatException)
        {
            return false;
        }
    }

    private static string Show(byte[] bytes, bool binary) => binary ? BitConverter.ToString(bytes) : Encoding.UTF8.GetString(bytes);
}
