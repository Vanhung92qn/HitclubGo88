using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B bell (ticket C, C1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.6) on the real database: the client's bell is the inbox's
/// REST count, which SERVER_MESSAGE <c>t=3</c> on the card socket asks again (Go88 T642/WSCardGameHandle.ts:433-435, Hitclub
/// T643:432-434) — cmd 104's <c>ur</c> it reads for nothing. A mail written to <c>lobby.mail</c> tells the lobby at its commit: cmd 104,
/// then <c>[5,{"cmd":7,"t":3}]</c>, each time the unread mails rise; a mail read or deleted lowers them without a <c>t=3</c>.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_is_told_each_mail_that_arrives_by_server_message_t3_and_nothing_when_its_mail_is_read()
    {
        await using var host = await GenerationBHostAsync();
        await host.StartBusAsync();
        var player = await host.SignUpAsync("genbmail01", "genbmailshow1");
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        var mailbox = new LobbyMailbox(host.Db.App);

        var first = Assert.IsType<MailSending.Sent>(await mailbox.SendAsync("genbmail01", "Một", "Thư một.", "the tests", Ct)).MailId;

        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":7,"t":3}]""", await ReceiveTextAsync(card));

        // Read: the unread mails fall, cmd 104 says so, and no t=3 — the next frame is the answer to a ping.
        Assert.True(await mailbox.MarkReadAsync(player.PlayerId, first, Ct));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        await SendTextAsync(card, """["7","Simms","1",3]""");
        Assert.Equal("[6,0,3]", await ReceiveTextAsync(card));

        // Another mail: they rise again, and the lobby is told again.
        await mailbox.SendAsync("genbmail01", "Hai", "Thư hai.", "the tests", Ct);
        Assert.Equal("""[5,{"cmd":104,"ur":1,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":7,"t":3}]""", await ReceiveTextAsync(card));
    }
}
