using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 step 4a on the real database (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4; HOP-DONG-TAI-XIU.md §2-§5): Tài Xỉu on a
/// generation-B host, framed as its client writes and reads them — the type <c>"6"</c> as text, 1007's cmd, sid and aid as strings
/// (TRH:54-61) — through a whole round: 1005 with the jackpot label (V576's seed), the bet's 1000, the totals' 1008, 1004 BEFORE 1003
/// (HDTX §3.3), 1003 with <c>tJpV</c> (TXC:729), and the card socket's 317 of the settlement after the 1003 (measured). 1006 stops the
/// pushes. The next round's 1002 is the narrator's test on the database (TaiXiuNarrationTests): this host's clock runs ahead once a
/// round is played out here, and an opening seen late is retold as a snapshot. Sunwin's host still routes no cmd written as a string.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string TaiXiuPlugin = "taixiuPlugin";

    [Fact]
    public async Task A_generation_b_tai_xiu_round_is_told_1005_1000_1008_1004_before_1003_with_every_name_its_client_reads_and_1006_stops_it()
    {
        await using var host = await GenerationBHostAsync();
        await host.StartBusAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var tai = await host.SignUpAsync("genbtx01", "genbtxshow1");
        var xiu = await host.SignUpAsync("genbtx02", "genbtxshow2");
        var asker = await host.SignUpAsync("genbtx03", "genbtxshow3");
        using var card = await GenerationBCardAsync(host, tai);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var peek = await GenerationBMiniAsync(host, asker);

        // TRH:34-39: the window opens. HDTX §3.1: every name of Sunwin's snapshot, and tJpV — V576's pool, at its seed.
        await SendTextAsync(mini, TaiXiuText(1005));
        var snapshot = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!.AsObject();
        Assert.Equal(1005, snapshot["cmd"]!.GetValue<long>());
        Assert.Equal(round.Sid, snapshot["sid"]!.GetValue<long>());
        Assert.Equal(2, snapshot["gS"]!.GetValue<long>());
        Assert.InRange(snapshot["rmT"]!.GetValue<long>(), 1, 50_000);
        Assert.Equal((50_000L, 15_000L), (snapshot["tFB"]!.GetValue<long>(), snapshot["tFP"]!.GetValue<long>()));
        Assert.Equal("[]", snapshot["htr"]!.ToJsonString());
        Assert.Equal("""[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}]""", snapshot["gi"]!.ToJsonString());
        Assert.Equal("[]", snapshot["cH"]!.ToJsonString());
        Assert.Equal(1_000_000_000, snapshot["tJpV"]!.GetValue<long>());
        Assert.Null(snapshot["d1"]);
        Assert.Equal(1, narrator.Watching);

        // HDTX §3.6: a line told live is a player's line (c:0); one too long is refused in the window's toast (c:1005).
        await SendTextAsync(mini, TaiXiuText(1011, """ "mgs":"tai" """));
        Assert.Equal("""[5,{"cmd":1011,"fu":"genbtxshow1","mgs":"tai","c":0}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(mini, TaiXiuText(1011, $$""" "mgs":"{{new string('x', TaiXiuChatCommand.MaxLength + 1)}}" """));
        Assert.Equal("""[5,{"cmd":1,"mgs":"Tin nhắn tối đa 50 ký tự.","c":1005}]""", Unescape(await ReceiveTextAsync(mini)));

        // HDTX §2: the bet as TRH:22-33 writes it. Its 1000 (§3.5), and cmd 317 on the card socket once the ledger moved (§5).
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), await ReceiveTextAsync(card));
        // A bet refused unlocks the client's bet button: c:1001 (TXC:213-214).
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":1000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1,"mgs":"Mỗi phiên chỉ được đặt một cửa.","c":1001}]""", Unescape(await ReceiveTextAsync(mini)));
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));

        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":20000,"tU":1}}]}]""", await ReceiveTextAsync(mini));

        // HDTX §3.7: 1007 written as TRH:54-61 writes it — cmd, sid and aid strings —, of the round still running (the client asks
        // the one before the one it shows): not ended, under the session it shows (TXC:800-814), bs empty.
        await SendTextAsync(peek, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal($$"""[5,{"cmd":1007,"ended":false,"sid":{{round.Sid}},"bs":[]}]""", await ReceiveTextAsync(peek));

        // The close: 1004 then 1003 (HDTX §3.3), on the database's settlement 9 s later the card socket's 317 — measured.
        var clock = Stopwatch.StartNew();
        var pushed = ReceiveTextAtAsync(card, clock, TimeSpan.FromSeconds(60));
        var playing = PlayOutAsync(host, round);
        var settlement = await ReceiveTextAsync(mini);
        var result = await ReceiveTextAtAsync(mini, clock, TimeSpan.FromSeconds(60));
        var played = await playing;
        var dice = played.Dice!.Value;
        var position = (await new TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct)).Single(p => p.PlayerId == tai.PlayerId);
        var returned = position.Refund!.Value + position.Payout!.Value;
        Assert.Equal(10_000L, position.Refund!.Value);
        Assert.Equal($$"""[5,{"cmd":1004,"G":0,"GX":{{returned}},"gR":10000,"gB":30000,"gBB":20000}]""", settlement);
        Assert.Equal($$"""[5,{"cmd":1003,"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}},"tJpV":1000000000}]""", result.Frame);

        // The window opened in the result phase (HDTX §3.1): the dice at its root, the player's own bet with what the round returned.
        await SendTextAsync(mini, TaiXiuText(1005));
        var shown = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!.AsObject();
        Assert.Equal(1005, shown["cmd"]!.GetValue<long>());
        Assert.Equal(3, shown["gS"]!.GetValue<long>());
        Assert.Equal((dice.First, dice.Second, dice.Third), (shown["d1"]!.GetValue<int>(), shown["d2"]!.GetValue<int>(), shown["d3"]!.GetValue<int>()));
        Assert.Equal($$"""{"eid":1,"v":20000,"GX":{{returned}}}""", shown["gi"]![0]!["b"]!.ToJsonString());
        Assert.Equal(1_000_000_000, shown["tJpV"]!.GetValue<long>());

        var balance = await pushed;
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), balance.Frame);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"1003 at {result.At.TotalMilliseconds:F0} ms, the settlement's 317 at {balance.At.TotalMilliseconds:F0} ms after the close was asked");
        // The settlement is RoundDriver.SettleDelay after the close on the database's clock: its 317 comes after the 1003.
        Assert.True(balance.At > result.At, $"317 at {balance.At}, 1003 at {result.At}");

        // The session, ended, asked with strings: its detail.
        await SendTextAsync(peek, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        var detail = JsonNode.Parse(await ReceiveTextAsync(peek))![1]!.AsObject();
        Assert.True(detail["ended"]!.GetValue<bool>());
        Assert.Equal(round.Sid, detail["sid"]!.GetValue<long>());
        Assert.Equal(2, detail["bs"]!.AsArray().Count);

        // 1006 (TRH:40-43): the zone stops watching, answered nothing. A chat line pushed to every zone watching — the other
        // player's, who opens the window now — reaches it no more: the 1007 after it is its next frame.
        await SendTextAsync(other, TaiXiuText(1005));
        Assert.Equal(1005, JsonNode.Parse((await UntilCommandAsync(other, 1005))[^1])![1]!["cmd"]!.GetValue<long>());
        Assert.Equal(2, narrator.Watching);
        await SendTextAsync(mini, TaiXiuText(1006));
        await SendTextAsync(mini, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        Assert.True(JsonNode.Parse((await UntilCommandAsync(mini, 1007))[^1])![1]!["ended"]!.GetValue<bool>());
        Assert.Equal(1, narrator.Watching);
        await SendTextAsync(other, TaiXiuText(1011, """ "mgs":"xiu" """));
        Assert.Equal("""[5,{"cmd":1011,"fu":"genbtxshow2","mgs":"xiu","c":0}]""", (await UntilCommandAsync(other, 1011))[^1]);
        await SendTextAsync(mini, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
    }

    /// <summary>Sunwin's client writes every cmd as a number: on its host a cmd written as a string is no command — nothing answers it.</summary>
    [Fact]
    public async Task A_sunwin_host_routes_no_cmd_written_as_a_string()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("sunstr01", "sunstrshow1");
        await using var mini = await MiniGameAsync(host, player, json: true);

        await mini.SendAsync(Frame(6, "MiniGame", TaiXiuPlugin, new JsonObject { ["cmd"] = "1007", ["sid"] = round.Sid, ["aid"] = 1 }));
        await mini.SendAsync(Frame(6, "MiniGame", TaiXiuPlugin, new JsonObject { ["cmd"] = "1005" }));
        await mini.SendAsync(BetHistory());

        // One queue, in order: the first answer is the marker's, a command neither string could be read as — a routed "1007" would
        // answer {cmd:1007,…} first, a routed "1005" a snapshot. And by then both strings were handled: neither made a watcher.
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, host.Services.GetRequiredService<TaiXiuNarrator>().Watching);
    }

    /// <summary>A minigame frame of Tài Xỉu as the generation-B client writes it: the type as text (WHB:270-282).</summary>
    private static string TaiXiuText(long command, string? fields = null) =>
        TaiXiuText(command.ToString(CultureInfo.InvariantCulture), fields);

    private static string TaiXiuText(string command, string? fields = null) =>
        $$"""["6","MiniGame","{{TaiXiuPlugin}}",{"cmd":{{command}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";

    /// <summary>The card socket of a generation-B login, its lobby frames read: 100, 104 and the login's 317.</summary>
    private static async Task<WebSocket> GenerationBCardAsync(GameHostOverDatabase host, SignedIn player)
    {
        var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        return card;
    }

    /// <summary>The frames up to and including the first of <paramref name="command"/>, at most a few: what came before it is kept.</summary>
    private static async Task<List<string>> UntilCommandAsync(WebSocket socket, long command)
    {
        var frames = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            var frame = await ReceiveTextAtAsync(socket, Stopwatch.StartNew(), TimeSpan.FromSeconds(60));
            frames.Add(frame.Frame);
            if (JsonNode.Parse(frame.Frame)![1]?["cmd"]?.GetValue<long>() == command)
            {
                return frames;
            }
        }

        Assert.Fail($"No {command} in {string.Join(" ", frames)}");
        return frames;
    }

    /// <summary>The next text frame, and when it came on <paramref name="clock"/>; patient for <paramref name="patience"/>.</summary>
    private static async Task<(string Frame, TimeSpan At)> ReceiveTextAtAsync(WebSocket socket, Stopwatch clock, TimeSpan patience)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience);
        var buffer = new byte[64 * 1024];
        var length = 0;
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            length += received.Count;
            if (received.EndOfMessage)
            {
                return (System.Text.Encoding.UTF8.GetString(buffer, 0, length), clock.Elapsed);
            }
        }
    }
}
