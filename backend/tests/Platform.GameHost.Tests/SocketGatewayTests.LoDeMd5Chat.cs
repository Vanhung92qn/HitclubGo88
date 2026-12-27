using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// Siêu Tốc MD5's (2303) chat on a generation-B host's MINIGAME socket (docs/cong/go88/HOP-DONG-LO-DE.md §9), spoken as the page speaks it —
/// <c>["6","MiniGame","numberGameChatPlugin",{cmd:1311, mgs}]</c> (T591/LodeSTChatHandler.ts:30-36), never a word to listen — and read as it
/// reads it (T591/LodeSTController.ts:1324-1340): its 2303 socket opened, its minigame zone is told the room's lines (1305) and then each new
/// one (1311), its writer's too; a page closed, or never opened, hears nothing and says nothing; a refusal is the host's popup.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task Lode_2303_chat_reaches_the_minigame_zone_of_whoever_has_the_page_open_unasked()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        var room = host.Services.GetRequiredService<LoDeMd5Chat>();
        var anh = await host.SignUpAsync("lodechat23a", "lodeanh23");
        var binh = await host.SignUpAsync("lodechat23b", "lodebinh23");
        var poor = await host.SignUpAsync("lodechat23c", "lodengheo23");
        await LeaveOnlyAsync(host, poor.PlayerId, LoDeMd5Chat.Rules.LeastBalance - 1);
        host.Services.GetRequiredService<ILivestreamChat>().Tell(LoDeMd5Chat.Game, "khach1", "xin số ae");

        // A minigame zone whose login opens no page: it listens to nothing (Listening below) and a line of it is nothing said (Number Game's
        // plugin is this one too) — said by a login of its own, so whenever the host comes to read it the room is none the wiser, which the
        // history and the table at the end tell. A line of a login whose page opens a breath later is a race, not a rule.
        var khach = await host.SignUpAsync("lodechat23d", "lodekhach23");
        using var mute = await GenerationBMiniAsync(host, khach);
        await SendTextAsync(mute, LodeChatText("chưa mở bàn"));

        // The minigame zone before the page: told nothing until the page opens, and then the room.
        using var one = await GenerationBMiniAsync(host, anh);
        using var page = await LodePageAsync(host, anh);
        Assert.Equal([("khach1", "xin số ae")], LodeHistory(await ReceiveTextAsync(one)));

        // The page before the minigame zone: told as the zone logs in. Two zones listen — the pageless one is not of them.
        using var othersPage = await LodePageAsync(host, binh);
        using var two = await GenerationBMiniAsync(host, binh);
        Assert.Single(LodeHistory(await ReceiveTextAsync(two)));
        Assert.Equal(2, room.Listening);

        // A line: told to every page, its writer's too, each with a stamp of its own (the page drops a line of the stamp it last read).
        var stamps = new List<long>();
        foreach (var (writer, name, words) in new[] { (one, "lodeanh23", "lô 34 nhé"), (two, "lodebinh23", "theo 34") })
        {
            await SendTextAsync(writer, LodeChatText(words));
            foreach (var zone in new[] { one, two })
            {
                var told = KenoChatBody(await ReceiveTextAsync(zone), LoDeMd5Chat.Chat);
                Assert.Equal((name, words, 0L), (told["fu"]!.GetValue<string>(), told["mgs"]!.GetValue<string>(), told["c"]!.GetValue<long>()));
                stamps.Add(told["tst"]!.GetValue<long>());
            }
        }

        Assert.True(stamps[0] == stamps[1] && stamps[1] < stamps[2] && stamps[2] == stamps[3], string.Join(',', stamps));

        // A balance under the room's least: the host's words for it, in its popup.
        using var poorsPage = await LodePageAsync(host, poor);
        using var three = await GenerationBMiniAsync(host, poor);
        Assert.Equal(3, LodeHistory(await ReceiveTextAsync(three)).Count);
        await SendTextAsync(three, LodeChatText("nghèo"));
        var refused = KenoChatBody(await ReceiveTextAsync(three), LoDeMd5Chat.ErrorMessage);
        Assert.Equal((LoDeMd5Chat.Chat, LoDeMd5Chat.NotEnoughMoneyWords), (refused["c"]!.GetValue<long>(), refused["mgs"]!.GetValue<string>()));

        // The page closed: its zone hears no more; open again, it is told the room anew, the line it missed in it.
        await page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        await UntilAsync(() => room.Listening == 2);
        await SendTextAsync(two, LodeChatText("về 34 kìa"));
        Assert.Equal("về 34 kìa", KenoChatBody(await ReceiveTextAsync(two), LoDeMd5Chat.Chat)["mgs"]!.GetValue<string>());
        using var again = await LodePageAsync(host, anh);
        Assert.Equal(["xin số ae", "lô 34 nhé", "theo 34", "về 34 kìa"], LodeHistory(await ReceiveTextAsync(one)).Select(line => line.Words));

        Assert.Equal(
            "lô 34 nhé|theo 34|về 34 kìa",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(text, '|' ORDER BY id) FROM game.live_chat WHERE game_id = {LoDeMd5Chat.Game}"));
    }

    /// <summary>The page's own socket (<c>/ws/lodestmd5?token=</c>), its token the login's (§6.1): read no further here.</summary>
    private static Task<WebSocket> LodePageAsync(GameHostOverDatabase host, SignedIn player) => host.Server.CreateWebSocketClient().ConnectAsync(
        new Uri(host.Server.BaseAddress, $"{LoDeMd5Rest.SocketPath}?token={Uri.EscapeDataString(player.Tokens.Signature)}"), Ct);

    private static string LodeChatText(string words) =>
        new JsonArray("6", "MiniGame", LoDeMd5Chat.Plugin, new JsonObject { ["cmd"] = LoDeMd5Chat.Chat, ["mgs"] = words }).ToJsonString();

    private static List<(string From, string Words)> LodeHistory(string frame) =>
    [
        .. KenoChatBody(frame, LoDeMd5Chat.History)["cH"]!.AsArray().Select(line =>
        {
            Assert.Equal(0, line!["iB"]!.GetValue<long>());
            return (line["fu"]!.GetValue<string>(), line["mgs"]!.GetValue<string>());
        }),
    ];
}
