using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.LoDe;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests;

/// <summary>
/// Lô Đề 302's chat on a generation-B host's MINIGAME socket (docs/cong/go88/HOP-DONG-LO-DE.md §9), spoken as the page speaks it —
/// <c>["6","MiniGame","lodeChatPlugin",{cmd, mgs}]</c> (T590/LodeChatHandler.ts:19-55) — and read as it reads it (LC:1251-1305;
/// CLC:82-176): 1105 answered the room's newest lines and tickets by time, a ticket's <c>mgs</c> the JSON text of its body; a sale's
/// ticket told after its COMMIT to every page listening, the crowd's told the same way; a line told as 1111 to everyone, its writer too;
/// a refusal the host's popup; 1106 answered nothing, and told nothing after it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>Lô 2 Số of the North (V132): 27 prizes a number, so a thousand a number is 27,000 coins.</summary>
    private const short NorthLo2 = 1;

    [Fact]
    public async Task Lo_de_302_chat_tells_the_rooms_lines_a_sales_ticket_after_its_commit_and_the_crowds_own()
    {
        await using var host = await LoDeClassicHostAsync();
        var world = await LoDeWorld.CreateAsync(host.Db, Ct);
        var chat = host.Services.GetRequiredService<LoDeClassicChat>();
        var anh = await host.SignUpAsync("lodechat302a", "lodeanh302");
        var binh = await host.SignUpAsync("lodechat302b", "lodebinh302");
        var poor = await host.SignUpAsync("lodechat302c", "lodengheo302");
        await LeaveOnlyAsync(host, poor.PlayerId, LoDeClassicChat.Rules.LeastBalance - 1);
        using var one = await GenerationBMiniAsync(host, anh);
        using var two = await GenerationBMiniAsync(host, binh);
        using var three = await GenerationBMiniAsync(host, poor);

        // A line from a page that does not listen: nothing kept, nobody told (a right page sends none: it sends 1105 as it opens).
        await SendTextAsync(one, LoDeChatText(LoDeClassicChat.Chat, "chưa nghe"));

        // 1105 (LCH:20-26): the history, empty — nothing said and no ticket yet.
        foreach (var page in new[] { one, two, three })
        {
            await SendTextAsync(page, LoDeChatText(LoDeClassicChat.Subscribe));
            Assert.Empty(LoDeChatBody(await ReceiveTextAsync(page), LoDeClassicChat.Subscribe)["cH"]!.AsArray());
        }

        Assert.Equal(3, chat.Listening);

        // A line: told as 1111 to every page listening, its writer too, under the name the page draws yellow (LC:1253-1255).
        await SendTextAsync(one, LoDeChatText(LoDeClassicChat.Chat, "lô 79 về chưa"));
        foreach (var page in new[] { one, two, three })
        {
            var told = LoDeChatBody(await ReceiveTextAsync(page), LoDeClassicChat.Chat);
            Assert.Equal(("lodeanh302", "lô 79 về chưa", 0L), (told["fu"]!.GetValue<string>(), told["mgs"]!.GetValue<string>(), told["c"]!.GetValue<long>()));
            Assert.True(told["tst"]!.GetValue<long>() > 0);
        }

        // A ticket bought over the REST: 1112 after its COMMIT, to every page listening (§9, decision 6). A thousand a number on Lô 2 Số
        // of the North is 27,000 coins; the page writes "27K" of it itself (LC:1283-1289).
        var sale = await SellNorthTicketAsync(host, world, anh.Tokens.Signature);
        foreach (var page in new[] { one, two, three })
        {
            Assert.Equal(("lodeanh302", "27,000", "Miền Bắc", "Lô 2 Số", "79"), LoDeTicketOf(LoDeChatBody(await ReceiveTextAsync(page), LoDeClassicChat.Ticket)));
        }

        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, anh.PlayerId, Ct);
        Assert.Equal(10_000_000 - 27_000, await world.BalanceAsync(main, Ct));
        Assert.Equal(27_000, await world.EscrowAsync(sale, Ct));

        // The crowd's ticket (LoDeClassicBotChatter): told the same way, in no table.
        var now = TimeProvider.System.GetUtcNow();
        chat.TellCrowd(new LoDeChatTicket("khachao302", "Miền Bắc", "Đề Đặc Biệt", 5_000, ["68"], now));
        foreach (var page in new[] { one, two, three })
        {
            Assert.Equal(("khachao302", "5,000", "Miền Bắc", "Đề Đặc Biệt", "68"), LoDeTicketOf(LoDeChatBody(await ReceiveTextAsync(page), LoDeClassicChat.Ticket)));
        }

        // A balance under the room's least: the host's words for it, in its popup; nobody told.
        await SendTextAsync(three, LoDeChatText(LoDeClassicChat.Chat, "nghèo"));
        var refused = LoDeChatBody(await ReceiveTextAsync(three), LoDeClassicChat.ErrorMessage);
        Assert.Equal((LoDeClassicChat.Chat, LoDeClassicChat.NotEnoughMoneyWords), (refused["c"]!.GetValue<long>(), refused["mgs"]!.GetValue<string>()));

        // 1106 (LCH:50-54): nothing answered, and the page is told nothing more. The next line reaches the two others.
        await SendTextAsync(two, LoDeChatText(LoDeClassicChat.Unsubscribe));
        await UntilAsync(() => chat.Listening == 2);
        await SendTextAsync(one, LoDeChatText(LoDeClassicChat.Chat, "về 79 rồi"));
        foreach (var page in new[] { one, three })
        {
            Assert.Equal("về 79 rồi", LoDeChatBody(await ReceiveTextAsync(page), LoDeClassicChat.Chat)["mgs"]!.GetValue<string>());
        }

        // Back (1105 again): the history holds the two lines in the order said, the sale's ticket and the crowd's; nothing of the line said
        // before listening, and nothing of the refused one. The interleaving of lines and tickets is not pinned here: a sold ticket's time is
        // the DATABASE's (game.lode_ticket.placed_at's default) and a line's the host's, so a skew of seconds between the two clocks may put
        // one before the other. That the box orders what it is given by time is LoDeClassicChatFramesTests'.
        await SendTextAsync(two, LoDeChatText(LoDeClassicChat.Subscribe));
        var again = LoDeChatBody(await ReceiveTextAsync(two), LoDeClassicChat.Subscribe)["cH"]!.AsArray();
        Assert.Equal(4, again.Count);
        Assert.Equal(
            [("lodeanh302", "lô 79 về chưa"), ("lodeanh302", "về 79 rồi")],
            again.Where(line => line!["iB"]!.GetValue<long>() == 0).Select(line => (line!["fu"]!.GetValue<string>(), line["mgs"]!.GetValue<string>())));
        var kept = again.Where(line => line!["iB"]!.GetValue<long>() == 1).Select(line => LoDeTicketOf(line!)).ToList();
        Assert.Contains(("lodeanh302", "27,000", "Miền Bắc", "Lô 2 Số", "79"), kept);
        Assert.Contains(("khachao302", "5,000", "Miền Bắc", "Đề Đặc Biệt", "68"), kept);
        Assert.Equal(
            "lô 79 về chưa|về 79 rồi",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(text, '|' ORDER BY id) FROM game.live_chat WHERE game_id = {LoDeClassicChat.Game}"));

        // The sockets' end ends their listening; the last one's, the room's on this host.
        foreach (var page in new[] { one, two, three })
        {
            await page.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        }

        await UntilAsync(() => chat.Listening == 0);
    }

    /// <summary>
    /// One ticket of the North bought over the REST as the page buys it (§3.5): the station's draw on sale now — today's before its cutoff,
    /// else tomorrow's — opened first, since no driver runs here. The draw's id, for its escrow.
    /// </summary>
    private static async Task<long> SellNorthTicketAsync(GameHostOverDatabase host, LoDeWorld world, string token)
    {
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        var now = TimeProvider.System.GetUtcNow();
        var stations = await new LoDeClassicStore(host.Db.App).ReadStationsAsync(Ct);
        var sale = LoDeClassicBotChatterLoop.OnSale(LoDeClassicOptions.Production, calendar, stations, calendar.BusinessDayOf(now), now)
            .Single(station => station.Station.Code == LoDeWorld.North);
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var draw = await world.OpenAsync(
            lease,
            new LoDeDrawPlan(
                LoDeWorld.North, LoDeClassicOptions.KeyOf(sale.Day), sale.Day, Region.North, now - TimeSpan.FromMinutes(1), sale.ClosesAt, sale.ClosesAt),
            Ct);

        using var client = host.Server.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/lode/lotte/order?token=" + token,
            new JsonObject
            {
                ["amount"] = "27",
                ["city_id"] = sale.Station.Id,
                ["category_id"] = NorthLo2,
                ["numbers"] = new JsonArray("79"),
                ["amount_one"] = "1",
                ["date"] = sale.Day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                ["region"] = "bac",
                ["confirm"] = true,
            },
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return draw.Id;
    }

    /// <summary>A frame of the page's chat as LCH:19-55 sends it: zone "MiniGame", the frame type a string.</summary>
    private static string LoDeChatText(long command, string? words = null)
    {
        var body = new JsonObject { ["cmd"] = command };
        if (words is not null)
        {
            body["mgs"] = words;
        }

        return new JsonArray("6", "MiniGame", LoDeClassicChat.Plugin, body).ToJsonString();
    }

    /// <summary>The body of a frame <c>[5, {cmd, …}]</c> of <paramref name="command"/>.</summary>
    private static JsonObject LoDeChatBody(string frame, long command)
    {
        var read = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(5, read[0]!.GetValue<long>());
        var body = read[1]!.AsObject();
        Assert.True(body["cmd"]!.GetValue<long>() == command, frame);
        return body;
    }

    /// <summary>
    /// A ticket as the page reads one (LC:1266-1305): told, its <c>mgs</c> an object; in a history, <c>iB</c> 1 and <c>mgs</c> a STRING the
    /// page parses as JSON (CLC:160-163).
    /// </summary>
    private static (string From, string Money, string Station, string Kind, string Numbers) LoDeTicketOf(JsonNode told)
    {
        var ticket = told["iB"] is null ? told["mgs"]! : JsonNode.Parse(told["mgs"]!.GetValue<string>())!;
        if (told["iB"] is { } own)
        {
            Assert.Equal(1, own.GetValue<long>());
        }

        return (
            told["fu"]!.GetValue<string>(),
            ticket["money"]!.GetValue<string>(),
            ticket["dai"]!.GetValue<string>(),
            ticket["type"]!.GetValue<string>(),
            string.Join(',', ticket["number"]!.AsArray().Select(number => number!.GetValue<string>())));
    }

    /// <summary>A generation-B host (hitclub) with Lô Đề 302, its draw driver and its crowd's chatter taken out: the test opens the draws.</summary>
    private Task<GameHostOverDatabase> LoDeClassicHostAsync() => HostAsync(

        settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
            services.AddSingleton(TimeProvider.System);
            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (services[i].ServiceType == typeof(IHostedService)
                    && (services[i].ImplementationFactory is Func<IServiceProvider, LoDeClassicDriver>
                        || services[i].ImplementationType == typeof(LoDeClassicBotChatterLoop)))
                {
                    services.RemoveAt(i);
                }
            }
        });
}
