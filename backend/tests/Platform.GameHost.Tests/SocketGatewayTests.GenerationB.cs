using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen B card socket on the real database (steps 1.3 and 2.2; docs/cong/go88/HOP-DONG-DANG-NHAP.md §3-§4): a login a real sign-up
/// made, carried as the web client carries it — the handle after <c>jwt</c> in <c>Sec-WebSocket-Protocol</c> (WSC:29-38), the
/// credential as the LogIn's <c>accessToken</c> (LS:615-620) — then the lobby's frames: cmd 100 and 104 after <c>[1,true]</c>, cmd 317
/// when the ledger moves the balances, cmd 310's answer, each balance as the ledger's own row holds it; and code 105 for a login past
/// its time — at its LogIn, and on every socket (the Live one since Live L4a), then closed, when the sweep finds it ended while they
/// were open (the lead's S1).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_card_socket_admits_a_real_login_by_its_jwt_subprotocol_and_logs_it_in_by_its_access_token()
    {
        await using var host = await GenerationBHostAsync();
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
        // LS:651-706: the lobby opens on cmd 100 — its balances the ledger's rows, the grant of the sign-up — then the ticker.
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // WHB:481-499: the type and the round as text, every 5 s.
        await SendTextAsync(card, """["7","Simms","1",3]""");
        Assert.Equal("[6,0,3]", await ReceiveTextAsync(card));
    }

    [Fact]
    public async Task A_generation_b_lobby_is_pushed_a_ledger_transfer_as_cmd_317_and_answers_cmd_310_with_what_the_ledger_holds()
    {
        await using var host = await GenerationBHostAsync();
        await host.StartBusAsync();
        var player = await host.SignUpAsync("genbcard02", "genbshow2");
        // A verified number since the sign-up: read at the LogIn, cmd 100's pvr (BS:319).
        await using (var link = host.Db.Admin.CreateCommand(
            $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) VALUES ({player.PlayerId}, 1, '84912345678', 1, 1, now())"))
        {
            await link.ExecuteNonQueryAsync(Ct);
        }

        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: true), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        await using var consumer = await host.StartLedgerConsumerAsync();
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        var safe = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player.PlayerId, Ct);

        // The ledger commits; the worker's consumer publishes; the bus carries it; the lobby is pushed cmd 317 (BS:287-299).
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("transfer:genbcard02:to-safe"), TransactionKind.Transfer, [new Posting(main, -1_000), new Posting(safe, 1_000)]),
            Ct);

        var (gold, held) = await LedgerBalancesAsync(host, player.PlayerId);
        Assert.Equal((Grant - 1_000, 1_000), (gold, held));
        Assert.Equal($$$"""[5,{"cmd":317,"As":{"vip":0,"gold":{{{gold}}},"chip":0,"safe":{{{held}}}}}]""", await ReceiveTextAsync(card));

        // CGR:146-154: on every focus regained, answered as cmd 310 with the ledger's balances read for it.
        await SendTextAsync(card, """[6,"Simms","channelPlugin",{"cmd":310}]""");
        Assert.Equal($$$"""[5,{"cmd":310,"As":{"vip":0,"gold":{{{gold}}},"chip":0,"safe":{{{held}}}}}]""", await ReceiveTextAsync(card));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("idle")]
    public async Task A_generation_b_login_past_its_lifetime_or_idle_too_long_is_refused_with_code_105(string end)
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync(end == "expired" ? "genbcard03" : "genbcard04", "genbshow3");
        if (end == "expired")
        {
            host.Clock.Advance(LoginPolicy.LoginLifetime + TimeSpan.FromSeconds(1));
            // In use until the end: only its lifetime ended it, not idleness.
            await using var used = host.Db.Admin.CreateCommand($"UPDATE identity.login SET last_used_at = $1 WHERE player_id = {player.PlayerId}");
            used.Parameters.Add(new Npgsql.NpgsqlParameter { Value = host.Clock.GetUtcNow() });
            await used.ExecuteNonQueryAsync(Ct);
        }
        else
        {
            host.Clock.Advance(LoginPolicy.IdleLimit + TimeSpan.FromSeconds(1));
        }

        // The opening is admitted whatever the login's state (the LogIn decides, and says why).
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":true}]""");

        // WHB:428-430: the client's own "token expired" — the page back to its sign-in (BS:145-170).
        var words = IdentityMessages.WhyLoginEnded(end == "expired" ? LoginEnd.Expired : LoginEnd.Idle);
        Assert.Equal($"""[1,false,105,null,null,"{words}"]""", Unescape(await ReceiveTextAsync(card)));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("idle")]
    public async Task A_generation_b_login_the_sweep_finds_ended_by_time_tells_each_open_socket_105_once_then_closes_it(string end)
    {
        // The sweep run by the test, its own timer at 300 s: a round that checked before the clock moved would record the login's use
        // after it, and the login would never be found idle.
        await using var host = await GenerationBHostAsync(sweepSeconds: 300);
        var player = await host.SignUpAsync(end == "expired" ? "genbcard05" : "genbcard06", "genbshow5");
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        using var mini = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/mini");
        using var live = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/live");
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        await SendTextAsync(mini, $$"""[1,"MiniGame","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(mini));
        // The Live socket (Live L4a): tokenExpireCallback is set on it too (WSLiveGamesHandle.ts:105).
        await SendTextAsync(live, $$"""[1,"MiniGame2","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(live));
        if (end == "expired")
        {
            host.Clock.Advance(LoginPolicy.LoginLifetime + TimeSpan.FromSeconds(1));
            // In use until the end: only its lifetime ended it, not idleness.
            await using var used = host.Db.Admin.CreateCommand($"UPDATE identity.login SET last_used_at = $1 WHERE player_id = {player.PlayerId}");
            used.Parameters.Add(new Npgsql.NpgsqlParameter { Value = host.Clock.GetUtcNow() });
            await used.ExecuteNonQueryAsync(Ct);
        }
        else
        {
            host.Clock.Advance(LoginPolicy.IdleLimit + TimeSpan.FromSeconds(1));
        }

        await host.Services.GetServices<IHostedService>().OfType<LoginSweep>().Single().SweepAsync(Ct);

        // WHB:428-429 on each socket — the page's onTokenExpired, once whichever it reads first (BS:145-147) —, then the close, the
        // frame sent before it: nothing between, nothing after.
        var words = IdentityMessages.WhyLoginEnded(end == "expired" ? LoginEnd.Expired : LoginEnd.Idle);
        foreach (var socket in new[] { card, mini, live })
        {
            Assert.Equal($"""[1,false,105,null,null,"{words}"]""", Unescape(await ReceiveTextAsync(socket)));
            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "kicked"), await ReceiveCloseFrameAsync(socket));
        }
    }

    /// <summary>
    /// The fixture's databases carry Sunwin's stamp: the host is told it runs on a hitclub one (PortalGuard reads the stamp elsewhere).
    /// <paramref name="services"/>: registrations of the test's own after it (a real clock, a store that fails).
    /// </summary>
    private Task<GameHostOverDatabase> GenerationBHostAsync(
        int? sweepSeconds = null, IReadOnlyDictionary<string, string>? settings = null, Action<IServiceCollection>? services = null) =>
        HostAsync(
            sweepSeconds,
            settings: new Dictionary<string, string>(settings ?? new Dictionary<string, string>()) { [Portal.ConfigurationKey] = "hitclub" },
            services: registered =>
            {
                registered.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services?.Invoke(registered);
            });

    /// <summary>
    /// cmd 317 as BS:287-299 reads it, its balances the ledger's rows now: the one a card socket's LogIn ends with, as its cmd 100 told
    /// them (HOP-DONG-DANG-NHAP.md §4.2), and each push after the ledger moved them.
    /// </summary>
    private static async Task<string> BalancesPushedAsync(GameHostOverDatabase host, long playerId)
    {
        var (gold, safe) = await LedgerBalancesAsync(host, playerId);
        return $$$"""[5,{"cmd":317,"As":{"vip":0,"gold":{{{gold}}},"chip":0,"safe":{{{safe}}}}}]""";
    }

    /// <summary>Main and safe as the ledger's own rows hold them.</summary>
    private static async Task<(long Gold, long Safe)> LedgerBalancesAsync(GameHostOverDatabase host, long playerId) =>
        (await host.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE owner_id = {playerId} AND kind = {(short)AccountKind.PlayerMain}"),
            await host.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE owner_id = {playerId} AND kind = {(short)AccountKind.PlayerSafe}"));

    /// <summary>cmd 100 as BS:305-346 reads it, its balances read from the ledger's rows (§4.2).</summary>
    private static async Task<string> UserInfoAsync(GameHostOverDatabase host, long playerId, bool verified)
    {
        var (gold, safe) = await LedgerBalancesAsync(host, playerId);
        var id = playerId.ToString(CultureInfo.InvariantCulture);
        return $$"""[5,{"cmd":100,"As":{"vip":0,"gold":{{gold}},"chip":0,"safe":{{safe}}},"id":{{id}},"uid":"{{id}}","u":"{{id}}","a":"{{AvatarNames.Of(AvatarNames.IdFor(playerId, null))}}","pvr":{{(verified ? "true" : "false")}},"bcm":[]}]""";
    }

    private static string Unescape(string frame) => System.Text.Json.Nodes.JsonNode.Parse(frame)!.ToJsonString(Unescaped);

    private static async Task<WebSocket> ConnectJwtAsync(GameHostOverDatabase host, string handle, string path = "/ws/card")
    {
        var client = host.Server.CreateWebSocketClient();
        client.SubProtocols.Add("jwt");
        client.SubProtocols.Add(handle);
        return await client.ConnectAsync(new Uri(host.Server.BaseAddress, path), Ct);
    }

    /// <summary>The next message, which must be the close: its status and reason.</summary>
    private static async Task<(WebSocketCloseStatus? Status, string? Reason)> ReceiveCloseFrameAsync(WebSocket socket)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var result = await socket.ReceiveAsync(new byte[1024], timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        return (socket.CloseStatus, socket.CloseStatusDescription);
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
