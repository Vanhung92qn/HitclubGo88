using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Platform.Core.Cluster;
using Platform.Core.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// The frames of the session's own that went behind the socket's dialect (step 1.3, docs/cong/KE-HOACH-HITCLUB-GO88.md §3.3), on
/// Sunwin's wire, in BOTH codecs where no test had them in both before: the refused lobby LogIn, the LogIn of a zone no socket
/// serves, the kick of the lobby with each reason (the minigame logged out without a word), and the frame that is not
/// [type, zone, …] as JSON text. The bytes are those the session sent before the dialects came.
/// </summary>
public sealed partial class SocketProtocolTests
{
    /// <summary>Each reason a login ends with, and the LogOut reason the lobby is told (GPM:576-656), in both codecs.</summary>
    public static TheoryData<LoginEnd, int, bool> KickedLobbies
    {
        get
        {
            var rows = new TheoryData<LoginEnd, int, bool>();
            foreach (var json in new[] { false, true })
            {
                rows.Add(LoginEnd.Replaced, 4, json);
                rows.Add(LoginEnd.RefreshTokenReplayed, 1, json);
                rows.Add(LoginEnd.Locked, 1, json);
                rows.Add(LoginEnd.AdminEnded, 1, json);
                rows.Add(LoginEnd.SignedOut, 0, json);
                rows.Add(LoginEnd.Expired, 0, json);
                rows.Add(LoginEnd.Idle, 0, json);
                rows.Add(LoginEnd.Maintenance, 0, json);
            }

            return rows;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_lobby_login_and_a_login_to_a_zone_no_socket_serves_are_told_with_their_words_at_index_5(bool json)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync();

        await SendAsync(socket, LogIn("Simms", "sg_ended_locked"), json);
        var locked = await ReceiveAsync(socket, json);
        await SendAsync(socket, LogIn("Lobby", "sg_fake"), json);
        var unserved = await ReceiveAsync(socket, json);

        // GPM:502-509: index 5 in an error popup. Upgraded with no subprotocol: the Sunwin client asks for none.
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.WhyLoginEnded(LoginEnd.Locked)}"]""", locked.ToJsonString(Unescaped));
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.Unsupported}"]""", unserved.ToJsonString(Unescaped));
        Assert.Null(socket.SubProtocol);
    }

    [Theory]
    [MemberData(nameof(KickedLobbies))]
    public async Task A_kick_tells_the_lobby_its_reason_and_logs_the_minigame_out_without_a_word(LoginEnd end, int reason, bool json)
    {
        await using var host = new FakeHost();
        using var lobby = await host.ConnectAsync();
        using var miniGame = await host.ConnectAsync("/ws/minigame");
        await SendAsync(lobby, LogIn("Simms", "sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(lobby, json)).ToJsonString());
        Assert.Equal(100, (await ReceiveAsync(lobby, json))[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(104, (await ReceiveAsync(lobby, json))[1]!["cmd"]!.GetValue<long>());
        await SendAsync(miniGame, LogIn("MiniGame", "sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(miniGame, json)).ToJsonString());

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        Assert.Equal($"[2,true,{reason}]", (await ReceiveAsync(lobby, json)).ToJsonString());
        // The minigame was told nothing (C4): the first frame it gets is its own LogOut's answer.
        await SendAsync(miniGame, Frame(2, "MiniGame"), json);
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(miniGame, json)).ToJsonString());
        // Whatever the end — a login past its time or idle among them: the generation-B wire's code 105 and its close are not
        // Sunwin's — the lobby's socket stays open for the next LogIn.
        await SendAsync(lobby, Ping(9), json);
        Assert.Equal("[6,9]", (await ReceiveAsync(lobby, json)).ToJsonString());
    }

    [Theory]
    [InlineData("""["1","Simms"]""")] // the type as text: the Sunwin client writes a number (Define.ts:1147-1153)
    [InlineData("""[1,2]""")]
    [InlineData("""[1]""")]
    [InlineData("""{"cmd":1}""")]
    public async Task A_json_frame_that_is_not_a_type_and_a_zone_closes_the_socket_with_1007(string frame)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync("/ws/cardgame-json");

        await socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, Ct);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, (await ReceiveCloseAsync(socket)).Status);
    }
}
