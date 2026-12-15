using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313's chat on a generation-B host's MINIGAME socket (docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V5, W9), spoken as the page speaks it —
/// <c>["6","MiniGame","voltaChatPlugin",{cmd, mgs}]</c> (T125/VoltaPlugin.ts:43-79) — and read as it reads it (subgames/vo/scripts/T755/
/// VoChatController.ts:402-462): 1805 answered the room's newest lines; a line told once to every page listening, its writer's too, under
/// its writer's <c>cust_login</c>, each stamp above the last; a refusal the popup of the host's error frame, nobody told; nothing after 1806;
/// the room listened to on the host only while a page listens.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task Volta_gen_B_chat_tells_each_line_once_to_every_page_listening_its_writer_too_refuses_in_a_popup_and_tells_none_after_1806()
    {
        await using var host = await GenerationBHostAsync();
        var chat = host.Services.GetRequiredService<ILivestreamChat>();
        var listeners = host.Services.GetRequiredService<VoltaClassicSimmsJsonChat>();
        chat.Tell(Volta, "Minh Tú", "Khách đang lên tay");
        var anh = await host.SignUpAsync("voltagb1", "anhgenb");
        var binh = await host.SignUpAsync("voltagb2", "binhgenb");
        var poor = await host.SignUpAsync("voltagb3", "nghegenb");
        await LeaveOnlyAsync(host, poor.PlayerId, VoltaClassicHosting.ChatRules.LeastBalance - 1);
        using var one = await GenerationBMiniAsync(host, anh);
        using var two = await GenerationBMiniAsync(host, binh);
        using var three = await GenerationBMiniAsync(host, poor);

        // A line from a page that does not listen: nothing kept, nobody told (a right page sends none: its box opens with 1805).
        await SendTextAsync(one, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "chưa nghe"));

        // 1805 (VCC:112-115, 404-409): the room's newest lines, the bot's among them; then the page listens.
        await SendTextAsync(one, VoltaChatText(VoltaClassicSimmsJsonChat.Subscribe));
        var history = VoltaChatBody(await ReceiveTextAsync(one), VoltaClassicSimmsJsonChat.Subscribe)["cH"]!.AsArray();
        Assert.Equal(("Minh Tú", "Khách đang lên tay"), VoltaChatLineOf(history[^1]!));
        Assert.DoesNotContain(history, line => line!["mgs"]!.GetValue<string>() == "chưa nghe");
        foreach (var page in new[] { two, three })
        {
            await SendTextAsync(page, VoltaChatText(VoltaClassicSimmsJsonChat.Subscribe));
            VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Subscribe);
        }

        Assert.Equal(3, listeners.Listening);
        Assert.True(chat.IsHeard(Volta));

        // A line: told to every page listening, its writer too, under the name the page marks as its own — its cust_login, the display name
        // (VoltaClassicBodies.User) — with one stamp.
        await SendTextAsync(one, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "Nhà thắng nhé"));
        var stamps = new List<long>();
        foreach (var page in new[] { one, two, three })
        {
            var told = VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat);
            Assert.Equal(("anhgenb", "Nhà thắng nhé"), VoltaChatLineOf(told));
            stamps.Add(told["tst"]!.GetValue<long>());
        }

        Assert.Single(stamps.Distinct());

        // Two lines in one millisecond (the bots', the host's clock held), after a player's line stamped by the database's: each stamp above
        // the last — the page drops a line whose stamp is the one before it (VCC:440-445). Each told once: the next frame is the next line.
        chat.Tell(Volta, "Minh Tú", "Một");
        chat.Tell(Volta, "Minh Tú", "Hai");
        foreach (var page in new[] { one, two, three })
        {
            var first = VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat);
            var second = VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat);
            Assert.Equal((("Minh Tú", "Một"), ("Minh Tú", "Hai")), (VoltaChatLineOf(first), VoltaChatLineOf(second)));
            Assert.True(first["tst"]!.GetValue<long>() > stamps[0], $"{first["tst"]} after {stamps[0]}");
            Assert.True(second["tst"]!.GetValue<long>() > first["tst"]!.GetValue<long>(), $"{second["tst"]} after {first["tst"]}");
        }

        // 1812 is a line too (VCC:412-414), told as 1811.
        await SendTextAsync(two, VoltaChatText(VoltaClassicSimmsJsonChat.ChatWithParam, "Khách 1-0"));
        foreach (var page in new[] { one, two, three })
        {
            Assert.Equal(("binhgenb", "Khách 1-0"), VoltaChatLineOf(VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat)));
        }

        // The admin's chat ban in this game: the popup to its writer alone, nothing kept. A balance under the room's least: the host's words
        // for it (T606/GameConfigManager.ts:262-263). The next line the others are told is the one after them.
        await using (var mute = host.Db.Admin.CreateCommand(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({binh.PlayerId}, 3, {Volta}, NULL, 'kiểm tra', 1)"))
        {
            Assert.Equal(1, await mute.ExecuteNonQueryAsync(Ct));
        }

        await host.Services.GetRequiredService<PlayerRestrictions>().ReadAsync(Ct);
        await SendTextAsync(two, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "bị cấm"));
        AssertVoltaChatRefused(await ReceiveTextAsync(two), VoltaClassicSimmsJsonChat.Chat, IdentityMessages.ChatBanned);
        await SendTextAsync(three, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "nghèo"));
        AssertVoltaChatRefused(await ReceiveTextAsync(three), VoltaClassicSimmsJsonChat.Chat, VoltaClassicSimmsJsonChat.NotEnoughMoneyWords);
        await SendTextAsync(one, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "sau lệnh cấm"));
        foreach (var page in new[] { one, two, three })
        {
            Assert.Equal(("anhgenb", "sau lệnh cấm"), VoltaChatLineOf(VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat)));
        }

        // Too many lines (three, then one every 2 s; the line before 1805 was one): the popup, nobody told.
        await SendTextAsync(one, VoltaChatText(VoltaClassicSimmsJsonChat.Chat, "lần bốn"));
        AssertVoltaChatRefused(await ReceiveTextAsync(one), VoltaClassicSimmsJsonChat.Chat, LiveGenerationBWords.ChatSpam);
        Assert.Equal(
            ["Nhà thắng nhé", "Khách 1-0", "sau lệnh cấm"],
            await VoltaChatKeptAsync(host, anh.PlayerId, binh.PlayerId, poor.PlayerId));

        // 1806 (VCC:116-117): the page listens no more. A line after it reaches the others; the page's next frame is its next 1805's answer,
        // the line in its history.
        await SendTextAsync(two, VoltaChatText(VoltaClassicSimmsJsonChat.Unsubscribe));
        await UntilAsync(() => listeners.Listening == 2);
        chat.Tell(Volta, "Minh Tú", "Ba");
        foreach (var page in new[] { one, three })
        {
            Assert.Equal(("Minh Tú", "Ba"), VoltaChatLineOf(VoltaChatBody(await ReceiveTextAsync(page), VoltaClassicSimmsJsonChat.Chat)));
        }

        await SendTextAsync(two, VoltaChatText(VoltaClassicSimmsJsonChat.Subscribe));
        // (The bot's line is stamped by the host's clock, held since the start: the history, by time, has it before the players' lines.)
        var again = VoltaChatBody(await ReceiveTextAsync(two), VoltaClassicSimmsJsonChat.Subscribe)["cH"]!.AsArray();
        Assert.Contains(("Minh Tú", "Ba"), again.Select(line => VoltaChatLineOf(line!)));

        // The sockets' end ends their listening; the last one's, the room's on this host: a bot no longer talks to nobody here.
        foreach (var page in new[] { one, two, three })
        {
            await page.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", Ct);
        }

        await UntilAsync(() => listeners.Listening == 0 && !chat.IsHeard(Volta));
    }

    /// <summary>A frame of the page's chat as T125/VoltaPlugin.ts:43-79 sends it: zone "MiniGame" named as such, the frame type a string.</summary>
    private static string VoltaChatText(long command, string? words = null)
    {
        var body = new JsonObject { ["cmd"] = command };
        if (words is not null)
        {
            body["mgs"] = words;
        }

        return new JsonArray("6", "MiniGame", VoltaClassicSimmsJsonChat.Plugin, body).ToJsonString();
    }

    /// <summary>The body of a frame <c>[5, {cmd, …}]</c> of <paramref name="command"/>.</summary>
    private static JsonObject VoltaChatBody(string frame, long command)
    {
        var read = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(5, read[0]!.GetValue<long>());
        var body = read[1]!.AsObject();
        Assert.True(body["cmd"]!.GetValue<long>() == command, frame);
        return body;
    }

    /// <summary>A line as VCC:439-462 reads it — a player's (<c>c</c> the number 0), its <c>tst</c> a number —: its writer and its words.</summary>
    private static (string From, string Words) VoltaChatLineOf(JsonNode line)
    {
        Assert.Equal(0, line["c"]!.GetValue<long>());
        Assert.True(line["tst"]!.GetValue<long>() > 0);
        return (line["fu"]!.GetValue<string>(), line["mgs"]!.GetValue<string>());
    }

    /// <summary>The host's error frame, a popup of its words (MiniGameNode.ts:943-967), naming the command refused.</summary>
    private static void AssertVoltaChatRefused(string frame, long command, string words)
    {
        var body = VoltaChatBody(frame, VoltaClassicSimmsJsonChat.ErrorMessage);
        Assert.Equal((command, words), (body["c"]!.GetValue<long>(), body["mgs"]!.GetValue<string>()));
    }

    /// <summary>The lines the room kept of these players, oldest first.</summary>
    private static async Task<List<string>> VoltaChatKeptAsync(GameHostOverDatabase host, params long[] players)
    {
        var kept = new List<string>();
        await using var read = host.Db.Admin.CreateCommand(
            $"SELECT text FROM game.live_chat WHERE game_id = {Volta} AND player_id IN ({string.Join(',', players)}) ORDER BY id");
        await using var rows = await read.ExecuteReaderAsync(Ct);
        while (await rows.ReadAsync(Ct))
        {
            kept.Add(rows.GetString(0));
        }

        return kept;
    }

    /// <summary>The player's main balance moved to <paramref name="left"/> (the house takes the rest of the sign-up grant).</summary>
    private static async Task LeaveOnlyAsync(GameHostOverDatabase host, long playerId, long left)
    {
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, Ct);
        var house = await host.Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From($"test:volta-chat:{playerId}"), TransactionKind.Transfer, [new Posting(main, left - Grant), new Posting(house, Grant - left)]),
            Ct);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }
}
