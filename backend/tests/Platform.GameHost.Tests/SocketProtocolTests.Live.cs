using System.Text.Json.Nodes;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Sunwin live pages' sockets — /ws/tx-live and /ws/xd-live, zone "Livestream" (docs/THIET-KE-LIVE.md §6.1) — served where the Dual
/// zone is: its signature login, its pings, its kicks and its watches, each plugin naming its game. One thing of their own: a refused
/// LogIn is told as a kick, [2,true,R], since the live page has no [1,false] branch. Client sources: TXN =
/// tai_xiu_livestream/_restored_scripts/r001/TaiXiuLiveStreamNetwordHandler.ts.
/// </summary>
public sealed partial class SocketProtocolTests
{
    private const string TaiXiuLivePath = "/ws/tx-live";

    /// <summary>Two games of this test's own on the live page's zone, each on its plugin.</summary>
    private const short FirstLiveGame = 321;
    private const short SecondLiveGame = 322;
    private const string FirstLivePlugin = "FirstLivestreamPlugin";
    private const string SecondLivePlugin = "SecondLivestreamPlugin";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_live_login_is_answered_with_user_info_and_the_pages_ping_and_logout_are_too(bool json)
    {
        await using var host = new FakeHost();
        host.Ledger.Hold(new PlayerBalances(42, Gold: 700, GoldSeq: 2, Safe: 300, SafeSeq: 1));
        using var socket = await host.ConnectAsync(TaiXiuLivePath);

        // TXN:95-104: [1,"Livestream",username,password,{info,signature,pid:4,subi:true}].
        await SendAsync(socket, LiveLogIn("sg_fake"), json);

        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());
        // The live pages read SET_USER_INFO (cmd 100) to show the player's name and avatar — the bug this fixes (the owner, 2026-11-16).
        // sg_fake is player 42 ("fakeshow"), with no chosen avatar: the default derived from its id (42 % 20 + 1 = 3).
        var info = (await ReceiveAsync(socket, json))[1]!;
        Assert.Equal((100L, 42L, "fakeshow", "/rs/static/avatar/avatar_03.png"),
            (info["cmd"]!.GetValue<long>(), info["id"]!.GetValue<long>(), info["dn"]!.GetValue<string>(), info["a"]!.GetValue<string>()));
        // 🔴 And its balances as the ledger holds them: the page sets GameConfigManager.gold and safe from As (TXN:162-177) and paints its
        // balance — an As of 0 showed "0" and refused every bet and tip until the next round's refresh-money (the owner, 2026-11-17).
        Assert.Equal("""{"gold":700,"safe":300}""", info["As"]!.ToJsonString());
        // TXN:75-79: [7,"Livestream",n,0], read back as the Ping_Response's n (TXN:156-158).
        await SendAsync(socket, Frame(7, LiveWire.Zone, 8, 0), json);
        Assert.Equal("""[6,8]""", (await ReceiveAsync(socket, json)).ToJsonString());
        await SendAsync(socket, Frame(2, LiveWire.Zone), json);
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket, json)).ToJsonString());
    }

    // TXN:144-152: a LogIn reply is read only when it says true; a LogOut hands its reason on. The lobby's codes: 4 another device, 1
    // removed from the system, 0 otherwise (SunwinSocketDialect.LogOutReasonOf) — a maintenance of the whole site too (V561): silent, the page
    // goes back to its sign-in, which tells until when.
    [Theory]
    [InlineData("sg_ended_replaced", 4, false)]
    [InlineData("sg_ended_locked", 1, true)]
    [InlineData("sg_ended_signed_out", 0, false)]
    [InlineData("sg_ended_maintenance", 0, true)]
    [InlineData("sg_nobody", 0, true)]
    public async Task A_refused_live_login_is_told_as_a_kick_is(string signature, int reason, bool json)
    {
        await using var host = new FakeHost();
        using var live = await host.ConnectAsync(TaiXiuLivePath);
        using var dual = await host.ConnectAsync(DualPath);

        await SendAsync(live, LiveLogIn(signature), json);
        await SendAsync(dual, DualLogIn(signature), json);

        Assert.Equal($"[2,true,{reason}]", (await ReceiveAsync(live, json)).ToJsonString());
        // The Dual zone's own pages are worded as before: [1,false,…].
        Assert.False((await ReceiveAsync(dual, json))[1]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_device_kicks_a_live_page_with_reason_4_and_its_login_again_is_told_so_too(bool json)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync(TaiXiuLivePath);
        await SendAsync(socket, LiveLogIn("sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());
        Assert.Equal(100L, (await ReceiveAsync(socket, json))[1]!["cmd"]!.GetValue<long>());

        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket, json)).ToJsonString());

        await SendAsync(socket, LiveLogIn("sg_fake"), json);
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket, json)).ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_live_request_reaches_the_game_of_its_plugin_and_no_other(bool json)
    {
        var first = new WatchingGame(FirstLiveGame, FirstLivePlugin);
        var second = new WatchingGame(SecondLiveGame, SecondLivePlugin);
        await using var host = new FakeHost(commands: () => DualCommands(first, second));
        using var socket = await host.ConnectAsync(TaiXiuLivePath);
        await SendAsync(socket, LiveLogIn("sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());
        Assert.Equal(100L, (await ReceiveAsync(socket, json))[1]!["cmd"]!.GetValue<long>());

        // TXN:61-66: the page's 1950 on its plugin.
        await SendAsync(socket, Frame(6, LiveWire.Zone, FirstLivePlugin, new JsonObject { ["cmd"] = DualWire.Subscribe }), json);

        Assert.Equal("""[5,{"cmd":1950,"watching":"FirstLivestreamPlugin","gid":321}]""", (await ReceiveAsync(socket, json)).ToJsonString());
        Assert.Equal("""[5,{"cmd":904,"plugin":"FirstLivestreamPlugin","gid":321}]""", (await ReceiveAsync(socket, json)).ToJsonString());
        Assert.Equal((1, 0), (first.Created, second.Created));
    }

    /// <summary>The live LogIn as the page sends it (TXN:95-104).</summary>
    private static JsonArray LiveLogIn(string signature) =>
        Frame(1, LiveWire.Zone, "fakeuser", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = signature,
            ["pid"] = 4,
            ["subi"] = true,
        });
}
