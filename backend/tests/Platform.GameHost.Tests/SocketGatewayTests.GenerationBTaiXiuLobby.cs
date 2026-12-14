using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 C8 on the real database (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9): the generation-B lobby icon of Tài Xỉu. A zone that sent the
/// lobby's 10001 and does not watch the game is told the round — a 1016, then a 1015 for the totals and the close —, and not a die before
/// the close's COMMIT (CLAUDE.md rule 17). Its 1005 stops the icon's frames, its 1006 brings a fresh 1016 — to a zone that sent 10001
/// alone —; its 10002 ends them, and so does its socket's end. Sunwin's 10001 makes no icon follow anything.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_icon_is_told_1016_then_1015_and_not_a_die_before_the_round_closed()
    {
        await using var host = await GenerationBHostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var tai = await host.SignUpAsync("genbicon01", "genbiconshow1");
        var xiu = await host.SignUpAsync("genbicon02", "genbiconshow2");
        var watcher = await host.SignUpAsync("genbicon03", "genbiconshow3");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        var told = new List<string>();

        // WMH:111-137: the lobby subscribes. No jackpot to tell (the switch is off, no slot is open): the icon's frames alone — its
        // clock, then its money (TXN:221-229, 242-249).
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        told.AddRange(await IconFollowsAsync(lobby, 0, 0));
        await LiveIconsUnderMaintenanceAsync(lobby);
        Assert.Equal(1, narrator.LobbyWatching);
        Assert.Equal(0, narrator.Watching);

        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        told.Add(await ReceiveTextAsync(lobby));
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":30000,"sTB":20000}}]""", told[^1]);

        // Through the betting time and up to the close: not a die in anything the icon was told.
        Assert.All(told, frame => Assert.DoesNotContain("\"d1\"", frame, StringComparison.Ordinal));

        // The close: its 1015 with the dice and the matched total (TXN:254-260) — or, seen late, a 1016 of the result phase with
        // them —, told once the round is closed in the database, never before.
        var playing = PlayOutAsync(host, round);
        var close = await ReceiveTextAsync(lobby);
        var world = new TaiXiuWorld(host.Db);
        Assert.NotEqual(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        told.Add(close);
        var dice = (await playing).Dice!.Value;
        if (close.StartsWith("""[5,{"cmd":1015,""", StringComparison.Ordinal))
        {
            Assert.Equal(
                $$"""[5,{"cmd":1015,"d":{"cmd":1004,"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}},"gBB":20000""" + "}}]",
                close);
        }
        else
        {
            var shown = JsonNode.Parse(close)![1]!.AsObject();
            Assert.Equal(1016, shown["cmd"]!.GetValue<long>());
            Assert.Equal(3, shown["gS"]!.GetValue<long>());
            Assert.Equal((dice.First, dice.Second, dice.Third), (shown["d1"]!.GetValue<int>(), shown["d2"]!.GetValue<int>(), shown["d3"]!.GetValue<int>()));
        }

        // C8's load, one lobby-only socket through a round (lead's condition 4; NHAT-KY): what it was told from its 10001 to the close.
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"lobby icon: {told.Count} frames, {told.Sum(frame => Encoding.UTF8.GetByteCount(frame))} bytes — {string.Join(" ", told.Select(frame => $"{Encoding.UTF8.GetByteCount(frame)}B:{frame}"))}");
    }

    [Fact]
    public async Task A_generation_b_lobby_icon_stops_while_the_window_is_open_and_1006_brings_a_fresh_1016_only_to_a_zone_that_sent_10001()
    {
        await using var host = await GenerationBHostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var player = await host.SignUpAsync("genbicon04", "genbiconshow4");
        var bettor = await host.SignUpAsync("genbicon05", "genbiconshow5");
        var plainPlayer = await host.SignUpAsync("genbicon06", "genbiconshow6");
        using var mini = await GenerationBMiniAsync(host, player);
        using var other = await GenerationBMiniAsync(host, bettor);
        using var plain = await GenerationBMiniAsync(host, plainPlayer);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(mini, 0, 0);
        await LiveIconsUnderMaintenanceAsync(mini);

        // TRH:34-39, the window opens: its 1005, and from now on the window's frames alone — the icon reads them too (TXN:219-240).
        await SendTextAsync(mini, TaiXiuText(1005));
        Assert.Equal(1005, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":20000,"tU":1}}]}]""", await ReceiveTextAsync(mini));

        // TRH:40-43, the window closes: a fresh 1016, then the money as it stands.
        await SendTextAsync(mini, TaiXiuText(1006));
        await IconFollowsAsync(mini, 0, 20_000);

        // A zone that never sent 10001 has no icon to tell: its 1005 and 1006 leave it watching nothing — whatever is told next.
        await SendTextAsync(plain, TaiXiuText(1005));
        Assert.Equal(1005, JsonNode.Parse(await ReceiveTextAsync(plain))![1]!["cmd"]!.GetValue<long>());
        await SendTextAsync(plain, TaiXiuText(1006));
        await SendTextAsync(plain, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(plain))![1]!["cmd"]!.GetValue<long>());
        Assert.Equal((1, 0), (narrator.LobbyWatching, narrator.Watching));
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":30000,"sTB":20000}}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(plain, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(plain))![1]!["cmd"]!.GetValue<long>());

        // The socket's end: its watches are disposed with it (SocketSession.ForgetWatches), and the icon's leaves the narrator.
        mini.Abort();
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        gone.CancelAfter(TimeSpan.FromSeconds(15));
        while (narrator.LobbyWatching != 0)
        {
            await Task.Delay(20, gone.Token);
        }
    }

    [Fact]
    public async Task A_generation_b_lobby_icon_is_told_nothing_after_10002_and_a_fresh_1016_after_the_next_10001()
    {
        await using var host = await GenerationBHostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var leaver = await host.SignUpAsync("genbicon07", "genbiconshow7");
        var bettor = await host.SignUpAsync("genbicon08", "genbiconshow8");
        using var lobby = await GenerationBMiniAsync(host, leaver);
        using var other = await GenerationBMiniAsync(host, bettor);
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(lobby, 0, 0);
        await LiveIconsUnderMaintenanceAsync(lobby);
        await SendTextAsync(other, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(other, 0, 0);
        await LiveIconsUnderMaintenanceAsync(other);
        Assert.Equal(2, narrator.LobbyWatching);

        // WSMiniGamesHandle.ts:94-100, the lobby scene ends: answered nothing, and the icon of that zone is told nothing more.
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10002}]""");
        await SendTextAsync(lobby, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(lobby))![1]!["cmd"]!.GetValue<long>());
        Assert.Equal(1, narrator.LobbyWatching);

        // The totals change: the zone still following is told them; the one that left gets the marker's answer next.
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":0,"sTB":20000}}]""", await ReceiveTextAsync(other));
        await SendTextAsync(lobby, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(lobby))![1]!["cmd"]!.GetValue<long>());

        // Back in the lobby (LobbyViewController.ts:820): its 10001 brings a fresh 1016, the money as it stands — as at the first.
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(lobby, 0, 20_000);
        await LiveIconsUnderMaintenanceAsync(lobby);
        Assert.Equal(2, narrator.LobbyWatching);
    }

    [Fact]
    public async Task A_sunwin_host_s_10001_makes_no_lobby_icon_follow_tai_xiu()
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("sunicon01", "suniconshow1");
        await using var mini = await MiniGameAsync(host, player, json: true);

        // One queue, in order: no slot is open, so the jackpots' 10001 answers nothing — and the next frame is the marker's, no 1016.
        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));
        await mini.SendAsync(BetHistory());
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, host.Services.GetRequiredService<TaiXiuNarrator>().LobbyWatching);
    }

    /// <summary>
    /// The icon's 1016 of the betting phase — its clock, no money and no die (TXN:221-229) — then its money as a 1015 (TXN:242-249):
    /// what a zone that sent 10001 is told first, and again when its window closes. Returns both frames.
    /// </summary>
    private static async Task<string[]> IconFollowsAsync(WebSocket socket, long tai, long xiu)
    {
        var clock = await ReceiveTextAsync(socket);
        var shown = JsonNode.Parse(clock)![1]!.AsObject();
        Assert.Equal(1016, shown["cmd"]!.GetValue<long>());
        Assert.Equal(2, shown["gS"]!.GetValue<long>());
        Assert.InRange(shown["rmT"]!.GetValue<long>(), 1, 50_000);
        Assert.Equal(15_000, shown["tFP"]!.GetValue<long>());
        Assert.Equal(["cmd", "gS", "rmT", "tFP"], shown.Select(field => field.Key));
        var money = await ReceiveTextAsync(socket);
        Assert.Equal($$"""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":{{tai}},"sTB":{{xiu}}""" + "}}]", money);
        return [clock, money];
    }

    /// <summary>
    /// The gen-B Live games' icons (10003, 10004; docs/cong/go88/HOP-DONG-LIVE.md §4), which follow the lobby's 10001 after Tài Xỉu's
    /// (ZoneCommands.ForGenerationB): their switches closed, each told the maintenance alone — and nothing more while no switch moves.
    /// </summary>
    private static async Task LiveIconsUnderMaintenanceAsync(WebSocket socket)
    {
        Assert.Equal("""[5,{"cmd":10003,"gid":10110,"errC":10005}]""", await ReceiveTextAsync(socket));
        Assert.Equal("""[5,{"cmd":10004,"gid":10109,"errC":10005}]""", await ReceiveTextAsync(socket));
    }

    /// <summary>The next frame that is not the lobby icon's (1015, 1016): a zone that sent 10001 hears of Tài Xỉu's round too (C8).</summary>
    private static async Task<string> ReceiveBesideTheIconAsync(WebSocket socket)
    {
        while (true)
        {
            var (frame, _) = await ReceiveTextAtAsync(socket, Stopwatch.StartNew(), TimeSpan.FromSeconds(60));
            if (JsonNode.Parse(frame)![1]?["cmd"]?.GetValue<long>() is not (1015 or 1016))
            {
                return frame;
            }
        }
    }
}
