using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;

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

    /// <summary>
    /// What the generation-B chat reads beyond Sunwin's frames (step C5b, §2.8), on the real database and the real room: who the page is
    /// and the room's least balance in BACK_ROOM_DATA — the very rule its lines are refused under —, who said each line and each tip (its
    /// player's id as text; a bot's line none), and a refusal by its own kind: a word too long as before, a ban as USER_BLOCKED, a flood
    /// of lines as RATE_LIMIT_EXCEEDED.
    /// </summary>
    [Fact]
    public async Task A_generation_b_c5_chat_tells_who_said_each_line_the_rooms_least_balance_and_a_ban_or_a_flood_by_its_kind()
    {
        await using var host = await C5GenerationBHostAsync(new LivestreamChatRoom(EchoGame.Id, "bau_cua_77784", new LivestreamChatRules(50_001, 100, 8)));
        Assert.NotNull(await new Platform.Infrastructure.Games.GameSwitchStore(host.Db.App).SetAsync(EchoGame.Id, open: true, "the tests", "open for the tests", Ct));
        var alice = await host.SignUpAsync("c5genb31", "c5genbtalk31");
        var bob = await host.SignUpAsync("c5genb32", "c5genbtalk32");
        using var aliceChat = await ChatAsync(host, alice.Tokens.Signature, "bau_cua_77784");
        using var bobChat = await ChatAsync(host, bob.Tokens.Signature, "bau_cua_77784");

        await SendC5Async(aliceChat, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal(
            $$$"""{"type":"BACK_ROOM_DATA","body":{"messages":[],"memberId":"{{{alice.PlayerId}}}","minBalance":50001}}""",
            (await ReceiveChatAsync(aliceChat)).ToJsonString());
        await SendC5Async(bobChat, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal($"{bob.PlayerId}", (await ReceiveChatAsync(bobChat))["body"]!["memberId"]!.GetValue<string>());

        // A line: to the whole room, its sender named — Alice's page marks it hers, Bob's another's.
        var line = $$$"""{"type":"BACK_MESSAGE","body":{"senderFullName":"c5genbtalk31","type":"MESSAGE","message":"xin chao","memberId":"{{{alice.PlayerId}}}"}}""";
        await SendC5Async(aliceChat, """{"type":"FRONT_MESSAGE","body":{"message":"xin chao","type":"MESSAGE"}}""");
        Assert.Equal(line, (await ReceiveChatAsync(aliceChat)).ToJsonString());
        Assert.Equal(line, (await ReceiveChatAsync(bobChat)).ToJsonString());

        // A tip at the desk: its line kept in the tip's transaction, read back with its player.
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        for (var waited = TimeSpan.Zero; desk.TableOf(EchoGame.Id) is null; waited += TimeSpan.FromMilliseconds(100))
        {
            Assert.True(waited < TimeSpan.FromSeconds(10), "The tables were not read in 10 s.");
            await Task.Delay(100, Ct);
        }

        var session = await host.Identity.AuthenticateAccessTokenAsync(alice.Tokens.AccessToken, Ct);
        Assert.Equal(LiveTipFate.Taken, (await desk.TipAsync(EchoGame.Id, session!, 10_000, Ct)).Fate);
        var tip = $$$"""{"type":"BACK_USER_EVENT","body":{"senderFullName":"c5genbtalk31","type":"DEALER_TIPS","message":"10000-10K","memberId":"{{{alice.PlayerId}}}"}}""";
        Assert.Equal(tip, (await ReceiveChatAsync(aliceChat)).ToJsonString());
        Assert.Equal(tip, (await ReceiveChatAsync(bobChat)).ToJsonString());

        // A page that comes: the history, each line named, itself and the room's least balance.
        var carol = await host.SignUpAsync("c5genb33", "c5genbtalk33");
        using (var carolChat = await ChatAsync(host, carol.Tokens.Signature, "bau_cua_77784"))
        {
            await SendC5Async(carolChat, """{"type":"FRONT_ROOM_DATA"}""");
            Assert.Equal(
                $$$"""{"type":"BACK_ROOM_DATA","body":{"messages":[{"senderFullName":"c5genbtalk31","type":"MESSAGE","message":"xin chao","memberId":"{{{alice.PlayerId}}}"},"""
                + $$$"""{"senderFullName":"c5genbtalk31","type":"DEALER_TIPS","message":"10000-10K","memberId":"{{{alice.PlayerId}}}"}],"memberId":"{{{carol.PlayerId}}}","minBalance":50001}}""",
                (await ReceiveChatAsync(carolChat)).ToJsonString());
        }

        // A bot's line names nobody: no page takes it for its own.
        host.Services.GetRequiredService<ILivestreamChat>().Tell(EchoGame.Id, "botnho", "chao ca nha");
        Assert.Equal(
            """{"type":"BACK_MESSAGE","body":{"senderFullName":"botnho","type":"MESSAGE","message":"chao ca nha"}}""",
            (await ReceiveChatAsync(aliceChat)).ToJsonString());

        // A word longer than 8: as before. Then the admin's chat ban: USER_BLOCKED, its sender alone told.
        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"abcdefghijk","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", KindOf(await ReceiveChatAsync(bobChat, "BACK_ERROR")));
        await using (var mute = host.Db.Admin.CreateCommand(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({bob.PlayerId}, 3, NULL, NULL, 'kiểm tra', 1)"))
        {
            Assert.Equal(1, await mute.ExecuteNonQueryAsync(Ct));
        }

        await host.Services.GetRequiredService<PlayerRestrictions>().ReadAsync(Ct);
        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"hello","type":"MESSAGE"}}""");
        Assert.Equal("USER_BLOCKED", KindOf(await ReceiveChatAsync(bobChat, "BACK_ERROR")));

        // A flood: three lines, then one every 2 s (LivestreamChat.LineBudget) — six at once spend it, RATE_LIMIT_EXCEEDED.
        for (var said = 0; said < 6; said++)
        {
            await SendC5Async(aliceChat, $$$"""{"type":"FRONT_MESSAGE","body":{"message":"dong {{{said}}}","type":"MESSAGE"}}""");
        }

        Assert.Equal("RATE_LIMIT_EXCEEDED", KindOf(await ReceiveChatAsync(aliceChat, "BACK_ERROR")));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id = {bob.PlayerId}"));
    }

    private static string KindOf(JsonObject error) => error["body"]!["type"]!.GetValue<string>();
}
