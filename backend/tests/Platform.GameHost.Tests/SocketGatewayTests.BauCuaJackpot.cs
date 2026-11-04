using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.BauCua.Classic;
using Platform.Protocol.BauCua.LocThu;
using Platform.Protocol.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua's jackpot through the host (docs/THIET-KE-HU.md "Bầu Cua theo Mô hình A" — LAB ONLY; docs/HOP-DONG-BAU-CUA.md §10):
/// on only with its switch on AND public sign-up explicitly closed; the meter pushed with every table and every round's
/// start (the clients never ask for it), and Lộc Thú's Dual list; an operator's ask of a round no wallet bet in, with names
/// of the virtual table on the gate, popped at that round's close — the gate's pattern on the dice and the reels, the
/// pool shared to exactly the names the table showed on the gate, told right after the payment; the history page; and a
/// jackpot read that fails holds no round up (lead 2026-10-22) — the round told without its pop, the meter as last told.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly Dictionary<string, string> LocThuJackpotOn = new()
    {
        ["Jackpot:Games:16:Enabled"] = "true",
        ["Identity:RegistrationOpen"] = "false",
    };

    [Fact]
    public async Task An_ask_of_a_round_no_wallet_bet_in_pops_at_its_close_on_the_gates_pattern_shared_to_the_names_the_table_showed_there()
    {
        await using var host = await BauCuaHostAsync(virtualTable: true, crowd: new Dictionary<string, string>(SmallCrowd.Concat(LocThuJackpotOn)));
        await CrowdNamesAsync(host, "bcjpcrowd", SmallCrowdNames);
        var player = await host.SignUpAsync("bcjackpot01", "bcjackshow01");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        var table = host.Services.GetRequiredKeyedService<BauCuaVirtualTable>(BauCuaLocThuOptions.GameId);

        // A round whose table shows somebody on a gate already: the operator asks that gate.
        BauCuaRoundRecord? round = null;
        var gate = -1;
        IReadOnlyList<JackpotStake> names = [];
        for (var tries = 0; tries < 6 && gate < 0; tries++)
        {
            round = await NextRoundAsync(host, dual);
            if (table.ShownToTheClose(round.Id).NamesByGate.FirstOrDefault(entry => entry.Value.Count > 0) is { Value: not null } onAGate)
            {
                (gate, names) = (onAGate.Key, onAGate.Value);
            }
        }

        Assert.True(gate >= 0 && round is not null, "no round of six showed a name on any gate");

        var asked = await new BauCuaJackpotAsker(host.Db.App, [BauCuaLocThuOptions.GameId], [BauCuaLocThuOptions.GameId]).AskAsync(BauCuaLocThuOptions.GameId, gate, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // The reveal shows the pattern: the gate's animal on the three dice and on both reels.
        var finish = await ReceiveUntilAsync(dual, BauCuaLocThuWire.FinishGame);
        var face = gate.ToString(CultureInfo.InvariantCulture);
        Assert.Equal($$"""{"d1":{{face}},"d2":{{face}},"d3":{{face}}}""", finish["rt"]!.ToJsonString());
        Assert.Equal($$"""{"d1":{{face}},"d2":{{face}}}""", finish["dice"]!.ToJsonString());

        // Right after the payment, the pop: back to the seed, shared to the names shown on the gate — every one of them.
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);
        var pop = await ReceiveUntilAsync(dual, 206);
        Assert.Equal(50_000_000, pop["ba"]!.GetValue<long>());
        var winners = pop["wns"]!.AsArray().Select(winner => long.Parse(winner!["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture)).ToHashSet();
        Assert.Equal(names.Select(name => name.PlayerId).ToHashSet(), winners);

        var store = new JackpotStore(host.Db.App);
        var popped = await store.ReadPoppedAsync(BauCuaLocThuOptions.GameId, round!.Id, Ct);
        Assert.Equal(pop["wns"]!.AsArray().Sum(winner => winner!["mX"]!.GetValue<long>()), popped!.Amount);
        var dice = (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaLocThuOptions.GameId).ReadRoundAsync(round.Id, Ct))!;
        Assert.True(dice.Dice.IsTriple && (int)dice.Dice.First == gate && dice.Reels == new BauCuaReels(dice.Dice.First, dice.Dice.First));
    }

    [Fact]
    public async Task With_the_jackpot_on_the_table_brings_the_meter_and_the_Dual_list_every_start_brings_the_meter_and_the_history_shows_the_pops()
    {
        await using var host = await BauCuaHostAsync(crowd: LocThuJackpotOn);
        var player = await host.SignUpAsync("bcjackpot02", "bcjackshow02");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);

        Assert.Equal("""{"cmd":207,"ba":50000000,"gid":16}""", (await ReceiveUntilAsync(dual, 207)).ToJsonString());
        Assert.Equal("""{"cmd":10000,"Js":[{"gid":16,"ba":50000000}],"gid":16}""", (await ReceiveUntilAsync(dual, 10000)).ToJsonString());
        var round = await NextRoundAsync(host, dual);
        Assert.Equal("""{"cmd":207,"ba":50000000,"gid":16}""", (await ReceiveUntilAsync(dual, 207)).ToJsonString());

        // A pop of this round as the core writes it (the result's laying aside: this test reads the narration and the page).
        await PoppedForTheTestAsync(host, BauCuaLocThuOptions.GameId, round, gate: 4, amount: 41_000_000, results: "{4,4,4,4,4}", (901, "dao", 3_000, 30_750_000), (902, "giang", 1_000, 10_250_000));
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);
        Assert.Equal(
            """{"cmd":206,"ba":50000000,"wns":[{"uid":"901","mX":30750000},{"uid":"902","mX":10250000}],"gid":16}""",
            (await ReceiveUntilAsync(dual, 206)).ToJsonString());

        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        var history = await ReceiveUntilAsync(dual, 1963);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var item = history["items"]!.AsArray().Single()!;
        Assert.Equal(41_000_000, item["jackpotAmount"]!.GetValue<long>());
        Assert.Equal("[4,4,4,4,4]", item["results"]!.ToJsonString());
        Assert.Equal(
            """[{"displayName":"dao","jackpotWin":30750000,"betAmount":3000},{"displayName":"giang","jackpotWin":10250000,"betAmount":1000}]""",
            item["winners"]!.ToJsonString());
        Assert.InRange(DateTimeOffset.FromUnixTimeMilliseconds(item["timestamp"]!.GetValue<long>()), DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(10));
    }

    [Fact]
    public async Task With_its_switch_on_but_sign_up_not_explicitly_closed_the_jackpot_is_off_no_meter_and_an_empty_history()
    {
        await using var host = await BauCuaHostAsync(crowd: new Dictionary<string, string> { ["Jackpot:Games:16:Enabled"] = "true" });
        Assert.False(host.Services.GetRequiredKeyedService<BauCuaJackpot>(BauCuaLocThuOptions.GameId).On);
        var player = await host.SignUpAsync("bcjackpot03", "bcjackshow03");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);

        // Up to the next round's start nothing of the jackpot comes.
        for (var frames = 0; frames < 64; frames++)
        {
            var frame = await dual.ReceiveAsync();
            var cmd = frame.Count > 1 && frame[1] is JsonObject body ? body["cmd"]?.GetValue<long>() : null;
            Assert.False(cmd is 206 or 207 or 10000, frame.ToJsonString());
            if (cmd == BauCuaLocThuWire.StartGame)
            {
                break;
            }
        }

        await dual.SendAsync(Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":16}""", (await ReceiveUntilAsync(dual, 1963)).ToJsonString());
    }

    [Fact]
    public async Task The_classic_room_brings_its_own_meter_every_start_brings_it_and_a_popped_round_tells_its_pop_after_its_finish()
    {
        var host = await HostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:12:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" },
            services: services => services.AddKeyedSingleton(BauCuaClassicOptions.GameId, QuickClassicRounds));
        await using (host)
        {
            Assert.NotNull(await new Platform.Infrastructure.Games.GameSwitchStore(host.Db.App).SetAsync(BauCuaClassicOptions.GameId, open: true, "the tests", "open for the tests", Ct));
            host.Clock.Advance(TimeSpan.FromMinutes(2));
            var player = await host.SignUpAsync("bcjackpot04", "bcjackshow04");
            await using var room = await ClassicRoomAsync(host, player);

            Assert.Equal("""{"cmd":207,"ba":5000000,"gid":12}""", (await ReceiveUntilAsync(room, 207)).ToJsonString());
            var round = await NextClassicRoundAsync(host, room);
            Assert.Equal("""{"cmd":207,"ba":5000000,"gid":12}""", (await ReceiveUntilAsync(room, 207)).ToJsonString());

            await PoppedForTheTestAsync(host, BauCuaClassicOptions.GameId, round, gate: 1, amount: 5_013_000, results: "{1,1,1}", (903, "hoa", 1_000, 5_013_000));
            await ReceiveUntilAsync(room, BauCuaClassicWire.FinishGame);
            Assert.Equal("""{"cmd":206,"ba":5000000,"wns":[{"uid":"903","mX":5013000}],"gid":12}""", (await ReceiveUntilAsync(room, 206)).ToJsonString());
        }
    }

    [Fact]
    public async Task A_jackpot_read_that_fails_holds_no_round_up_it_is_told_without_its_pop_and_with_the_meter_as_last_told()
    {
        await using var host = await BauCuaHostAsync(virtualTable: true, crowd: new Dictionary<string, string>(SmallCrowd.Concat(LocThuJackpotOn)));
        await CrowdNamesAsync(host, "bcjpread", SmallCrowdNames);
        var player = await host.SignUpAsync("bcjackpot05", "bcjackshow05");
        await using var dual = await DualAsync(host, player, json: true);
        await JoinAsync(dual);
        var table = host.Services.GetRequiredKeyedService<BauCuaVirtualTable>(BauCuaLocThuOptions.GameId);

        BauCuaRoundRecord? round = null;
        var gate = -1;
        for (var tries = 0; tries < 6 && gate < 0; tries++)
        {
            round = await NextRoundAsync(host, dual);
            if (table.ShownToTheClose(round.Id).NamesByGate.FirstOrDefault(entry => entry.Value.Count > 0) is { Value: not null } onAGate)
            {
                gate = onAGate.Key;
            }
        }

        Assert.True(gate >= 0 && round is not null, "no round of six showed a name on any gate");
        var asked = await new BauCuaJackpotAsker(host.Db.App, [BauCuaLocThuOptions.GameId], [BauCuaLocThuOptions.GameId]).AskAsync(BauCuaLocThuOptions.GameId, gate, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // The shares unreadable to the runtime role: the close still pops — it only writes them — and the narrator's read of
        // the pop fails. The round is told whole without its pop, and the next starts, its meter the pool back at its seed.
        await RevokeSelectAsync(host, "game.jackpot_share");
        await ReceiveUntilAsync(dual, BauCuaLocThuWire.PayMoney);
        Assert.Equal(50_000_000, await NoPopUntilTheNextStartAsync(dual));
        Assert.NotNull(await new JackpotStore(host.Db.App).ReadPoppedAsync(BauCuaLocThuOptions.GameId, round!.Id, Ct));

        // The pool unreadable as well (the close's part of the jackpot fails too, and the round closes plainly): the rounds go
        // on, told with the meter as last told.
        await RevokeSelectAsync(host, "game.jackpot_pool");
        Assert.Equal(50_000_000, await NoPopUntilTheNextStartAsync(dual));
        Assert.Equal(50_000_000, await NoPopUntilTheNextStartAsync(dual));
    }

    private static async Task RevokeSelectAsync(GameHostOverDatabase host, string table)
    {
        await using var command = host.Db.Admin.CreateCommand($"REVOKE SELECT ON {table} FROM platform_app");
        await command.ExecuteNonQueryAsync(Ct);
    }

    // The frames up to the next round's start, none of them a pop; the meter that start brings.
    private static async Task<long> NoPopUntilTheNextStartAsync(TestSocket dual)
    {
        for (var frames = 0; frames < 2_000; frames++)
        {
            var frame = await dual.ReceiveAsync();
            var cmd = frame.Count > 1 && frame[1] is JsonObject body ? body["cmd"]?.GetValue<long>() : null;
            Assert.False(cmd == JackpotFrames.Pop, frame.ToJsonString());
            if (cmd == BauCuaLocThuWire.StartGame)
            {
                return (await ReceiveUntilAsync(dual, JackpotFrames.Meter))["ba"]!.GetValue<long>();
            }
        }

        throw new InvalidOperationException("No round started within 2,000 frames.");
    }

    // A popped ask of `round` and its shares, as the core's close writes them: what the narrators and the history read.
    private static async Task PoppedForTheTestAsync(
        GameHostOverDatabase host, short gameId, BauCuaRoundRecord round, int gate, long amount, string results, params (long Id, string Name, long Stake, long Won)[] shares)
    {
        await using var command = host.Db.Admin.CreateCommand(
            $"""
            WITH pop AS (
                INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
                VALUES ({gameId}, {round.Id}, {round.Gn}, {gate}, now(), 'the tests', 2, now(), {amount}, '{results}')
                RETURNING id)
            INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won)
            SELECT pop.id, s.player_id, s.display_name, s.stake, s.won
              FROM pop, unnest(ARRAY[{string.Join(',', shares.Select(share => share.Id))}]::bigint[],
                               ARRAY[{string.Join(',', shares.Select(share => $"'{share.Name}'"))}]::text[],
                               ARRAY[{string.Join(',', shares.Select(share => share.Stake))}]::bigint[],
                               ARRAY[{string.Join(',', shares.Select(share => share.Won))}]::bigint[]) AS s (player_id, display_name, stake, won)
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
