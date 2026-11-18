using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Volta chat on the real game host and a real database (docs/HOP-DONG-VOLTA.md §10, docs/THIET-KE-VOLTA.md §B.3.5): the socket the
/// get-bid points both pages at (<c>/ws/sport</c>), spoken as r002/VoltaChatWebSocketHandler.ts speaks it — a login with the lobby's access
/// token, the room "volta" asked, a line sent as its page writes it (its text inside JSON inside the frame) and told back to everyone in the
/// room, its writer too; every field the page reads checked.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_volta_chat_logs_in_with_the_lobbys_token_tells_its_room_and_brings_a_line_back_to_everyone_in_it_its_writer_too()
    {
        await using var host = await HostAsync();
        var anh = await host.SignUpAsync("voltachat1", "anhvolta");
        var binh = await host.SignUpAsync("voltachat2", "binhvolta");
        host.Server.Services.GetRequiredService<ILivestreamChat>().Tell(Volta, "Minh Tú", "Khách đang lên tay");

        using var one = await VoltaChatAsync(host, anh.Tokens.WsToken);
        using var two = await VoltaChatAsync(host, binh.Tokens.WsToken);

        // Before the login, nothing is answered; then the login is.
        await SendVoltaTextAsync(one, """{"command":"fetchChatBox","roomName":"volta"}""");
        await SendVoltaTextAsync(one, $$"""{"command":"login","accessToken":"{{anh.Tokens.AccessToken}}","wsToken":"{{anh.Tokens.WsToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(one));
        await SendVoltaTextAsync(two, $$"""{"command":"login","accessToken":"{{binh.Tokens.AccessToken}}","wsToken":"{{binh.Tokens.WsToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(two));

        // A room of no game of this host is not answered; "volta" is: its history, the bot's line in it (the page shows live lines only
        // after a history of at least one: r002/VoltaChatView.ts:276-283).
        await SendVoltaTextAsync(one, """{"command":"fetchChatBox","roomName":"sportbook"}""");
        await SendVoltaTextAsync(one, """{"command":"fetchChatBox","roomName":"volta"}""");
        var box = JsonNode.Parse(await NextVoltaTextAsync(one))!;
        Assert.Equal(("fetchChatBox", "volta"), (box["command"]!.GetValue<string>(), box["roomName"]!.GetValue<string>()));
        var history = box["messages"]!.AsArray();
        Assert.Equal(("Minh Tú", "Khách đang lên tay", 0), SaidOf(history[^1]!));
        await SendVoltaTextAsync(two, """{"command":"fetchChatBox","roomName":"volta"}""");
        Assert.Equal("fetchChatBox", JsonNode.Parse(await NextVoltaTextAsync(two))!["command"]!.GetValue<string>());

        // A ping, then a line as the page writes it: trimmed, kept, told to both — its writer too (the page never shows its own first).
        await SendVoltaTextAsync(one, """[7,"Simms",1,0]""");
        await SendVoltaTextAsync(one, VoltaLine("  Nhà thắng nhé  "));
        foreach (var page in new[] { one, two })
        {
            var told = JsonNode.Parse(await NextVoltaTextAsync(page))!;
            Assert.Equal(("chat", "volta"), (told["command"]!.GetValue<string>(), told["roomName"]!.GetValue<string>()));
            Assert.Equal(("anhvolta", "Nhà thắng nhé", 0), SaidOf(told));
        }

        // A line longer than the page's box (50) is not kept, not told: the next line told is the one after it.
        await SendVoltaTextAsync(one, VoltaLine(new string('x', 51)));
        await SendVoltaTextAsync(one, VoltaLine("Khách 1-0"));
        Assert.Equal(("anhvolta", "Khách 1-0", 0), SaidOf(JsonNode.Parse(await NextVoltaTextAsync(two))!));

        // A page that comes reads the room's lines from the database: the player's lines with the bot's.
        using var three = await VoltaChatAsync(host, binh.Tokens.WsToken);
        await SendVoltaTextAsync(three, $$"""{"command":"login","accessToken":"{{binh.Tokens.AccessToken}}","wsToken":"{{binh.Tokens.WsToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(three));
        await SendVoltaTextAsync(three, """{"command":"fetchChatBox","roomName":"volta"}""");
        var later = JsonNode.Parse(await NextVoltaTextAsync(three))!["messages"]!.AsArray().Select(line => SaidOf(line!)).ToList();
        Assert.Equal(
            [("Minh Tú", "Khách đang lên tay", 0), ("anhvolta", "Nhà thắng nhé", 0), ("anhvolta", "Khách 1-0", 0)],
            later.TakeLast(3));

        // The 325 page's room on the same socket path: its own history (none of 313's lines), under its own name (r000/JVoltaConfig.ts:28).
        using var balanced = await VoltaChatAsync(host, binh.Tokens.WsToken);
        await SendVoltaTextAsync(balanced, $$"""{"command":"login","accessToken":"{{binh.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(balanced));
        await SendVoltaTextAsync(balanced, """{"command":"fetchChatBox","roomName":"volta_balanced"}""");
        var balancedBox = JsonNode.Parse(await NextVoltaTextAsync(balanced))!;
        Assert.Equal("volta_balanced", balancedBox["roomName"]!.GetValue<string>());
        Assert.DoesNotContain(balancedBox["messages"]!.AsArray(), line => SaidOf(line!).Text == "Nhà thắng nhé");

        // A token that stands for nobody: the error the page logs, and the socket closed.
        using var junk = await VoltaChatAsync(host, "x");
        await SendVoltaTextAsync(junk, """{"command":"login","accessToken":"junk","wsToken":"x"}""");
        Assert.Equal("""{"command":"error"}""", await NextVoltaTextAsync(junk));
        var buffer = new byte[256];
        Assert.Equal(WebSocketMessageType.Close, (await junk.ReceiveAsync(buffer, Ct)).MessageType);
    }

    private static Task<WebSocket> VoltaChatAsync(GameHostOverDatabase host, string wsToken) =>
        host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/sport?token={wsToken}"), Ct);

    /// <summary>A line as r002/VoltaChatController.ts:67-69 sends it: <c>message</c> is <c>JSON.stringify({chatContent})</c>.</summary>
    private static string VoltaLine(string text) =>
        new JsonObject
        {
            ["command"] = "chat",
            ["roomName"] = "volta",
            ["message"] = new JsonObject { ["chatContent"] = text }.ToJsonString(),
        }.ToJsonString();

    /// <summary>A line as the page reads it (r002/VoltaChatController.ts:92-121): its writer, the text inside its message, its rank.</summary>
    private static (string From, string Text, int Top) SaidOf(JsonNode line) =>
        (line["fromUser"]!.GetValue<string>(),
         JsonNode.Parse(line["message"]!.GetValue<string>())!["chatContent"]!.GetValue<string>(),
         line["top"]!.GetValue<int>());

    private static Task SendVoltaTextAsync(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, Ct);

    /// <summary>The next text frame, within 30 s.</summary>
    private static async Task<string> NextVoltaTextAsync(WebSocket socket)
    {
        string? next = null;
        await ReceiveVoltaTextAsync(socket, text =>
        {
            next = text;
            return true;
        });
        return next!;
    }
}
