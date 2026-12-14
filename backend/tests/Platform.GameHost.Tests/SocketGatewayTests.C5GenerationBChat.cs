namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 chat socket on each wire (step C5 of docs/cong/THIET-KE-C5-DOI-B.md, D7–D8), on the real database: a generation-B page opens
/// its chat with the lobby's signature, as its game socket, and is told a PONG for each PING; any other token — Sunwin's agent ticket too,
/// or the signature of a login that signed out — is 401. A Sunwin page's chat is as it was: its agent ticket, its PING dropped, a
/// generation-B signature 401.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_c5_chat_opens_with_the_signature_answers_each_ping_and_refuses_any_other_token_with_401()
    {
        await using var host = await C5GenerationBHostAsync();
        var player = await host.SignUpAsync("c5genb21", "c5genbtalk1");

        using (var chat = await ChatAsync(host, player.Tokens.Signature, "xd_77786"))
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", (await ReceiveC5Async(chat)).ToJsonString());

            // Its pings, each answered at once — well before the keep-alive's 30 s.
            for (var ping = 0; ping < 2; ping++)
            {
                await SendC5Async(chat, """{"type":"PING"}""");
                Assert.Equal("""{"type":"PONG"}""", (await ReceiveC5Async(chat)).ToJsonString());
            }
        }

        // No token, one that is none, Sunwin's agent ticket of a live login: nobody on this wire — no upgrade.
        foreach (var token in new[] { "", "not-a-signature", await TicketOfAsync(host, player) })
        {
            var refused = await Assert.ThrowsAnyAsync<Exception>(() => ChatAsync(host, token, "xd_77786"));
            Assert.Contains("401", refused.Message, StringComparison.Ordinal);
        }

        // The signature of a login that signed out: 401 too.
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, player.Tokens.AccessToken, Ct);
        var ended = await Assert.ThrowsAnyAsync<Exception>(() => ChatAsync(host, player.Tokens.Signature, "xd_77786"));
        Assert.Contains("401", ended.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sunwin_c5_chat_drops_its_ping_and_refuses_a_generation_b_signature_with_401()
    {
        await using var host = await C5HostAsync();
        var player = await host.SignUpAsync("c5genb22", "c5genbtalk2");

        using (var chat = await ChatAsync(host, await TicketOfAsync(host, player), "bau_cua_77784"))
        {
            // The ping is dropped: the first thing told is the room.
            await SendC5Async(chat, """{"type":"PING"}""");
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", (await ReceiveC5Async(chat)).ToJsonString());
        }

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ChatAsync(host, player.Tokens.Signature, "bau_cua_77784"));
        Assert.Contains("401", refused.Message, StringComparison.Ordinal);
    }
}
