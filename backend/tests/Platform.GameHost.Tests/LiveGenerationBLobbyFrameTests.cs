using Platform.Protocol.Live;
using Platform.Protocol.TaiXiu.LiveBigSmall;
using Platform.Protocol.XocDia.LiveSevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen-B Live games' lobby icon frames as built (Live L4d; docs/cong/go88/HOP-DONG-LIVE.md §4): Tài Xỉu Live's 10003 says its clock only
/// while there is time left, its dice once told, and nothing but its maintenance while closed; Xóc Đĩa Live's 10004 says its maintenance alone.
/// </summary>
public sealed class LiveGenerationBLobbyFrameTests
{
    private static readonly LiveGenerationBResult Dice = new([4, 5, 6], 7_001);

    [Fact]
    public void Tai_xiu_live_s_icon_tells_its_clock_while_time_is_left_and_its_dice_once_told()
    {
        var wire = TaiXiuLiveBigSmallFrames.Instance;
        Assert.Equal("""[5,{"cmd":10003,"gid":10110,"rmT":42000,"errC":0}]""", wire.Lobby(new(42_000, null, Closed: false)).ToJsonString());
        Assert.Equal("""[5,{"cmd":10003,"gid":10110,"r":{"d1":4,"d2":5,"d3":6},"errC":0}]""", wire.Lobby(new(null, Dice, Closed: false)).ToJsonString());

        // No time left: no clock — the icon would count down from 0 or less (TXLiveMinigameNode.ts:164-187).
        foreach (long? left in new long?[] { null, 0, -1 })
        {
            Assert.Equal("""[5,{"cmd":10003,"gid":10110,"errC":0}]""", wire.Lobby(new(left, null, Closed: false)).ToJsonString());
        }
    }

    [Fact]
    public void A_closed_game_s_icon_says_its_maintenance_and_nothing_else()
    {
        Assert.Equal(
            """[5,{"cmd":10003,"gid":10110,"errC":10005}]""",
            TaiXiuLiveBigSmallFrames.Instance.Lobby(new(42_000, Dice, Closed: true)).ToJsonString());
        Assert.Equal("""[5,{"cmd":10004,"gid":10109,"errC":10005}]""", XocDiaLiveSevenGatesFrames.Instance.Lobby(new(null, null, Closed: true)).ToJsonString());
        Assert.Equal("""[5,{"cmd":10004,"gid":10109,"errC":0}]""", XocDiaLiveSevenGatesFrames.Instance.Lobby(new(42_000, null, Closed: false)).ToJsonString());
    }
}
