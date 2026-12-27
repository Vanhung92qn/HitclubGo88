using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MeoTaiLoc;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Mèo Tài Lộc on the real database (docs/cong/go88/HOP-DONG-SLOT-LON.md §6): a host of a generation-B portal plays the gid 224 its
/// client sends on the 605 machine — the row the store writes says so — and tells every frame of it under 224, in the shape
/// SlotCandyController.ts reads: 1300 with the jackpots IN IT (:558) and a free spins row for every one of the five stakes, and a spin
/// as a tumble — <c>rssbs</c> one grid more than <c>rwls</c>, every grid thirty cells, no <c>sbs</c> and no <c>wls</c> anywhere.
/// Closed, it is still answered: its spin is told why not.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short MeoTaiLoc = SlotMachines.MeoTaiLocGid;

    /// <summary>The one "line" this client sends: <c>ls:[0]</c>, and the stake rides every one of the thirty cells.</summary>
    private const string MeoTaiLocLine = "[0]";

    /// <summary>
    /// A grid that pays nothing: the nine paying symbols laid round and round, so the most of any of them is four — under the eight a
    /// win takes — with no Scatter and no Jackpot, and the multiplier 1 of a paid spin last.
    /// </summary>
    private static readonly short[] MeoTaiLocBlank =
    [
        2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4,
        1,
    ];

    /// <summary>
    /// A grid of eight Jacks on the bottom row and two cells over it, then the refill those eight cells take: columns 0 and 1 lose two
    /// each and the other four lose one, so the refill carries six cells at its <c>i = 0</c> and two at its <c>i = 1</c>, the rest −1.
    /// The refill brings eight of eight different symbols, so the tumble comes to rest on one tier.
    /// </summary>
    private static readonly short[] MeoTaiLocEightJacks =
    [
        10, 10, 10, 10, 10, 10, 10, 10, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7,
        2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        1,
    ];

    [Fact]
    public async Task A_generation_b_meo_tai_loc_224_plays_605_tells_its_jackpots_in_1300_and_sends_a_spin_as_a_tumble()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        var player = await host.SignUpAsync("genbmtl1", "genbmtlshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        // Closed as V860 brings it: 1300 is answered, the jackpots IN the frame — this client reads Js[indexBet].J the moment it
        // arrives (SlotCandyController.ts:558, :666-671) — and a row of free spins for each of the five stakes, in their own order.
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":224}]""");
        Assert.Equal(
            """[5,{"cmd":1300,"gid":224,"Js":[{"J":500000,"aid":1,"b":100},{"J":2500000,"aid":1,"b":500},{"J":5000000,"aid":1,"b":1000},{"J":25000000,"aid":1,"b":5000},{"J":50000000,"aid":1,"b":10000}],"fss":[{"b":100,"fs":0},{"b":500,"fs":0},{"b":1000,"fs":0},{"b":5000,"fs":0},{"b":10000,"fs":0}]}]""",
            await MeoTaiLocAnswerAsync(mini));

        // Its spin and its trial are told why not, under 224 (SlotCandyController.ts:568-576); nothing written.
        await SendTextAsync(mini, MeoTaiLocSpin(100));
        Assert.Equal($$"""[5,{"cmd":1302,"gid":224,"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await MeoTaiLocAnswerAsync(mini)));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // Open: a grid that pays nothing — one grid, no tier, no money, no screen.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(MeoTaiLoc, open: true, "the tests", "open for the tests", Ct));
        await Task.Delay(SlotBoard.Every + SlotBoard.Every, Ct);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, MeoTaiLoc, MeoTaiLocBlank);
        await SendTextAsync(mini, MeoTaiLocSpin(100));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":224,"rssbs":[[2,3,4,5,6,7,8,9,10,2,3,4,5,6,7,8,9,10,2,3,4,5,6,7,8,9,10,2,3,4]],"rwls":[],"mX":0,"fss":0,"iJ":false,"bw":false,"hFS":false,"hMG":false}]""",
            await MeoTaiLocAnswerAsync(mini));
        Assert.Equal(Grant - 3_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Eight Jacks: one tier, the whole grid's Jacks cleared at once, the refill its own grid — 3,000 bet, 5% of it a cell, 1,500.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, MeoTaiLoc, MeoTaiLocEightJacks);
        await SendTextAsync(mini, MeoTaiLocSpin(100));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":224,"rssbs":[[10,10,10,10,10,10,10,10,2,3,4,5,6,7,8,9,2,3,4,5,6,7,8,9,2,3,4,5,6,7],[2,3,4,5,6,7,8,9,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1]],"rwls":[[{"sbId":10,"crd":1500,"sbC":8}]],"mX":1500,"fss":0,"iJ":false,"bw":false,"hFS":false,"hMG":false}]""",
            await MeoTaiLocAnswerAsync(mini));

        var (id, game, won) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(MeoTaiLoc, game);
        Assert.Equal(1_500, won);
        Assert.Equal(MeoTaiLocEightJacks, await host.Db.ScalarAsync<short[]>($"SELECT symbols FROM game.slot_spin WHERE id = {id}"));
        Assert.Equal(3_000, await host.Db.ScalarAsync<long>($"SELECT total_bet FROM game.slot_spin WHERE id = {id}"));
        Assert.Equal(Grant - 6_000 + 1_500, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // A trial (1307) writes no row and is read on the same branch: the client only ever sees a tumble it can step through.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, MeoTaiLocSpin(10_000, trial: true));
        var trial = JsonNode.Parse(await MeoTaiLocAnswerAsync(mini))![1]!.AsObject();
        Assert.Equal(1307, trial["cmd"]!.GetValue<long>());
        Assert.True(trial["mX"]!.GetValue<long>() > 0);
        Assert.Equal(trial["rwls"]!.AsArray().Count + 1, trial["rssbs"]!.AsArray().Count);
        Assert.All(trial["rssbs"]!.AsArray(), grid => Assert.Equal(MeoTaiLocGrid.Cells, grid!.AsArray().Count));
        Assert.False(trial.ContainsKey("sbs"));
        Assert.False(trial.ContainsKey("wls"));
        Assert.False(trial.ContainsKey("mgs"));
        Assert.Equal(2, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // The lobby's icons read 224, never 605 (MiniGameData.ts:110-135): its three stakes of the five are the tile's three labels.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var lobby = await ReceiveLobbyFrameAsync(mini);
        var rows = JsonNode.Parse(lobby)![1]!["Js"]!.AsArray().Where(row => row!["gid"]!.GetValue<long>() == 224).ToList();
        Assert.Equal(5, rows.Count);
    }

    /// <summary>A spin of Mèo Tài Lộc as SlotRequestHandle.ts:34-46 sends it (the trial's under 1307, :67-79): <c>ls</c> always [0].</summary>
    private static string MeoTaiLocSpin(long stake, bool trial = false) =>
        $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":{{(trial ? 1307 : 1302)}},"aid":1,"b":{{stake}},"gid":224,"ls":{{MeoTaiLocLine}}}]""";

    /// <summary>The next frame that is no 1304: a zone following 224 is pushed one whenever a pool moves.</summary>
    private static async Task<string> MeoTaiLocAnswerAsync(WebSocket socket)
    {
        while (true)
        {
            var frame = await ReceiveTextAsync(socket);
            if (JsonNode.Parse(frame)![1]?["cmd"]?.GetValue<long>() != SlotWire.Jackpots)
            {
                return frame;
            }
        }
    }
}
