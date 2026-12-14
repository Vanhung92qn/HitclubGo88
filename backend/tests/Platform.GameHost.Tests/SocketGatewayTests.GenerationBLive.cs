using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen B Live socket on the real database (Live L4a; docs/cong/go88/HOP-DONG-LIVE.md §1, §7): the path the profile names in
/// <c>configLivestream</c>, the same subprotocol, the zone <c>MiniGame2</c> served where the Dual zone is; Tài Xỉu Live's 15000 and Xóc
/// Đĩa Live's 14000 answered with their snapshots under maintenance in their whole shape — the client reads <c>bs</c>, <c>htr</c> and
/// <c>cH</c> before <c>errC</c> (TXLiveController.ts:842-900, XDLiveController.ts:677-718) —; both games' bets refused with cmd 1 and its
/// code 10005 (their switches are closed: L4b, L4c), nothing moved; and the Dual zone's own name no way in.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string LiveLogIn = """[1,"MiniGame2","","",{"agentId":"1","accessToken":"{0}","reconnect":false}]""";
    private const string TaiXiuLiveSnapshot = """["6","MiniGame2","taixiu_live_gateway_plugin",{"cmd":15000}]""";
    private const string XocDiaLiveSnapshot = """["6","MiniGame2","xocdia_live_gateway_plugin",{"cmd":14000}]""";
    private const string TaiXiuLiveUnderMaintenance =
        """[5,{"cmd":15000,"sid":0,"gS":1,"rmT":0,"tFB":0,"tFP":0,"htr":[],"bs":[],"cH":[],"dlN":"","errC":10005}]""";
    private const string XocDiaLiveUnderMaintenance =
        """[5,{"cmd":14000,"sid":0,"gS":1,"rmT":0,"tFB":0,"htr":[],"bs":[],"cH":[],"dlN":"","tTU":0,"errC":10005}]""";

    [Fact]
    public async Task A_generation_b_live_socket_logs_in_on_MiniGame2_and_answers_both_games_snapshots_under_maintenance_in_their_whole_shape()
    {
        await using var host = await GenerationBHostAsync();
        // Their narrators' first tellings over before any zone watches (a snapshot makes one): none of it comes between the answers below.
        await UntilLiveAsync(() => host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>().LastTold);
        await UntilLiveAsync(() => host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>().LastTold);
        var player = await host.SignUpAsync("genblive01", "genbshowv1");
        var before = await LedgerBalancesAsync(host, player.PlayerId);

        using var live = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/live");
        Assert.Equal("jwt", live.SubProtocol);

        // Before its LogIn a snapshot is no one's: dropped. The LogIn's answer, in order behind it on the work loop, comes next.
        await SendTextAsync(live, TaiXiuLiveSnapshot);
        await SendTextAsync(live, LiveLogIn.Replace("{0}", player.Tokens.Signature, StringComparison.Ordinal));
        Assert.Equal("[1,true]", await ReceiveTextAsync(live));

        // WLH:25: the ping in the Live zone.
        await SendTextAsync(live, """["7","MiniGame2","1",4]""");
        Assert.Equal("[6,0,4]", await ReceiveTextAsync(live));

        await SendTextAsync(live, TaiXiuLiveSnapshot);
        Assert.Equal(TaiXiuLiveUnderMaintenance, await ReceiveTextAsync(live));
        await SendTextAsync(live, XocDiaLiveSnapshot);
        Assert.Equal(XocDiaLiveUnderMaintenance, await ReceiveTextAsync(live));

        // The room's join the client sends before its snapshot (TXLiveController.ts:328) answers nothing; Tài Xỉu Live's bet, its switch
        // closed, is refused with nothing sent (HOP-DONG-LIVE.md §7, the lead's question 6).
        await SendTextAsync(live, """["6","MiniGame2","taixiu_live_gateway_plugin",{"cmd":15012,"iM":true}]""");
        await SendTextAsync(live, """["6","MiniGame2","taixiu_live_gateway_plugin",{"cmd":15002,"b":1000,"sid":1,"aid":1,"eid":1}]""");
        var refused = JsonNode.Parse(await ReceiveTextAsync(live))!.AsArray();
        Assert.Equal((5L, 1L, 10005L), (refused[0]!.GetValue<long>(), refused[1]!["cmd"]!.GetValue<long>(), refused[1]!["c"]!.GetValue<long>()));
        Assert.Equal("Tài xỉu livestream đang bảo trì, vui lòng quay lại sau.", refused[1]!["mgs"]!.GetValue<string>());

        // Xóc Đĩa Live's bet the same, in its own words; its leave answers nothing: the next frame is the snapshot asked after it, in order.
        await SendTextAsync(live, """["6","MiniGame2","xocdia_live_gateway_plugin",{"cmd":14002,"b":1000,"sid":1,"aid":1,"eid":0}]""");
        refused = JsonNode.Parse(await ReceiveTextAsync(live))!.AsArray();
        Assert.Equal((5L, 1L, 10005L), (refused[0]!.GetValue<long>(), refused[1]!["cmd"]!.GetValue<long>(), refused[1]!["c"]!.GetValue<long>()));
        Assert.Equal("Xóc đĩa livestream đang bảo trì, vui lòng quay lại sau.", refused[1]!["mgs"]!.GetValue<string>());
        await SendTextAsync(live, """["6","MiniGame2","xocdia_live_gateway_plugin",{"cmd":14001}]""");
        await SendTextAsync(live, XocDiaLiveSnapshot);
        Assert.Equal(XocDiaLiveUnderMaintenance, await ReceiveTextAsync(live));

        // The Dual zone's own name is no zone of this wire: its LogIn refused, its requests no game's.
        await SendTextAsync(live, """["6","ShakeDisk","taixiu_live_gateway_plugin",{"cmd":15000}]""");
        await SendTextAsync(live, $$"""[1,"ShakeDisk","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal($"""[1,false,0,null,null,"{IdentityMessages.Unsupported}"]""", Unescape(await ReceiveTextAsync(live)));
        await SendTextAsync(live, TaiXiuLiveSnapshot);
        Assert.Equal(TaiXiuLiveUnderMaintenance, await ReceiveTextAsync(live));

        Assert.Equal(before, await LedgerBalancesAsync(host, player.PlayerId));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
    }
}
