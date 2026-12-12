using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B wire (Hitclub, Go88: docs/cong/go88/HOP-DONG-DANG-NHAP.md §3) on a host of the hitclub portal, end to end
/// (step 1.3): its two paths, admission by the subprotocol <c>["jwt", token2]</c> answered <c>jwt</c>, JSON text only, the ping
/// <c>["7","Simms","1",n]</c>, the LogIn by <c>accessToken</c> and its answers, the LogOut, the kick — and none of Sunwin's paths.
/// What a host of that portal does not speak yet (cmd 100, 104, 317: step 2.2; the games: Pha 3) is sent to nobody. Client sources:
/// see <see cref="Realtime.Dialects.SimmsJsonSocketDialect"/>.
/// </summary>
public sealed partial class SocketProtocolTests
{
    private const string CardPath = "/ws/card";

    private const string MiniPath = "/ws/mini";

    [Fact]
    public async Task A_generation_b_socket_logs_in_by_its_access_token_pings_as_text_and_logs_out()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");

        // WSC:29-38: a browser that asked for subprotocols closes a socket that answers with none.
        Assert.Equal("jwt", card.SubProtocol);
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());

        // WHB:481-499: type and zone as text, n at index 3; the pong's n at index 2.
        await SendTextRawAsync(card, """["7","Simms","1",12]""");
        Assert.Equal("""[6,0,12]""", (await ReceiveTextAsync(card)).ToJsonString());

        // Zone requests no game of this wire serves yet, their type a number (the slots', SlotRequestHandle.ts:21) and as text (Tài
        // Xỉu's and Trên Dưới's): each read, then dropped — not closed as a malformed frame — and the LogOut after them, through the
        // same work loop, answers first.
        await SendTextRawAsync(card, """[6,"Simms","channelPlugin",{"cmd":310}]""");
        await SendTextRawAsync(card, """["6","Simms","channelPlugin",{"cmd":310}]""");
        await SendTextRawAsync(card, """[2,"Simms"]""");
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(card)).ToJsonString());

        // The minigame socket the same way, its zone "MiniGame" (WCH:252-270); its type as a number is read as well.
        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":true}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());
        await SendTextRawAsync(mini, """[7,"Simms","1",3]""");
        Assert.Equal("""[6,0,3]""", (await ReceiveTextAsync(mini)).ToJsonString());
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
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        // MGN:537-560: 4 another device, 2 removed from the system, anything else "logged out".
        Assert.Equal($"[2,true,{code}]", (await ReceiveTextAsync(card)).ToJsonString());
        await SendTextRawAsync(mini, """[2,"MiniGame"]""");
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(mini)).ToJsonString());
    }

    [Fact]
    public async Task A_generation_b_host_pushes_nothing_it_does_not_speak_yet()
    {
        await using var host = new FakeHost(portal: "hitclub");
        using var card = await host.ConnectJwtAsync(CardPath, "ws_fake");
        await SendTextRawAsync(card, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(card)).ToJsonString());

        // cmd 104 and 317 are step 2.2's, with cmd 100: the ticker changing and the balances moving send nothing.
        await host.Bus.DeliverAsync(new LobbyTickerChanged(["Chào mừng"]));
        await host.Bus.DeliverAsync(Balances(gold: 700, goldSeq: 9, safe: 300, safeSeq: 9));
        await SendTextRawAsync(card, """[2,"Simms"]""");

        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(card)).ToJsonString());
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

    private static Task SendTextRawAsync(WebSocket socket, string frame) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, Ct);
}
