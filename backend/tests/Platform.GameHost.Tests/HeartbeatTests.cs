using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// The heartbeat's shortcut (Platform.Protocol.Heartbeat) against the strict codec it stands in for: the same bytes out,
/// and never a frame read in that the strict decoder would refuse or read otherwise.
/// </summary>
public sealed class HeartbeatTests
{
    private const long MaxSafe = 9_007_199_254_740_991;

    // MessagePack's integer formats change at these: fixint, uint8, uint16, uint32, uint64; negative fixint, int8…int64.
    private static readonly long[] Ids =
    [
        0, 1, 5, 127, 128, 255, 256, 65_535, 65_536, uint.MaxValue, (long)uint.MaxValue + 1, MaxSafe,
        -1, -32, -33, -128, -129, short.MinValue, short.MinValue - 1, int.MinValue, (long)int.MinValue - 1, -MaxSafe,
    ];

    public static TheoryData<bool> Codecs => [true, false];

    [Fact]
    public void Pong_and_ping_have_their_exact_bytes()
    {
        Assert.Equal("92-06-07", BitConverter.ToString(Heartbeat.Pong(7, binary: true)));
        Assert.Equal("[6,300]", Encoding.UTF8.GetString(Heartbeat.Pong(300, binary: false)));
        // [7, "Simms", 5, 0]: fixarray 4, 7, fixstr 5 "Simms", 5, 0.
        Assert.Equal("94-07-A5-53-69-6D-6D-73-05-00", BitConverter.ToString(Heartbeat.Ping(5, binary: true)));
        Assert.Equal("""[7,"Simms",5,0]""", Encoding.UTF8.GetString(Heartbeat.Ping(5, binary: false)));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Every_id_is_written_as_the_codec_writes_it(bool binary)
    {
        foreach (var id in Ids)
        {
            Assert.Equal(Encode(ServerFrames.Pong(id), binary), Heartbeat.Pong(id, binary));
            Assert.Equal(Encode(new JsonArray(7, "Simms", id, 0), binary), Heartbeat.Ping(id, binary));
        }
    }

    [Fact]
    public void An_id_the_client_cannot_hold_is_never_written()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Heartbeat.Pong(MaxSafe + 1, binary: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => Heartbeat.Pong(-MaxSafe - 1, binary: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => Heartbeat.Ping(MaxSafe + 1, binary: true));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void The_clients_ping_and_the_servers_pong_are_read_with_their_id(bool binary)
    {
        foreach (var id in Ids)
        {
            Assert.True(Heartbeat.TryReadPing(Encode(new JsonArray(7, "Simms", id, 0), binary), binary, out var ping), $"ping {id}");
            Assert.Equal(id, ping);
            Assert.True(Heartbeat.TryReadPong(Encode(ServerFrames.Pong(id), binary), binary, out var pong), $"pong {id}");
            Assert.Equal(id, pong);
        }
    }

    [Theory]
    [InlineData("""[7,"Simms",5,1]""")]
    [InlineData("""[7,"MiniGame",5,0]""")]
    [InlineData("""[7,"simms",5,0]""")]
    [InlineData("""[7,"\u0053imms",5,0]""")]
    [InlineData("""[7,"Simms",5]""")]
    [InlineData("""[7,"Simms",5,0,0]""")]
    [InlineData("""[7,"Simms",5.0,0]""")]
    [InlineData("""[7,"Simms",5e0,0]""")]
    [InlineData("""[7,"Simms","5",0]""")]
    [InlineData("""[7,"Simms",9007199254740992,0]""")]
    [InlineData("""[7,"Simms",05,0]""")]
    [InlineData("""[6,"Simms",5,0]""")]
    [InlineData("""[7,"Simms",5,0]x""")]
    [InlineData("""[7,"Simms",5,0][7]""")]
    [InlineData("""[7,"Simms",5,0""")]
    [InlineData("""{"7":"Simms"}""")]
    [InlineData("")]
    public void Any_other_json_text_is_left_to_the_strict_decoder(string text) =>
        Assert.False(Heartbeat.TryReadPing(Encoding.UTF8.GetBytes(text), binary: false, out _));

    [Theory]
    [InlineData("94-07-A5-53-69-6D-6D-73-05-01")]                   // last item 1
    [InlineData("94-07-A8-4D-69-6E-69-47-61-6D-65-05-00")]          // zone "MiniGame"
    [InlineData("93-07-A5-53-69-6D-6D-73-05")]                      // 3 items
    [InlineData("95-07-A5-53-69-6D-6D-73-05-00-00")]                // 5 items
    [InlineData("94-07-A5-53-69-6D-6D-73-CB-40-14-00-00-00-00-00-00-00")] // id 5.0 as a float64
    [InlineData("94-07-A5-53-69-6D-6D-73-CF-00-20-00-00-00-00-00-00-00")] // id 2^53, beyond the safe range
    [InlineData("94-07-A5-53-69-6D-6D-73-CF-FF-FF-FF-FF-FF-FF-FF-FF-00")] // id 2^64 - 1, beyond long
    [InlineData("94-07-C4-05-53-69-6D-6D-73-05-00")]                // zone as bin, not str
    [InlineData("94-06-A5-53-69-6D-6D-73-05-00")]                   // type 6
    [InlineData("94-07-A5-53-69-6D-6D-73-05-00-00")]                // a byte after the frame
    [InlineData("94-07-A5-53-69-6D-6D-73-05")]                      // cut short
    [InlineData("81-A1-37-05")]                                     // a map
    [InlineData("")]
    public void Any_other_messagepack_is_left_to_the_strict_decoder(string hex) =>
        Assert.False(Heartbeat.TryReadPing(Bytes(hex), binary: true, out _));

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Whatever_the_shortcut_reads_the_strict_decoder_reads_the_same(bool binary)
    {
        var random = new Random(4_5_2);
        var readPings = 0;
        var readPongs = 0;
        for (var round = 0; round < 40_000; round++)
        {
            var id = Ids[random.Next(Ids.Length)];
            var pingRound = round % 2 == 0;
            var bytes = Mutate(Encode(pingRound ? new JsonArray(7, "Simms", id, 0) : ServerFrames.Pong(id), binary), random);
            if (pingRound && Heartbeat.TryReadPing(bytes, binary, out var ping))
            {
                readPings++;
                var frame = Assert.IsType<JsonArray>(Decode(bytes, binary));
                Assert.Equal(4, frame.Count);
                Assert.True(FrameValues.TryInteger(frame[0], out var type) && type == 7, Show(bytes, binary));
                Assert.True(FrameValues.TryText(frame[1], out var zone) && zone == "Simms", Show(bytes, binary));
                Assert.True(FrameValues.TryInteger(frame[2], out var strictId) && strictId == ping, Show(bytes, binary));
                Assert.True(FrameValues.TryInteger(frame[3], out var last) && last == 0, Show(bytes, binary));
            }

            if (!pingRound && Heartbeat.TryReadPong(bytes, binary, out var pong))
            {
                readPongs++;
                var frame = Assert.IsType<JsonArray>(Decode(bytes, binary));
                Assert.Equal(2, frame.Count);
                Assert.True(FrameValues.TryInteger(frame[0], out var type) && type == 6, Show(bytes, binary));
                Assert.True(FrameValues.TryInteger(frame[1], out var strictId) && strictId == pong, Show(bytes, binary));
            }
        }

        // Some mutations keep a well-formed heartbeat (another id, another integer format): the comparison above ran.
        Assert.True(readPings > 100 && readPongs > 100, $"only {readPings} pings and {readPongs} pongs read");
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void Reading_allocates_nothing_and_answering_only_the_answer(bool binary)
    {
        var ping = Heartbeat.Ping(123_456, binary);
        Assert.True(Heartbeat.TryReadPing(ping, binary, out _));

        Assert.Equal(0, BytesPerCall(() => Heartbeat.TryReadPing(ping, binary, out _)));
        // The answer's own array: a header and 8 bytes at most. Through the node tree it was ~1.5 KB.
        var perPong = BytesPerCall(() => GC.KeepAlive(Heartbeat.Pong(123_456, binary)));
        Assert.True(perPong <= 40, $"{perPong} bytes per pong");
    }

    /// <summary>
    /// On this thread, averaged over many calls, after as many to warm up (the JIT's tiers, a thread-static buffer): the
    /// LEAST of several such runs. What a call allocates, it allocates in every run; what the runtime allocates on this
    /// thread once — a method promoted to its next tier while the run was under way, on a machine busy enough for the
    /// promotion to come late — is in one run only, and is not the call's (CI on the VPS, 2026-10-10: 0.73 bytes a call
    /// where every run before had measured 0).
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

    private static JsonNode? Decode(byte[] bytes, bool binary)
    {
        try
        {
            return binary ? WireCodec.DecodeMessagePack(bytes) : WireCodec.DecodeJson(bytes);
        }
        catch (WireFormatException ex)
        {
            throw new InvalidOperationException($"The shortcut read a frame the strict decoder refuses: {Show(bytes, binary)}", ex);
        }
    }

    /// <summary>One to three edits: a byte changed, inserted or removed, or the end cut off.</summary>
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

    private static string Show(byte[] bytes, bool binary) => binary ? BitConverter.ToString(bytes) : Encoding.UTF8.GetString(bytes);

    private static byte[] Bytes(string hex) => hex.Length == 0 ? [] : [.. hex.Split('-').Select(b => Convert.ToByte(b, 16))];
}
