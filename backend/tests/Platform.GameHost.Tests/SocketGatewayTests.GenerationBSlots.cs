using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3, step 1B on the real database (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1; HOP-DONG-MINI-SLOT.md §1-§3): a host of a
/// generation-B portal plays the gid 202 its client sends on the Kim Cương AnyTwo machine, 2202 — the row the store writes says so —
/// and tells every frame of it under 202: 1300, 1302, 1304, the lobby's 10000. A spin tells its row's id as <c>sid</c>, Mini Poker's
/// too; a refusal comes as <c>{cmd:1302, gid, mgs}</c> and a spin's own frame never carries <c>mgs</c> (KCC:322-324 reads its presence as
/// an error). Sunwin's host serves no 2202: no game its client plays.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string EveryKimCuongLine = "[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]";

    /// <summary>Red in all nine cells: three Reds on each of the twenty lines, 3× the stake a line on the AnyTwo machine (luatCHoiKimCuong.png).</summary>
    private static readonly short[] NineReds = [.. Enumerable.Repeat(KimCuongAnyTwoMachine.Red, 9)];

    [Fact]
    public async Task A_generation_b_kim_cuong_202_plays_the_any_two_machine_and_every_frame_it_reads_names_202_and_its_spin_id()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await OpenGenerationBSlotsAsync(host);
        var watcher = await host.SignUpAsync("genbslot01", "genbslotshow1");
        var player = await host.SignUpAsync("genbslot02", "genbslotshow2");
        using var watching = await GenerationBMiniAsync(host, watcher);
        using var mini = await GenerationBMiniAsync(host, player);

        // SRH:20-26: the window opens; answered under 202 with 2202's three pools, Sunwin's seeds (V571).
        await SendTextAsync(watching, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":202}]""");
        Assert.Equal($$"""[5,{"cmd":1300,"gid":202,"Js":[{{Seeds}}]}]""", await ReceiveTextAsync(watching));

        // The operator's grid for 2202: only the AnyTwo machine lays it, and it pays 20 lines × 3 × 1,000.
        await SlotOrderAsync(host, player.PlayerId, SlotMachines.KimCuongAnyTwoGid, NineReds);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":1000,"gid":202,"ls":{{EveryKimCuongLine}}}]""");
        var spun = JsonNode.Parse(await ReceiveTextAsync(mini))!.AsArray();
        Assert.Equal(5, spun[0]!.GetValue<int>());
        var body = spun[1]!.AsObject();
        Assert.False(body.ContainsKey("mgs"), body.ToJsonString());
        Assert.Equal(1302, body["cmd"]!.GetValue<long>());
        Assert.Equal(202, body["gid"]!.GetValue<long>());
        var (id, game, won) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, game);
        Assert.Equal(60_000, won);
        Assert.Equal(id, body["sid"]?.GetValue<long>());
        Assert.Equal(won, body["mX"]!.GetValue<long>());
        Assert.Equal("[5,5,5,5,5,5,5,5,5]", body["sbs"]!.ToJsonString());
        Assert.Equal(20, body["wls"]!.AsArray().Count);
        Assert.Equal(Grant - 20_000 + 60_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The pump reads 2202's pools moved by the spin: the zone following 202 is told them under 202.
        // As SlotPoolReader reads it: the pool's ledger account, never below its seed.
        var pool = await host.Db.ScalarAsync<long>(
            $"SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = {(short)AccountKind.SlotJackpot} AND a.owner_id = p.id WHERE p.game_id = 2202 AND p.stake = 1000");
        Assert.True(pool > 5_000_000);
        Assert.Equal(
            $$"""[5,{"cmd":1304,"gid":202,"Js":[{"J":500000,"aid":1,"b":100},{"J":{{pool}},"aid":1,"b":1000},{"J":50000000,"aid":1,"b":10000}]}]""",
            await ReceiveTextAsync(watching));
    }

    [Fact]
    public async Task A_generation_b_mini_poker_spin_tells_its_id_a_refusal_comes_as_1302_with_its_words_and_the_lobby_reads_202_never_2202()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await OpenGenerationBSlotsAsync(host);
        var player = await host.SignUpAsync("genbslot03", "genbslotshow3");
        using var mini = await GenerationBMiniAsync(host, player);

        // SRH:34-46: Mini Poker as Sunwin's, its spin's id added (MPC:330-331).
        await SlotOrderAsync(host, player.PlayerId, MiniPokerMachine.Gid, Queens);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":100,"gid":199,"ls":[0]}]""");
        var spinFrame = await ReceiveTextAsync(mini);
        var (id, game, _) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(MiniPokerMachine.Gid, game);
        Assert.Equal(
            $$"""[5,{"cmd":1302,"gid":199,"aid":1,"mX":250,"sbs":[44,45,28,22,9],"iJ":0,"sid":{{id.ToString(CultureInfo.InvariantCulture)}}}]""",
            spinFrame);

        // A stake no Kim Cương takes: the machine's words, under 202 (KCC:322-324); nothing written.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":150,"gid":202,"ls":{{EveryKimCuongLine}}}]""");
        Assert.Equal($$"""[5,{"cmd":1302,"gid":202,"mgs":"{{SlotMessages.InvalidBet}}"}]""", Unescape(await ReceiveTextAsync(mini)));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE player_id = {player.PlayerId}"));

        // WMH:118-137: the lobby's icons, each row naming its game as the client does (JC:39-46): 199 and 202, never 2202.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var lobby = await ReceiveTextAsync(mini);
        Assert.DoesNotContain("2202", lobby, StringComparison.Ordinal);
        var rows = JsonNode.Parse(lobby)![1]!["Js"]!.AsArray();
        Assert.Equal(10000, JsonNode.Parse(lobby)![1]!["cmd"]!.GetValue<long>());
        Assert.Equal("199,199,199,202,202,202", string.Join(',', rows.Select(row => row!["gid"]!.GetValue<long>())));
    }

    /// <summary>Sunwin's client has no gid 2202: open, with its pools there, a host of that wire neither answers nor spins it.</summary>
    [Fact]
    public async Task A_sunwin_host_serves_no_2202_even_open()
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenSlotsAsync(host);
        await new GameSwitchStore(host.Db.App).SetAsync(SlotMachines.KimCuongAnyTwoGid, open: true, "the tests", null, Ct);
        var player = await host.SignUpAsync("slotsun01", "slotsunshow1");
        await using var mini = await MiniGameAsync(host, player, json: false);

        await mini.SendAsync(SlotSubscribe(SlotMachines.KimCuongAnyTwoGid));
        await mini.SendAsync(SlotSpin(SlotMachines.KimCuongAnyTwoGid, 100, [.. Enumerable.Range(0, 20)]));
        await mini.SendAsync(SlotSubscribe(KimCuongClassicMachine.Gid));

        // One queue, in order: the first answer is 202's.
        Assert.Equal($$"""[5,{"cmd":1300,"gid":202,"Js":[{{Seeds}}]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    private static async Task OpenGenerationBSlotsAsync(GameHostOverDatabase host)
    {
        var switches = new GameSwitchStore(host.Db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid })
        {
            Assert.NotNull(await switches.SetAsync(game, open: true, "the tests", "open for the tests", Ct));
        }
    }

    /// <summary>The minigame socket as the generation-B client opens it and logs it in (WCH:252-270): told nothing after <c>[1,true]</c>.</summary>
    private static async Task<WebSocket> GenerationBMiniAsync(GameHostOverDatabase host, SignedIn player)
    {
        var mini = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/mini");
        await SendTextAsync(mini, $$"""[1,"MiniGame","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(mini));
        return mini;
    }

    /// <summary>The player's last spin as the store wrote it: its id, the game it ran as, and what it paid.</summary>
    private static async Task<(long Id, short Game, long Won)> SpinRowAsync(GameHostOverDatabase host, long playerId) =>
        (await host.Db.ScalarAsync<long>($"SELECT id FROM game.slot_spin WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1"),
            await host.Db.ScalarAsync<short>($"SELECT game_id FROM game.slot_spin WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1"),
            await host.Db.ScalarAsync<long>($"SELECT won + jackpot_won FROM game.slot_spin WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1"));
}
