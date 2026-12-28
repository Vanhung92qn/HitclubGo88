using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B wire (Hitclub, Go88: docs/cong/go88/HOP-DONG-DANG-NHAP.md §3) on a host of the hitclub portal, end to end
/// (step 1.3): its two paths, admission by the subprotocol <c>["jwt", token2]</c> answered <c>jwt</c>, JSON text only, the ping
/// <c>["7","Simms","1",n]</c>, the LogIn by <c>accessToken</c> and its answers, the LogOut, the kick — and none of Sunwin's paths.
/// Step 2.2 (§4.1-§4.2): the lobby's cmd 100 and 104 after the card socket's LogIn, the push cmd 317, the answer to cmd 310, code
/// 105 for a login past its time. What a host of that portal does not speak yet (Pha 3's games but the mini slots, step 1B:
/// SocketProtocolTests.GenerationBSlots.cs) is sent to nobody. Client sources: see <see cref="Realtime.Dialects.SimmsJsonSocketDialect"/>.
/// </summary>
public sealed partial class SocketProtocolTests
{
    private const string CardPath = "/ws/card";

    private const string MiniPath = "/ws/mini";

    /// <summary>
    /// cmd 100 of player 42 as the fake ledger reads it (1,000 in main, nothing in the safe), no verified number, no ticker line: every
    /// key BS:305-346 reads, vip and chip 0 (§4.2).
    /// </summary>
    private const string GenerationBUserInfo =
        """[5,{"cmd":100,"As":{"vip":0,"gold":1000,"chip":0,"safe":0},"id":42,"uid":"42","u":"42","a":"Avatar42","pvr":false,"bcm":[]}]""";

    private const string GenerationBNews = """[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""";

    /// <summary>cmd 317 after a LogIn of player 42: cmd 100's very balances (§4.2; HOP-DONG-MINI-SLOT.md §6).</summary>
    private const string GenerationBLoginBalances = """[5,{"cmd":317,"As":{"vip":0,"gold":1000,"chip":0,"safe":0}}]""";

    [Fact]
    public async Task A_generation_b_socket_logs_in_by_its_access_token_pings_as_text_and_logs_out()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");

