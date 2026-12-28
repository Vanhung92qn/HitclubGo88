using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.Ledger.Tests.Keno.TwentyOfEighty;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno 2415's chat on a generation-B host's MINIGAME socket (docs/cong/go88/HOP-DONG-KENO.md §6), spoken as the page speaks it —
/// <c>["6","MiniGame","kenoChatPlugin",{cmd, mgs}]</c> (T126/KenoChatHandler.ts:19-49) — and read as it reads it (KC:693-732; CKC:82-109):
/// 1205 answered the room's newest lines and tickets by time, a ticket's <c>mgs</c> the JSON text of its body; a bet's ticket told after its
/// COMMIT to every page listening, never the page's own 1212; a line told as 1211 to everyone, its writer too; a refusal the host's popup;
/// 1206 answered, nothing told after it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task Keno_2415_chat_tells_the_bets_tickets_after_their_commit_and_the_rooms_lines_and_never_the_pages_own_ticket()
    {
        await using var host = await KenoTwentyOfEightyHostAsync(driven: false);
        var world = await KenoTwentyOfEightyWorld.CreateAsync(host.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var listeners = host.Services.GetRequiredService<KenoTwentyOfEightyChat>();
        var chat = host.Services.GetRequiredService<ILivestreamChat>();
        var anh = await host.SignUpAsync("kenochat80a", "kenoanh80");
        var binh = await host.SignUpAsync("kenochat80b", "kenobinh80");
        var poor = await host.SignUpAsync("kenochat80c", "kenongheo80");
        await LeaveOnlyAsync(host, poor.PlayerId, KenoTwentyOfEightyChat.Rules.LeastBalance - 1);
        using var http = KenoClient(host, anh.Tokens.RefreshToken);
        var (status, auth) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = anh.Tokens.Signature });
        Assert.Equal(HttpStatusCode.OK, status);
        var session = auth["data"]!["session_id"]!.GetValue<string>();

        // A bet while nobody listens: told to nobody, kept as the bet itself.
        Assert.Equal(HttpStatusCode.OK, (await KenoPostAsync(http, "/keno/bet", KenoBet(session, round.Id, "big", 10, 1.92m))).Status);
        using var one = await GenerationBMiniAsync(host, anh);
        using var two = await GenerationBMiniAsync(host, binh);
        using var three = await GenerationBMiniAsync(host, poor);

        // A line from a page that does not listen: nothing kept, nobody told (a right page sends none: it sends 1205 as it opens).
        await SendTextAsync(one, KenoChatText(KenoTwentyOfEightyChat.Chat, "chưa nghe"));

        // 1205 (KC:269, 698-701): the history — the bet's ticket, its mgs the JSON text of {money, dai, type} (CKC:98-106).
        await SendTextAsync(one, KenoChatText(KenoTwentyOfEightyChat.Subscribe));
        var history = KenoChatBody(await ReceiveTextAsync(one), KenoTwentyOfEightyChat.Subscribe)["bH"]!.AsArray();
        Assert.Equal([("kenoanh80", "10,000", "(Quick Keno 1)", "Tài")], history.Select(line => KenoTicketLineOf(line!)));
        foreach (var page in new[] { two, three })
        {
            await SendTextAsync(page, KenoChatText(KenoTwentyOfEightyChat.Subscribe));
            KenoChatBody(await ReceiveTextAsync(page), KenoTwentyOfEightyChat.Subscribe);
        }

        Assert.Equal(3, listeners.Listening);

        // A line: told as 1211 to every page listening, its writer too, under the name the page marks as its own (CKC:102).
        await SendTextAsync(one, KenoChatText(KenoTwentyOfEightyChat.Chat, "Tài nhé"));
        foreach (var page in new[] { one, two, three })
        {
            var told = KenoChatBody(await ReceiveTextAsync(page), KenoTwentyOfEightyChat.Chat);
            Assert.Equal(("kenoanh80", "Tài nhé", 0L), (told["fu"]!.GetValue<string>(), told["mgs"]!.GetValue<string>(), told["c"]!.GetValue<long>()));
            Assert.True(told["tst"]!.GetValue<long>() > 0);
        }

        // The page's own 1212 after its bet (KC:455-460), its money its own to write: told to nobody. The host's after the next bet's COMMIT, to
        // every page listening: mgs an OBJECT here (KC:703, 713), the gate's name as getTypeName writes it.
        var forged = new JsonObject { ["money"] = "50,000,000", ["dai"] = "(Quick Keno 1)", ["type"] = "Tài" };
        await SendTextAsync(one, KenoChatText(KenoTwentyOfEightyChat.Ticket, forged));
        Assert.Equal(HttpStatusCode.OK, (await KenoPostAsync(http, "/keno/bet", KenoBet(session, round.Id, "water", 25, 2.47m))).Status);
        foreach (var page in new[] { one, two, three })
        {
            var told = KenoChatBody(await ReceiveTextAsync(page), KenoTwentyOfEightyChat.Ticket);
            Assert.Equal(
                ("kenoanh80", "25,000", "(Quick Keno 1)", "Thuỷ"),
                (told["fu"]!.GetValue<string>(), told["mgs"]!["money"]!.GetValue<string>(), told["mgs"]!["dai"]!.GetValue<string>(),
                    told["mgs"]!["type"]!.GetValue<string>()));
        }

        // A guest's ticket: the same frame, to every page listening — and in no history (the 1205 below holds none of it).
        listeners.TellGuest("khachao80", TwentyOfEightyBetType.Dragon, 50_000, DateTimeOffset.UtcNow);
        foreach (var page in new[] { one, two, three })
        {
            var told = KenoChatBody(await ReceiveTextAsync(page), KenoTwentyOfEightyChat.Ticket);
            Assert.Equal(("khachao80", "50,000", "Rồng"), (told["fu"]!.GetValue<string>(), told["mgs"]!["money"]!.GetValue<string>(), told["mgs"]!["type"]!.GetValue<string>()));
        }

        // A balance under the room's least: the host's words for it (T606/GameConfigManager.ts:261-262), in its popup; nobody told.
        await SendTextAsync(three, KenoChatText(KenoTwentyOfEightyChat.Chat, "nghèo"));
        var refused = KenoChatBody(await ReceiveTextAsync(three), KenoTwentyOfEightyChat.ErrorMessage);
        Assert.Equal((KenoTwentyOfEightyChat.Chat, KenoTwentyOfEightyChat.NotEnoughMoneyWords), (refused["c"]!.GetValue<long>(), refused["mgs"]!.GetValue<string>()));

        // 1206 (KC:1081, 705-706): answered; the page is told nothing more. The next line reaches the two others.
        await SendTextAsync(two, KenoChatText(KenoTwentyOfEightyChat.Unsubscribe));
        KenoChatBody(await ReceiveTextAsync(two), KenoTwentyOfEightyChat.Unsubscribe);
        await UntilAsync(() => listeners.Listening == 2);
        await SendTextAsync(one, KenoChatText(KenoTwentyOfEightyChat.Chat, "Xỉu rồi"));
        foreach (var page in new[] { one, three })
        {
            Assert.Equal("Xỉu rồi", KenoChatBody(await ReceiveTextAsync(page), KenoTwentyOfEightyChat.Chat)["mgs"]!.GetValue<string>());
        }

        // Back (1205 again): the history by time, oldest first — the first ticket, the line, the second ticket, the last line; nothing of the line
        // said before listening, of the refused one, or of the page's own 1212. Its next frame is the next told.
        await SendTextAsync(two, KenoChatText(KenoTwentyOfEightyChat.Subscribe));
        var again = KenoChatBody(await ReceiveTextAsync(two), KenoTwentyOfEightyChat.Subscribe)["bH"]!.AsArray();
        Assert.Equal([1L, 0L, 1L, 0L], again.Select(line => line!["iB"]!.GetValue<long>()));
        Assert.Equal(("kenoanh80", "10,000", "(Quick Keno 1)", "Tài"), KenoTicketLineOf(again[0]!));
        Assert.Equal(("kenoanh80", "Tài nhé"), (again[1]!["fu"]!.GetValue<string>(), again[1]!["mgs"]!.GetValue<string>()));
        Assert.Equal(("kenoanh80", "25,000", "(Quick Keno 1)", "Thuỷ"), KenoTicketLineOf(again[2]!));
        Assert.Equal("Xỉu rồi", again[3]!["mgs"]!.GetValue<string>());
        Assert.Equal(
            "Tài nhé|Xỉu rồi",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(text, '|' ORDER BY id) FROM game.live_chat WHERE game_id = {KenoTwentyOfEightyChat.Game}"));

        // The sockets' end ends their listening; the last one's, the room's on this host.
        foreach (var page in new[] { one, two, three })
        {
            await page.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        }

        await UntilAsync(() => listeners.Listening == 0);
        Assert.Equal(KenoTwentyOfEightyChat.Rules, chat.RoomOf(KenoTwentyOfEightyChat.Game)!.Rules);
    }

    /// <summary>A frame of the page's chat as KCH:19-49 sends it: zone "MiniGame", the frame type a string.</summary>
    private static string KenoChatText(long command, JsonNode? words = null)
    {
        var body = new JsonObject { ["cmd"] = command };
        if (words is not null)
        {
            body["mgs"] = words;
        }

        return new JsonArray("6", "MiniGame", KenoTwentyOfEightyChat.Plugin, body).ToJsonString();
    }

    /// <summary>The body of a frame <c>[5, {cmd, …}]</c> of <paramref name="command"/>.</summary>
    private static JsonObject KenoChatBody(string frame, long command)
    {
        var read = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(5, read[0]!.GetValue<long>());
        var body = read[1]!.AsObject();
        Assert.True(body["cmd"]!.GetValue<long>() == command, frame);
        return body;
    }

    /// <summary>A ticket of the history as CKC:98-106 reads it: <c>iB</c> the number 1, <c>mgs</c> a STRING the page parses as JSON.</summary>
    private static (string From, string Money, string Table, string Gate) KenoTicketLineOf(JsonNode line)
    {
        Assert.Equal(1, line["iB"]!.GetValue<long>());
        var ticket = JsonNode.Parse(line["mgs"]!.GetValue<string>())!;
        return (line["fu"]!.GetValue<string>(), ticket["money"]!.GetValue<string>(), ticket["dai"]!.GetValue<string>(), ticket["type"]!.GetValue<string>());
    }
}
