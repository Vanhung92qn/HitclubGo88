using System.Text.Json.Nodes;
using Platform.Core.Live;
using Platform.GameHost.Games.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// How Xóc Đĩa Live reads a bet request and words a refusal (docs/THIET-KE-XOC-DIA-LIVE.md §8): 1952 <c>{b, eid, sid}</c>, 1953
/// <c>{bs:[{b, eid}], sid}</c> (XocDiaLiveStreamNetworkHandler.ts:135-156). Pure.
/// </summary>
public sealed class XocDiaLiveCommandsTests
{
    [Fact]
    public void One_chip_and_a_rebet_are_read_gate_by_gate()
    {
        var single = XocDiaLiveBetCommand.LinesOf(JsonNode.Parse("""{"cmd":1952,"b":10000,"eid":"EVEN","sid":7}""")!.AsObject());
        Assert.Equal([new LiveBetLine(1, 10_000)], single!);

        var rebet = XocDiaLiveBetCommand.LinesOf(JsonNode.Parse("""{"cmd":1953,"bs":[{"b":2000,"eid":"RED_X4"},{"b":1000,"eid":"WHITE_X3"}],"sid":7}""")!.AsObject());
        Assert.Equal([new LiveBetLine(3, 2_000), new LiveBetLine(6, 1_000)], rebet!);
    }

    [Theory]
    [InlineData("""{"b":1000,"eid":"even","sid":7}""")] // a name not written letter for letter
    [InlineData("""{"b":1000,"eid":"SAP_DOI","sid":7}""")]
    [InlineData("""{"b":0,"eid":"EVEN","sid":7}""")]
    [InlineData("""{"b":-1000,"eid":"EVEN","sid":7}""")]
    [InlineData("""{"b":"1000","eid":"EVEN","sid":7}""")]
    [InlineData("""{"eid":"EVEN","sid":7}""")]
    [InlineData("""{"bs":[],"sid":7}""")]
    [InlineData("""{"bs":{"b":1000,"eid":"EVEN"},"sid":7}""")]
    [InlineData("""{"bs":[{"b":1000,"eid":"EVEN"},{"b":1000,"eid":"EVEN"}],"sid":7}""")] // a gate twice
    [InlineData("""{"bs":[{"b":1000,"eid":"EVEN"},3],"sid":7}""")]
    public void A_request_the_client_never_sends_is_read_as_none(string body) =>
        Assert.Null(XocDiaLiveBetCommand.LinesOf(JsonNode.Parse(body)!.AsObject()));

    [Theory]
    [InlineData(null, false, "Ngưng đặt cược!")] // a batch's fate read after the close, not in it
    [InlineData(LiveBetRefusal.RoundClosed, false, "Ngưng đặt cược!")]
    [InlineData(LiveBetRefusal.InsufficientFunds, false, "Không đủ tiền để cược!")]
    [InlineData(LiveBetRefusal.InsufficientFunds, true, "Số dư của bạn không đủ!")]
    [InlineData(LiveBetRefusal.OverGateLimit, false, "Vượt mức cược tối đa!")]
    [InlineData(LiveBetRefusal.OverRoundLimit, true, "Vượt mức cược tối đa!")]
    [InlineData(LiveBetRefusal.ExclusiveGate, false, "Không được cược cả Chẵn và Lẻ!")]
    [InlineData(LiveBetRefusal.SessionEnded, false, "Phiên đăng nhập đã kết thúc!")]
    [InlineData(LiveBetRefusal.BelowLeast, false, "Cược không hợp lệ")]
    [InlineData(LiveBetRefusal.NotAUnit, false, "Cược không hợp lệ")]
    [InlineData(LiveBetRefusal.UnknownGate, false, "Cược không hợp lệ")]
    [InlineData(LiveBetRefusal.Malformed, false, "Cược không hợp lệ")]
    public void A_refusal_says_the_games_words(LiveBetRefusal? refusal, bool multi, string words) =>
        Assert.Equal(words, XocDiaLiveBetCommand.WordsOf(refusal, multi));
}
