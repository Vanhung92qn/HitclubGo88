using Platform.Protocol.CoUp;

namespace Platform.GameHost.Tests.CoUp;

/// <summary>Cờ Úp's wire names and units, pure (docs/HOP-DONG-CO-UP.md §3, §6).</summary>
public sealed class CoUpFramesTests
{
    [Fact]
    public void A_group_id_goes_out_and_comes_back_and_a_table_id_is_the_service_and_six_digits()
    {
        Assert.Equal("G10000_5", CoUpWire.GroupId(10_000, 5));
        Assert.True(CoUpWire.TryParseGroupId("G1000000_10", out var stake, out var minutes));
        Assert.Equal((1_000_000L, (short)10), (stake, minutes));
        Assert.False(CoUpWire.TryParseGroupId("10000_5", out _, out _));
        Assert.False(CoUpWire.TryParseGroupId("G_5", out _, out _));

        Assert.Equal("7993000042", CoUpWire.TableId(42));
        Assert.True(CoUpWire.TryParseTableId("7993000042", out var id));
        Assert.Equal(42, id);
    }

    [Fact]
    public void Money_in_a_line_or_a_lobby_row_is_hundredths_and_exact()
    {
        // pi: id, name, avatar, money/100, env 1 (lobby mode), host, wallet type (GW:211-221; BGS:1838-1846).
        Assert.Equal("7:An Binh:av1:12345:1:1:0", new CoUpLine("7", "An:Binh", "av1", 1_234_500, true).Text());
        Assert.Equal("7:x:a:12.34:1:0:0", new CoUpLine("7", "x", "a", 1_234, false).Text());

        // tl: group, stake/100, entry/100, match seconds, turn seconds, capacity 2, waiting, players|20 (DIR:271-320).
        Assert.Equal("G10000_5:100:1000:300:30:2:1:3|20", new CoUpRow("G10000_5", 10_000, 100_000, 300, 30, 1, 3).Text());
    }

    [Fact]
    public void Answers_name_their_command_both_ways_and_errors_are_arrays_read_from_the_last()
    {
        var answer = CoUpFrames.LeaveTable("c-1");
        Assert.Equal(("c-1", "c-1"), (answer["commandId"]!.GetValue<string>(), answer["cId"]!.GetValue<string>()));
        var error = CoUpFrames.Error(CoUpWire.NotEnoughToCreate, "c-2");
        Assert.Equal("0047", error[^1]!["code"]!.GetValue<string>());

        // A private state goes under data["7993"].data, a table's under data[tableId].data (GS:132-134; BGS:765).
        Assert.NotNull(CoUpFrames.PlayerUpdate([])["7993"]!["data"]);
        Assert.NotNull(CoUpFrames.TableUpdate("7993000001", [])["7993000001"]!["data"]);
        Assert.Equal("1:1000:2000", CoUpFrames.Phase(1, 1_000, 2_000));
    }
}
