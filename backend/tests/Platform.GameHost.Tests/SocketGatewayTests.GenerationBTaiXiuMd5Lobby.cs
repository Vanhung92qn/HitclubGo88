using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lane's step M3e on the real database (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.10): Tài Xỉu MD5's icon in the generation-B lobby.
/// A zone that sent the lobby's 10001 is told MD5's round beside Tài Xỉu 100's — a 2011, then Tài Xỉu's 1015 wrapping 2005, 2007 and
/// 2006 (TXN5 = T103/TXMd5MinigameNode.ts:185-306) —, under a watch of its own: MD5's window stops its icon alone, its 2001 brings a fresh
/// 2011, the lobby's 10002 stops both. Not a die, an <c>rs</c> or the key before the close's COMMIT (CLAUDE.md rule 17). The lobby's 10000
/// carries MD5's row for the Hitclub tile's road, its <c>J</c> 0 whatever the house fund holds (the lead's Q2 of M3e, 2026-12-15).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_icon_of_md5_is_told_2011_then_its_1015s_its_row_has_no_jackpot_and_no_die_comes_before_the_close()
    {
        await using var host = await Md5HostAsync(fund: 1_000_000_000);
        await OpenTaiXiuRoundAsync(host);
        var round = await OpenMd5RoundAsync(host);
        var md5 = host.Services.GetRequiredKeyedService<TaiXiuNarrator>(TaiXiuMd5Game.GameId);
        var classic = host.Services.GetRequiredService<TaiXiuNarrator>();
        var commitment = await Md5CommitmentAsync(host, round.Id);
        var tai = await host.SignUpAsync("md5icon01", "md5iconshow1");
        var xiu = await host.SignUpAsync("md5icon02", "md5iconshow2");
        var watcher = await host.SignUpAsync("md5icon03", "md5iconshow3");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        var told = new List<string>();

        // The jackpots' answer first: MD5's row alone (no slot, Trên Dưới or Tài Xỉu jackpot is on), J 0 though its fund holds
        // 1,000,000,000, its road empty — no round settled yet. Then the icons, each its own: Tài Xỉu's, the Live games', MD5's.
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal("""[5,{"cmd":10000,"Js":[{"J":0,"aid":1,"b":0,"gid":101,"lRs":[]}]}]""", await ReceiveTextAsync(lobby));
        await IconFollowsAsync(lobby, 0, 0);
        await LiveIconsUnderMaintenanceAsync(lobby);
        told.AddRange(await Md5IconFollowsAsync(lobby, 0, 0));
        Assert.Equal((1, 1), (classic.LobbyWatching, md5.LobbyWatching));
        Assert.Equal((0, 0), (classic.Watching, md5.Watching));

        await SendTextAsync(mini, Md5Bet(round.Sid, 30_000, 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":30000}]}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(other, Md5Bet(round.Sid, 20_000, 2));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":2,"b":20000}]}]""", await ReceiveTextAsync(other));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        told.Add(await ReceiveMd5IconAsync(lobby));
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":30000},{"eid":2,"v":20000}]}}]""", told[^1]);

        // Through the betting time: not a die, an rs or the round's key in anything the icon was told.
        Assert.All(told, frame => Assert.DoesNotContain("\"d1\"", frame, StringComparison.Ordinal));
        Assert.All(told, frame => Assert.DoesNotContain("\"rs\"", frame, StringComparison.Ordinal));
        Assert.All(told, frame => Assert.DoesNotContain(commitment.Key, frame, StringComparison.Ordinal));

        // The close: its 1015 with the dice alone (TXN5:211-212, 284-295) — or, seen late, a 2011 of the result phase with them —, told
        // once the round is closed in the database, never before.
        var playing = PlayOutAsync(host, round);
        var close = await ReceiveMd5IconCloseAsync(lobby);
        Assert.NotEqual(RoundStatus.Open, (await new TaiXiuWorld(host.Db).Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var played = await playing;
        var dice = played.Dice!.Value;
        Assert.Equal(commitment.Drawn, dice);
        if (close.StartsWith("""[5,{"cmd":1015,""", StringComparison.Ordinal))
        {
            Assert.Equal($$"""[5,{"cmd":1015,"d":{"cmd":2006,"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}}""" + "}}]", close);
        }
        else
        {
            var shown = JsonNode.Parse(close)![1]!.AsObject();
            Assert.Equal((2011L, 3L), (shown["cmd"]!.GetValue<long>(), shown["gS"]!.GetValue<long>()));
            Assert.Equal((dice.First, dice.Second, dice.Third), (shown["d1"]!.GetValue<int>(), shown["d2"]!.GetValue<int>(), shown["d3"]!.GetValue<int>()));
        }

        Assert.DoesNotContain("\"rs\"", close, StringComparison.Ordinal);

        // Settled: the row's road has the round's total; its J still 0.
        Assert.Equal(RoundStatus.Settled, played.Status);
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{"J":0,"aid":1,"b":0,"gid":101,"lRs":[{{dice.Total}}]}]}]""", await ReceiveLobbyRowsAsync(lobby));
    }

    [Fact]
    public async Task The_md5_window_stops_its_own_icon_alone_its_2001_brings_a_fresh_2011_and_10002_stops_both_icons()
    {
        await using var host = await Md5HostAsync(fund: 1_000_000_000);
        var taiXiuRound = await OpenTaiXiuRoundAsync(host);
        var round = await OpenMd5RoundAsync(host);
        var md5 = host.Services.GetRequiredKeyedService<TaiXiuNarrator>(TaiXiuMd5Game.GameId);
        var classic = host.Services.GetRequiredService<TaiXiuNarrator>();
        var player = await host.SignUpAsync("md5icon04", "md5iconshow4");
        var taiXiuBettor = await host.SignUpAsync("md5icon05", "md5iconshow5");
        var md5Bettor = await host.SignUpAsync("md5icon06", "md5iconshow6");
        var follower = await host.SignUpAsync("md5icon07", "md5iconshow7");
        using var mini = await GenerationBMiniAsync(host, player);
        using var taiXiuBets = await GenerationBMiniAsync(host, taiXiuBettor);
        using var md5Bets = await GenerationBMiniAsync(host, md5Bettor);
        using var still = await GenerationBMiniAsync(host, follower);
        foreach (var socket in new[] { mini, still })
        {
            await SendTextAsync(socket, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
            Assert.Equal(10000, JsonNode.Parse(await ReceiveTextAsync(socket))![1]!["cmd"]!.GetValue<long>());
            await IconFollowsAsync(socket, 0, 0);
            await LiveIconsUnderMaintenanceAsync(socket);
            await Md5IconFollowsAsync(socket, 0, 0);
        }

        // TXR:20-30, MD5's window opens: its 2000, and from now on its window's frames alone — the bubble reads them too (TXN5:217-240).
        await SendTextAsync(mini, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());

        // A bet on each game: Tài Xỉu 100's icon still follows its round on this zone; MD5's is told by the window alone.
        await SendTextAsync(taiXiuBets, TaiXiuText(1000, $$""" "b":20000,"sid":{{taiXiuRound.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(taiXiuBets));
        await SendTextAsync(md5Bets, Md5Bet(round.Sid, 20_000, 2));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":2,"b":20000}]}]""", await ReceiveTextAsync(md5Bets));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        var heard = new[] { await ReceiveTextAsync(mini), await ReceiveTextAsync(mini) };
        Assert.Contains("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":0,"sTB":20000}}]""", heard);
        Assert.Contains("""[5,{"cmd":2007,"bs":[{"eid":1,"v":0,"bc":0},{"eid":2,"v":20000,"bc":1}]}]""", heard);
        // The zone that never opened a window is told both icons' totals.
        var followed = new[] { await ReceiveTextAsync(still), await ReceiveTextAsync(still) };
        Assert.Contains("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":0,"sTB":20000}}]""", followed);
        Assert.Contains("""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":0},{"eid":2,"v":20000}]}}]""", followed);

        // TXR:46-51, MD5's window closes: a fresh 2011 with the money as it stands, then its 1015 (the lead's Q1 of M3e).
        await SendTextAsync(mini, Md5Text(2001));
        await Md5IconFollowsAsync(mini, 0, 20_000);
        Assert.Equal((2, 2, 0), (classic.LobbyWatching, md5.LobbyWatching, md5.Watching));

        // WSMiniGamesHandle.ts:94-100, the lobby scene ends: neither icon of that zone is told anything more. The zone still following is
        // told the next totals; the one that left answers the marker next.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10002}]""");
        await SendTextAsync(mini, Md5Text(2010, """ "aid":"1" """));
        Assert.Equal("""[5,{"cmd":2010,"jpL":[]}]""", await ReceiveTextAsync(mini));
        Assert.Equal((1, 1), (classic.LobbyWatching, md5.LobbyWatching));
        await SendTextAsync(md5Bets, Md5Bet(round.Sid, 10_000, 2));
        Assert.Equal(2002, JsonNode.Parse(await ReceiveTextAsync(md5Bets))![1]!["cmd"]!.GetValue<long>());
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":0},{"eid":2,"v":30000}]}}]""", await ReceiveTextAsync(still));
        await SendTextAsync(mini, Md5Text(2010, """ "aid":"1" """));
        Assert.Equal("""[5,{"cmd":2010,"jpL":[]}]""", await ReceiveTextAsync(mini));
    }

    /// <summary>
    /// MD5's icon as a zone that sent 10001 is told it first, and again when its window closes: the 2011 of the betting phase — its clock,
    /// the betting and paying times, each side's money, no die (TXN5:254-283) — then the 1015 of the totals. Returns both frames.
    /// </summary>
    private static async Task<string[]> Md5IconFollowsAsync(WebSocket socket, long tai, long xiu)
    {
        var clock = await ReceiveTextAsync(socket);
        var shown = JsonNode.Parse(clock)![1]!.AsObject();
        Assert.Equal(["cmd", "gS", "rmT", "tFB", "tFP", "bs"], shown.Select(field => field.Key));
        Assert.Equal((2011L, 2L), (shown["cmd"]!.GetValue<long>(), shown["gS"]!.GetValue<long>()));
        Assert.InRange(shown["rmT"]!.GetValue<long>(), 1, 50_000);
        Assert.Equal((50_000L, 15_000L), (shown["tFB"]!.GetValue<long>(), shown["tFP"]!.GetValue<long>()));
        Assert.Equal($$"""[{"eid":1,"v":{{tai}}},{"eid":2,"v":{{xiu}}}]""", shown["bs"]!.ToJsonString());
        var money = await ReceiveTextAsync(socket);
        Assert.Equal($$"""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":{{tai}}},{"eid":2,"v":{{xiu}}}]""" + "}}]", money);
        return [clock, money];
    }

    /// <summary>
    /// The next frame of MD5's icon — a 2011, or a 1015 wrapping 2005, 2006 or 2007 — passing over what else a lobby zone hears: Tài Xỉu
    /// 100's icon (1015 of its own commands, 1016), the Live icons (10003, 10004) and the jackpots (10000). Anything else fails.
    /// </summary>
    private static async Task<string> ReceiveMd5IconAsync(WebSocket socket) =>
        await ReceiveLobbyAsync(socket, body => body["cmd"]!.GetValue<long>() switch
        {
            2011 => true,
            1015 => body["d"]!["cmd"]!.GetValue<long>() is >= 2005 and <= 2007,
            _ => false,
        });

    /// <summary>
    /// MD5's close as the icon is told it: its 1015 of 2006 — or, seen late, a 2011 of the result phase. A retelling of the betting phase
    /// before it (a 2011 without <c>gS</c> 3, or the totals' 1015) is passed over, and must hold no die.
    /// </summary>
    private static async Task<string> ReceiveMd5IconCloseAsync(WebSocket socket)
    {
        for (var i = 0; i < 8; i++)
        {
            var frame = await ReceiveMd5IconAsync(socket);
            var body = JsonNode.Parse(frame)![1]!.AsObject();
            if (body["cmd"]!.GetValue<long>() == 2011 ? body["gS"]!.GetValue<long>() == 3 : body["d"]!["cmd"]!.GetValue<long>() == 2006)
            {
                return frame;
            }

            Assert.DoesNotContain("\"d1\"", frame, StringComparison.Ordinal);
        }

        Assert.Fail("No close of MD5's icon in eight frames.");
        return null!;
    }

    /// <summary>The next 10000, passing over the icons' frames.</summary>
    private static async Task<string> ReceiveLobbyRowsAsync(WebSocket socket) =>
        await ReceiveLobbyAsync(socket, body => body["cmd"]!.GetValue<long>() == 10000);

    private static async Task<string> ReceiveLobbyAsync(WebSocket socket, Func<JsonObject, bool> wanted)
    {
        while (true)
        {
            var (frame, _) = await ReceiveTextAtAsync(socket, Stopwatch.StartNew(), TimeSpan.FromSeconds(60));
            var body = JsonNode.Parse(frame)![1]!.AsObject();
            if (wanted(body))
            {
                return frame;
            }

            Assert.True(body["cmd"]!.GetValue<long>() is 1015 or 1016 or 10000 or 10003 or 10004 or 2011, $"Not a lobby frame: {frame}");
        }
    }
}
