using Platform.Protocol;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// The house rooms' range (docs/HOP-DONG-PHONG-NHA.md §2), both ways at every edge: a card table's id and a pool's number are
/// never a house room's, a house room's never theirs, and every id a gid may number fits int32. And the answers a house room
/// gets on the wire, golden in both codecs (§6).
/// </summary>
public sealed class HouseRoomIdTests
{
    [Theory]
    [InlineData(1L, false)]
    [InlineData(1_999_999_999L, false)] // the largest table id
    [InlineData(TableWire.FirstPoolNumber, false)] // the first pool number
    [InlineData(2_002_100_000L, false)] // above every pool number there is
    [InlineData(2_099_999_999L, false)]
    [InlineData(HouseRoomId.First, true)]
    [InlineData(2_100_090_000L, true)] // the classic Xóc Đĩa's first table
    [InlineData(2_100_120_000L, true)] // the classic Bầu Cua's room
    [InlineData(2_147_009_999L, true)] // gid 4,700's last room
    [InlineData(HouseRoomId.Last, true)] // int32's largest: of no gid a host may register
    [InlineData(HouseRoomId.Last + 1, false)]
    [InlineData(-1L, false)] // the classic Bầu Cua's LeaveRoom names -1: never a room of the range
    public void A_rid_is_a_house_rooms_by_its_range_alone(long roomId, bool house) => Assert.Equal(house, HouseRoomId.Is(roomId));

    [Theory]
    [InlineData(9L, 0, 2_100_090_000L)]
    [InlineData(9L, 5, 2_100_090_005L)]
    [InlineData(12L, 0, 2_100_120_000L)]
    [InlineData(1L, 9_999, 2_100_019_999L)]
    [InlineData(4_700L, 9_999, 2_147_009_999L)]
    public void A_games_room_id_names_its_game_and_index_back(long gameId, int index, long roomId)
    {
        Assert.Equal(roomId, HouseRoomId.Of(gameId, index));
        Assert.Equal((gameId, index), (HouseRoomId.GameOf(roomId), HouseRoomId.IndexOf(roomId)));
        Assert.True(roomId <= int.MaxValue);
    }

    [Theory]
    [InlineData(0L, 0)]
    [InlineData(4_701L, 0)]
    [InlineData(9L, -1)]
    [InlineData(9L, 10_000)]
    public void No_id_is_made_for_a_gid_or_an_index_outside_the_range(long gameId, int index) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => HouseRoomId.Of(gameId, index));

    [Fact]
    public void A_card_rooms_id_has_no_house_game_or_index() =>
        Assert.All(new[] { 1_999_999_999L, TableWire.FirstPoolNumber, 2_099_999_999L }, roomId =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => HouseRoomId.GameOf(roomId));
            Assert.Throws<ArgumentOutOfRangeException>(() => HouseRoomId.IndexOf(roomId));
        });

    /// <summary>The join's answer names the house room; the table's own builder refuses it, and this one refuses a table's id.</summary>
    [Fact]
    public void The_join_answer_of_a_house_room_names_it_in_both_codecs()
    {
        var frame = HouseFrames.JoinAccepted(2_100_090_000);

        Assert.Equal("""[3,true,0,2100090000,""]""", frame.ToJsonString());
        Assert.Equal("95 03 C3 00 CE 7D 2C D4 90 A0", Hex(WireCodec.EncodeMessagePack(frame)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.JoinAccepted(2_100_090_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => HouseFrames.JoinAccepted(5_000));
    }

    /// <summary>A house room's refusals and leaves are the card tables' frames, spelled as the client reads them whatever the room.</summary>
    [Fact]
    public void A_house_rooms_refusals_and_leaves_are_the_tables_frames_in_both_codecs()
    {
        var noRoom = TableFrames.JoinRefused(HouseFrames.NoSuchRoom);
        var left = TableFrames.LeaveAccepted();
        var playing = TableFrames.LeaveRefusedWhilePlaying();

        Assert.Equal("""[3,false,0,0,"Phòng không tồn tại"]""", noRoom.ToJsonString(Unescaped));
        Assert.Equal("""[4,true,0,0,0,""]""", left.ToJsonString());
        Assert.Equal("""[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]""", playing.ToJsonString(Unescaped));
        Assert.Equal("95 03 C2 00 00 B9 50 68 C3 B2 6E 67 20 6B 68 C3 B4 6E 67 20 74 E1 BB 93 6E 20 74 E1 BA A1 69", Hex(WireCodec.EncodeMessagePack(noRoom)));
        Assert.Equal("96 04 C3 00 00 00 A0", Hex(WireCodec.EncodeMessagePack(left)));
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Hex(ReadOnlyMemory<byte> bytes) => Convert.ToHexString(bytes.Span).Chunk(2).Select(pair => new string(pair)).Aggregate((a, b) => a + " " + b);
}