        // WSC:29-38: a browser that asked for subprotocols closes a socket that answers with none.
        Assert.Equal("jwt", card.SubProtocol);
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());
        // LS:651-706: the loading screen goes on to the lobby on cmd 100 without lr — nothing of the client asks for it.
        Assert.Equal(GenerationBUserInfo, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBNews, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBLoginBalances, (await ReceiveTextAsync(card)).ToJsonString());

        // WHB:481-499: type and zone as text, n at index 3; the pong's n at index 2.
        await SendTextRawAsync(card, """["7","Simms","1",12]""");
        Assert.Equal("""[6,0,12]""", (await ReceiveTextAsync(card)).ToJsonString());

        // Zone requests no game of this wire serves yet — the table list among them, the lobby's own but answered in Sunwin's words —,
        // their type a number (the slots', SlotRequestHandle.ts:21) and as text (Tài Xỉu's and Trên Dưới's): each read, then dropped —
        // not closed as a malformed frame — and the LogOut after them, through the same work loop, answers first.
        await SendTextRawAsync(card, """[6,"Simms","channelPlugin",{"cmd":300,"gid":1,"aid":1}]""");
        await SendTextRawAsync(card, """["6","Simms","channelPlugin",{"cmd":307,"gid":1,"aid":1,"b":100}]""");
        await SendTextRawAsync(card, """[2,"Simms"]""");
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(card)).ToJsonString());

        // The minigame socket the same way, its zone "MiniGame" (WCH:252-270), told nothing after [1,true]; its type as a number is read
        // as well.
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":true}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());
        await SendTextRawAsync(mini, """[7,"Simms","1",3]""");
        Assert.Equal("""[6,0,3]""", (await ReceiveTextAsync(mini)).ToJsonString());
    }

    [Fact]
    public async Task A_generation_b_balance_request_is_answered_as_cmd_310_from_a_fresh_read_never_from_the_login()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await LogInGenerationBAsync(host);

        await SendTextRawAsync(card, """[6,"Simms","channelPlugin",{"cmd":310}]""");
        Assert.Equal("""[5,{"cmd":310,"As":{"vip":0,"gold":1000,"chip":0,"safe":0}}]""", (await ReceiveTextAsync(card)).ToJsonString());

        // The ledger moved since the LogIn, and told nobody: the request reads it again (CGR:146-154, sent on every focus regained).
        host.Ledger.Hold(new PlayerBalances(42, Gold: 2_500, GoldSeq: 2, Safe: 500, SafeSeq: 1));
        await SendTextRawAsync(card, """["6","Simms","channelPlugin",{"cmd":310}]""");
        Assert.Equal("""[5,{"cmd":310,"As":{"vip":0,"gold":2500,"chip":0,"safe":500}}]""", (await ReceiveTextAsync(card)).ToJsonString());
    }

    [Fact]
    public async Task A_generation_b_login_reply_the_server_cannot_encode_closes_the_socket_with_1011()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");

        // Player 43's balance is beyond what the client can hold: cmd 100 cannot carry it, in JSON text as in MessagePack.
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_huge","reconnect":false}]""");

        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveCloseAsync(card));
    }

    [Fact]
    public async Task A_generation_b_login_refused_is_worded_at_the_last_element_and_a_zone_it_does_not_serve_is_refused()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");

        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_ended_locked","reconnect":false}]""");
        var locked = await ReceiveTextAsync(card);
        // Sunwin's credential is not this wire's: a LogIn that carries only a signature carries no access token.
        await SendTextRawAsync(card, """[1,"Simms","","",{"info":"{}","signature":"sg_fake"}]""");
        var signatureOnly = await ReceiveTextAsync(card);
        await SendTextRawAsync(card, """[1,"ShakeDisk","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        var dual = await ReceiveTextAsync(card);

        // WCH:271-313: the popup shows the LAST element; code 0 is none of WHB:428-445's branches (105, 104, 4003).
        Assert.Equal($"""[1,false,0,null,null,"{IdentityMessages.WhyLoginEnded(LoginEnd.Locked)}"]""", locked.ToJsonString(Unescaped));
        Assert.Equal($"""[1,false,0,null,null,"{IdentityMessages.SessionEnded}"]""", signatureOnly.ToJsonString(Unescaped));
        Assert.Equal($"""[1,false,0,null,null,"{IdentityMessages.Unsupported}"]""", dual.ToJsonString(Unescaped));
    }

    /// <summary>
    /// The card socket's LogIn ends with cmd 317 of cmd 100's very balances, one reading for both: the client keeps only a 317 to replay
    /// when a mini slot stops (WCH:364; GPM:1001-1006), and clears it on every loading screen (LoadingScene.ts:260). The minigame socket
    /// is told none.
    /// </summary>
    [Fact]
    public async Task A_generation_b_card_login_ends_with_cmd_317_of_cmd_100s_very_balances_and_the_minigame_socket_gets_none()
    {
        await using var host = new FakeHost(portal: "hitclub");
        host.Ledger.Hold(new PlayerBalances(42, 12_345, 7, 678, 3));
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());

        var userInfo = await ReceiveTextAsync(card);
        Assert.Equal(100, userInfo[1]!["cmd"]!.GetValue<long>());
        Assert.Equal("""{"vip":0,"gold":12345,"chip":0,"safe":678}""", userInfo[1]!["As"]!.ToJsonString());
        Assert.Equal(GenerationBNews, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal($$"""[5,{"cmd":317,"As":{{userInfo[1]!["As"]!.ToJsonString()}}}]""", (await ReceiveTextAsync(card)).ToJsonString());
        // One reading: the ledger was asked once for the LogIn.
        Assert.Equal(1, host.Ledger.Reads);

        // The minigame socket: [1, true], then the pong of its first ping — no 317 between.
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());
        await SendTextRawAsync(mini, """["7","MiniGame","1",1]""");
        Assert.Equal("""[6,0,1]""", (await ReceiveTextAsync(mini)).ToJsonString());
    }

    /// <summary>
    /// The Live socket's LogIn (Live L4a): [1, true] and no balance read. No frame of the gen-B Live wire carries balances; a Sunwin live
    /// page's LogIn reads them for its cmd 100, and the gen-B Live zone is served where that page's is (the portals' lead, 14/12).
    /// </summary>
    [Fact]
    public async Task A_generation_b_live_socket_login_reads_no_balance()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var live = await host.ConnectJwtAsync("/ws/live", "ws_fake");

        await SendTextRawAsync(live, """[1,"MiniGame2","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");

        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(live)).ToJsonString());
        Assert.Equal(0, host.Ledger.Reads);
    }

    [Theory]
    [InlineData("sg_ended_expired", LoginEnd.Expired, 105)]
    [InlineData("sg_ended_idle", LoginEnd.Idle, 105)]
    [InlineData("sg_ended_signed_out", LoginEnd.SignedOut, 0)]
    [InlineData("sg_ended_replaced", LoginEnd.Replaced, 0)]
    [InlineData("sg_ended_replayed", LoginEnd.RefreshTokenReplayed, 0)]
    [InlineData("sg_ended_maintenance", LoginEnd.Maintenance, 0)]
    public async Task A_generation_b_login_past_its_time_is_refused_with_code_105_on_both_sockets_and_any_other_end_with_0(
        string signature, LoginEnd end, int code)
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");

        await SendTextRawAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{signature}}","reconnect":true}]""");
        await SendTextRawAsync(mini, $$"""[1,"MiniGame","","",{"agentId":"1","accessToken":"{{signature}}","reconnect":true}]""");

        // WHB:428-430: 105 is the client's own "token expired" — the page back to its sign-in, once (BS:89-91, 145-170) —; the words
        // stay at the last element for every code.
        var expected = $"""[1,false,{code},null,null,"{IdentityMessages.WhyLoginEnded(end)}"]""";
        Assert.Equal(expected, (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal(expected, (await ReceiveTextAsync(mini)).ToJsonString(Unescaped));
    }

    [Theory]
    [InlineData(LoginEnd.Replaced, 4)]
    [InlineData(LoginEnd.Locked, 2)]
    [InlineData(LoginEnd.AdminEnded, 2)]
    [InlineData(LoginEnd.RefreshTokenReplayed, 2)]
    [InlineData(LoginEnd.SignedOut, 0)]
    [InlineData(LoginEnd.Maintenance, 0)]
    public async Task A_generation_b_kick_tells_the_card_socket_its_code_and_logs_the_minigame_out_without_a_word(LoginEnd end, int code)
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBUserInfo, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBNews, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBLoginBalances, (await ReceiveTextAsync(card)).ToJsonString());
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        // MGN:537-560: 4 another device, 2 removed from the system, anything else "logged out".
        Assert.Equal($"[2,true,{code}]", (await ReceiveTextAsync(card)).ToJsonString());
        await SendTextRawAsync(mini, """[2,"MiniGame"]""");
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(mini)).ToJsonString());
        // Only an end by time closes the sockets: this one stays for the next LogIn.
        await SendTextRawAsync(card, """["7","Simms","1",5]""");
        Assert.Equal("[6,0,5]", (await ReceiveTextAsync(card)).ToJsonString());
    }

    [Theory]
    [InlineData(LoginEnd.Expired)]
    [InlineData(LoginEnd.Idle)]
    public async Task A_generation_b_login_that_ends_by_time_tells_both_sockets_105_once_and_closes_them(LoginEnd end)
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBUserInfo, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBNews, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBLoginBalances, (await ReceiveTextAsync(card)).ToJsonString());
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        // WHB:428-429 on both sockets: the page's onTokenExpired, once (BS:145-147), whichever reads it first. Then the close, the
        // frame sent before it: nothing else between.
        var expected = $"""[1,false,105,null,null,"{IdentityMessages.WhyLoginEnded(end)}"]""";
        Assert.Equal(expected, (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "kicked"), await ReceiveCloseAsync(card));
        Assert.Equal(expected, (await ReceiveTextAsync(mini)).ToJsonString(Unescaped));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "kicked"), await ReceiveCloseAsync(mini));
    }

    [Fact]
    public async Task A_generation_b_lobby_is_pushed_the_ticker_as_cmd_104_and_moved_balances_as_cmd_317_and_its_minigame_socket_neither()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await LogInGenerationBAsync(host);
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());

        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 9, safe: 300, safeSeq: 9));

        // WCH:349-353 keeps bcm; BS:287-299 and MGN:873-884 read As, the ledger's balances after the move.
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":["Chào mừng"],"na":0}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        // And the line itself, cmd 10: the bcm the client keeps is read by nothing (BroadCast.ts:94-97, no caller).
        Assert.Equal("""[5,{"cmd":10,"mgs":"Chào mừng"}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":317,"As":{"vip":0,"gold":700,"chip":0,"safe":300}}]""", (await ReceiveTextAsync(card)).ToJsonString());
        // A balance request after the push shows no older balances than it did (the read says 1,000 at position 1).
        await SendTextRawAsync(card, """[6,"Simms","channelPlugin",{"cmd":310}]""");
        Assert.Equal("""[5,{"cmd":310,"As":{"vip":0,"gold":700,"chip":0,"safe":300}}]""", (await ReceiveTextAsync(card)).ToJsonString());
        await SendTextRawAsync(mini, """[2,"MiniGame"]""");
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(mini)).ToJsonString());
    }

    [Fact]
    public async Task A_generation_b_lobby_is_shown_the_ticker_lines_once_a_change_and_never_for_a_bell_or_news_event()
    {
        // The marquee is cmd 10 (one frame a line): the cmd 104 of the same change is kept and drawn by nothing. A mail or news event
        // takes the same push path, and must not run the marquee again — the player would see the same lines over and over.
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await LogInGenerationBAsync(host);

        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Bảo trì 22h", "Nạp tặng 10%"]));
        Assert.Equal(
            """[5,{"cmd":104,"ur":0,"bcm":["Bảo trì 22h","Nạp tặng 10%"],"na":0}]""",
            (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":10,"mgs":"Bảo trì 22h"}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":10,"mgs":"Nạp tặng 10%"}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));

        // A mail: the bell (SERVER_MESSAGE t=3) and the cmd 104 that carries it, and NOT the lines again.
        await host.Bus.DeliverAsync(new PlayerInboxChanged(42, UnreadMail: 1, NewNews: true));
        Assert.Equal(
            """[5,{"cmd":104,"ur":1,"bcm":["Bảo trì 22h","Nạp tặng 10%"],"na":1}]""",
            (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":7,"t":3}]""", (await ReceiveTextAsync(card)).ToJsonString());

        // The lines changed again: shown again, this one line only.
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chúc mừng năm mới"]));
        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":["Chúc mừng năm mới"],"na":1}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
        Assert.Equal("""[5,{"cmd":10,"mgs":"Chúc mừng năm mới"}]""", (await ReceiveTextAsync(card)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task Every_news_published_nudges_a_generation_b_lobby_to_count_its_inbox_again()
    {
        // This wire's bell is the inbox's REST count (ISocketDialect.CountsInboxByItself): the clients drop cmd 104's ur and na
        // (WCH:349-353), and the lobby shows inbox_user + inbox_system (LVC:1433) — the admin's news among them (ticket 01 of batch 4,
        // item 5). So EVERY publish is nudged, not only the first: the news mark lights once and never falls, so it says nothing about
        // the second item, and a nudge only makes the client ask.
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await LogInGenerationBAsync(host);

        await host.Bus.DeliverAsync(new LobbyNewsPublished());

        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":1}]""", (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal("""[5,{"cmd":7,"t":3}]""", (await ReceiveTextAsync(card)).ToJsonString());

        await host.Bus.DeliverAsync(new LobbyNewsPublished());

        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":1}]""", (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal("""[5,{"cmd":7,"t":3}]""", (await ReceiveTextAsync(card)).ToJsonString());
    }

    [Fact]
    public async Task A_binary_frame_on_the_generation_b_wire_closes_the_socket_with_1007()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");

        // Even the Sunwin client's ping, in MessagePack: this wire is JSON text only (WHB:419).
        await card.SendAsync(Heartbeat.Ping(1, binary: true), WebSocketMessageType.Binary, true, Ct);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, (await ReceiveCloseAsync(card)).Status);
    }

    [Theory]
    [InlineData("hitclub", "/ws/cardgame")]
    [InlineData("hitclub", "/ws/minigame-json")]
    [InlineData("hitclub", "/ws/dual")]
    [InlineData(null, "/ws/card")]
    [InlineData(null, "/ws/mini")]
    [InlineData(null, "/ws/live")]
    public async Task A_path_of_the_other_wire_is_not_served(string? portal, string path)
    {
        await using var host = new FakeHost(portal: portal);

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectJwtAsync(path, "ws_fake"));

        Assert.Contains("404", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_generation_b_opening_without_the_jwt_subprotocol_is_refused_even_with_the_handle_in_the_query()
    {
        await using var host = new FakeHost(portal: "hitclub");

        // ?token= is the Android build's (WSC:31-35): the web client never sends it, and this wire does not read it.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(CardPath, token: "ws_fake"));

        Assert.Contains("401", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>The card socket of player 42 logged in, its cmd 100, 104 and 317 taken.</summary>
    private static async Task<WebSocket> LogInGenerationBAsync(FakeHost host)
    {
        var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBUserInfo, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBNews, (await ReceiveTextAsync(card)).ToJsonString());
        Assert.Equal(GenerationBLoginBalances, (await ReceiveTextAsync(card)).ToJsonString());
        return card;
    }

    private static Task SendTextRawAsync(WebSocket socket, string frame) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, Ct);
}
