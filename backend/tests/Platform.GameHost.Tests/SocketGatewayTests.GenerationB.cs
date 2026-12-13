using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen B card socket on the real database (step 1.3; docs/cong/go88/HOP-DONG-DANG-NHAP.md §3): a login a real sign-up made, carried
/// as the web client carries it — the handle after <c>jwt</c> in <c>Sec-WebSocket-Protocol</c> (WSC:29-38), the credential as the LogIn's
/// <c>accessToken</c> (LS:615-620) — then the client's own ping. Until step 2.2 the host says nothing after <c>[1,true]</c>: the next frame
/// is the pong.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_card_socket_admits_a_real_login_by_its_jwt_subprotocol_and_logs_it_in_by_its_access_token()
    {
        // The fixture's databases carry Sunwin's stamp: the host is told it runs on a hitclub one (PortalGuard reads the stamp elsewhere).
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub")));
        var player = await host.SignUpAsync("genbcard01", "genbshow1");

        // The real handle anywhere but the subprotocol is no handle: a profile with isSubProtocol off (WSC:31) gets every socket refused.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync("card", player.Tokens.WsToken, json: true));
        Assert.Contains("401", refused.Message, StringComparison.Ordinal);

        using var wrong = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(wrong, """[1,"Simms","","",{"agentId":"1","accessToken":"sg_AAAAAAAAAAAAAAAAAAAAAA","reconnect":false}]""");
        Assert.StartsWith("""[1,false,0,null,null,""", await ReceiveTextAsync(wrong), StringComparison.Ordinal);

        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        Assert.Equal("jwt", card.SubProtocol);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));

        // WHB:481-499: the type and the round as text, every 5 s.
        await SendTextAsync(card, """["7","Simms","1",3]""");
        Assert.Equal("[6,0,3]", await ReceiveTextAsync(card));
    }

    private static async Task<WebSocket> ConnectJwtAsync(GameHostOverDatabase host, string handle)
    {
        var client = host.Server.CreateWebSocketClient();
        client.SubProtocols.Add("jwt");
        client.SubProtocols.Add(handle);
        return await client.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws/card"), Ct);
    }

    private static Task SendTextAsync(WebSocket socket, string frame) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, endOfMessage: true, Ct);

    private static async Task<string> ReceiveTextAsync(WebSocket socket)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var buffer = new byte[64 * 1024];
        var length = 0;
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            length += result.Count;
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(buffer, 0, length);
            }
        }
    }
}
