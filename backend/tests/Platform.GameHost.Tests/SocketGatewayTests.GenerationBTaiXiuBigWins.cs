using System.Text.Json.Nodes;
using Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phiếu A F4 on the real database and the JSON wire (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10): once a round of Tài Xỉu is settled, a
/// zone that sent the lobby's 10001 is told its big winners in one broadcast frame — cmd 10, the line the client's ticker shows.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_zone_is_told_a_settled_round_s_big_winner_in_one_broadcast_frame()
    {
        await using var host = await GenerationBHostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("genbwin001", "genbwinshow1");
        var xiu = await host.SignUpAsync("genbwin002", "genbwinshow2");
        var watcher = await host.SignUpAsync("genbwin003", "genbwinshow3");
        using var taiMini = await GenerationBMiniAsync(host, tai);
        using var xiuMini = await GenerationBMiniAsync(host, xiu);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(lobby, 0, 0);
        await LiveIconsUnderMaintenanceAsync(lobby);

        // Six million a side, matched whole: the winner's net is 6,000,000 less the 2% rake — 5,880,000, past the threshold; the
        // loser's −6,000,000 is nobody's line.
        await SendTextAsync(taiMini, TaiXiuText(1000, $$""" "b":6000000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":6000000,"tEB":6000000,"tU":1}]""", await ReceiveTextAsync(taiMini));
        await SendTextAsync(xiuMini, TaiXiuText(1000, $$""" "b":6000000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":6000000,"tEB":6000000,"tU":1}]""", await ReceiveTextAsync(xiuMini));

        var settled = await PlayOutAsync(host, round);
        var winner = settled.Dice!.Value.Winner == Side.Tai ? "genbwinshow1" : "genbwinshow2";

        // The client's BroadCast.onReceiveBroadCast (T602/BroadCast.ts:98-111): params two by two, the name into the line's %c, the amount
        // into its %y.
        var frame = await ReceiveBesideTheIconAsync(lobby);
        TestContext.Current.TestOutputHelper?.WriteLine($"ticker: {frame}");
        var told = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(2, told.Count);
        Assert.Equal(5, told[0]!.GetValue<int>());
        var body = told[1]!.AsObject();
        Assert.Equal(["cmd", "mgs", "params"], body.Select(field => field.Key));
        Assert.Equal(10, body["cmd"]!.GetValue<int>());
        Assert.Equal("Tài Xỉu %c thắng %y", body["mgs"]!.GetValue<string>());
        Assert.Equal([winner, "5.880.000"], body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
    }
}
