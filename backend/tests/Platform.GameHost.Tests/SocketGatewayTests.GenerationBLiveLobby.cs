using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.GameHost.Tests;

/// <summary>
/// Live L4d on the real game host of a gen-B portal and a real database (docs/cong/go88/HOP-DONG-LIVE.md §4): the lobby icons of the gen-B
/// Live games on the minigame socket. The lobby's 10001 makes both follow their game — Tài Xỉu Live's 10003 with its result told, Xóc Đĩa
/// Live's 10004 with its maintenance —; the Dealer's next round gives Tài Xỉu Live's clock, Xóc Đĩa Live's switch opened ends its
/// maintenance, and the Dealer's dice are told. The lobby's 10000 has the open game's row, its jackpot off, and none of the closed one's. The
/// 10002 ends the icons of that zone, and so does its socket's end.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_icon_of_the_live_games_is_told_their_maintenance_clock_and_dice_and_nothing_after_10002()
    {
        // The drivers', the tables' and the narrators' loops on real time: this test moves no clock.
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        // Trên Dưới open: the lobby's 10000 has its rows beside the Live game's.
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var taiXiu = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();
        var xocDia = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();

        // Tài Xỉu Live's newest Dealer round, 6-6-6, its result out; Xóc Đĩa Live told, its switch closed.
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        await mirror.SettleFromHistoryAsync(TaiXiuLiveGenB, 1_000, past, "666", null, null, null, false, past, Ct);
        await UntilLiveAsync(() => taiXiu.Open && taiXiu.LastTold is { ResultTold: true } told ? told : null);
        await UntilLiveAsync(() => xocDia.Open ? null : xocDia.LastTold);

        var watcher = await host.SignUpAsync("gblivei01", "gbliveishow1");
        var leaver = await host.SignUpAsync("gblivei02", "gbliveishow2");
        using var lobby = await GenerationBMiniAsync(host, watcher);
        using var other = await GenerationBMiniAsync(host, leaver);

        // WMH:111-137: the lobby subscribes. The jackpots' rows first: Tài Xỉu Live's with a pool of 0, its jackpot off, and its road's 18;
        // none of Xóc Đĩa Live's, closed (HOP-DONG-LIVE.md §4).
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var rows = (await UntilGenerationBLiveAsync(lobby, 10000))["Js"]!.AsArray().ToLookup(row => row!["gid"]!.GetValue<long>());
        Assert.True(rows.Contains(206));
        var taiXiuRow = Assert.Single(rows[10110])!;
        Assert.Equal((0L, 0L, "[18]"), (taiXiuRow["J"]!.GetValue<long>(), taiXiuRow["b"]!.GetValue<long>(), taiXiuRow["lRs"]!.ToJsonString()));
        Assert.False(rows.Contains(10109));

        // The icons: Tài Xỉu Live's dice told (TXLiveMinigameNode.ts:164-187), Xóc Đĩa Live's maintenance (MiniGameNode.ts:900-901).
        Assert.Equal("""{"cmd":10003,"gid":10110,"r":{"d1":6,"d2":6,"d3":6},"errC":0}""", (await UntilGenerationBLiveAsync(lobby, 10003)).ToJsonString());
        Assert.Equal("""{"cmd":10004,"gid":10109,"errC":10005}""", (await UntilGenerationBLiveAsync(lobby, 10004)).ToJsonString());
        await SendTextAsync(other, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal("""{"cmd":10003,"gid":10110,"r":{"d1":6,"d2":6,"d3":6},"errC":0}""", (await UntilGenerationBLiveAsync(other, 10003)).ToJsonString());
        Assert.Equal("""{"cmd":10004,"gid":10109,"errC":10005}""", (await UntilGenerationBLiveAsync(other, 10004)).ToJsonString());
        Assert.Equal((2, 2), (taiXiu.LobbyIcons, xocDia.LobbyIcons));

        // The Dealer opens a round, ours is laid on it: the icon counts down to the Dealer's close, the last dice gone.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        var clock = await UntilGenerationBLiveAsync(lobby, 10003, frame => frame["rmT"] is not null);
        Assert.Equal(["cmd", "gid", "rmT", "errC"], clock.Select(field => field.Key));
        Assert.InRange(clock["rmT"]!.GetValue<long>(), 1, 60_000);
        Assert.Equal(0L, clock["errC"]!.GetValue<long>());

        // Xóc Đĩa Live opened: its maintenance ends, told at the narrator's next reading of the switch.
        Assert.NotNull(await switches.SetAsync(XocDiaLiveGenB, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal("""{"cmd":10004,"gid":10109,"errC":0}""", (await UntilGenerationBLiveAsync(lobby, 10004)).ToJsonString());
        Assert.Equal("""{"cmd":10004,"gid":10109,"errC":0}""", (await UntilGenerationBLiveAsync(other, 10004)).ToJsonString());

        // WSMiniGamesHandle.ts:94-100, the lobby scene of the other zone ends: answered nothing, its icons follow nothing more.
        await SendTextAsync(other, """[6,"MiniGame","lobbyPlugin",{"cmd":10002}]""");
        await UntilLiveAsync(() => taiXiu.LobbyIcons == 1 && xocDia.LobbyIcons == 1 ? taiXiu : null);

        // The Dealer's dice: the zone still following is told them; the one that left gets the marker's answer, and no icon's frame before it.
        await feed.RevealAsync(TaiXiuLiveGenB, session, "456", Ct);
        Assert.Equal("""{"cmd":10003,"gid":10110,"r":{"d1":4,"d2":5,"d3":6},"errC":0}""", (await UntilGenerationBLiveAsync(lobby, 10003)).ToJsonString());
        await SendTextAsync(other, TaiXiuText("\"1007\"", """ "sid":"1","aid":"1" """));
        var beforeMarker = new List<string>();
        while (JsonNode.Parse(await ReceiveTextAsync(other)) is JsonArray frame && frame[1]?["cmd"]?.GetValue<long>() is var cmd && cmd != 1007)
        {
            beforeMarker.Add(frame.ToJsonString());
            Assert.True(beforeMarker.Count < 200, "No answer to the marker in 200 frames.");
        }

        Assert.DoesNotContain(beforeMarker, frame => frame.Contains("\"cmd\":10003", StringComparison.Ordinal) || frame.Contains("\"cmd\":10004", StringComparison.Ordinal));

        // The socket of the zone still following ends: its icons are let go as well (SocketSession disposes every watch).
        lobby.Abort();
        await UntilLiveAsync(() => taiXiu.LobbyIcons == 0 && xocDia.LobbyIcons == 0 ? taiXiu : null);
    }
}
