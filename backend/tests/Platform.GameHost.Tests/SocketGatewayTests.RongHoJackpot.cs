using System.Globalization;
using System.Text.Json.Nodes;
using Games.RongHo;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.RongHo;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RongHo;
using Platform.Protocol.Jackpot;
using Platform.Protocol.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ's jackpot through the host (docs/THIET-KE-HU.md model A, version 2 — LAB ONLY; docs/HOP-DONG-RONG-HO.md §8): on only
/// with its switch on AND public sign-up explicitly closed; the meter pushed with every table and every round's start; an
/// operator's ask, with names of the virtual table or a real player on the side, popped at that round's close — a pair of the
/// side, five gems of its colour, the pool shared to exactly those on it, told right after the payment, a real player's share
/// already in the payment's gold; and the history page, its gate in <c>blacks</c>.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly Dictionary<string, string> RongHoJackpotOn = new()
    {
        ["Jackpot:Games:507:Enabled"] = "true",
        ["Identity:RegistrationOpen"] = "false",
    };

    [Fact]
    public async Task A_rong_ho_ask_of_a_round_no_wallet_bet_in_pops_at_its_close_on_the_sides_pair_and_gems_shared_to_the_names_shown_there()
    {
        await using var host = await RongHoHostAsync(virtualTable: true, crowd: new Dictionary<string, string>(RongHoSmallCrowd.Concat(RongHoJackpotOn)));
        await CrowdNamesAsync(host, "rhjpcrowd", SmallCrowdNames);
        var player = await host.SignUpAsync("rhjackpot01", "rhjackshow01");
        await using var socket = await DualAsync(host, player, json: true);
        await RongHoJoinAsync(socket);
        var table = host.Services.GetRequiredKeyedService<RongHoVirtualTable>(RongHoGame.GameId);

        // A round whose table shows somebody on a side already: the operator asks that side.
        RongHoRoundRecord? round = null;
        var gate = 0;
        IReadOnlyList<JackpotStake> names = [];
        for (var tries = 0; tries < 6 && gate == 0; tries++)
        {
            round = await RongHoNextRoundAsync(host, socket);
            var shown = table.ShownToTheClose(round.Id).NamesByGate;
            foreach (var side in JackpotPattern.Gates)
            {
                if (gate == 0 && shown.TryGetValue((int)side, out var onIt) && onIt.Count > 0)
                {
                    (gate, names) = ((int)side, onIt);
                }
            }
        }

        Assert.True(gate != 0 && round is not null, "no round of six showed a name on a side");
        var asked = await new RongHoJackpotAsker(host.Db.App).AskAsync(RongHoGame.GameId, gate, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // The reveal shows the pattern: the side wins, five gems of its colour.
        var finish = await ReceiveUntilAsync(socket, RongHoWire.FinishGame);
        Assert.Equal(gate, finish["gr"]!.GetValue<long>());
        var colour = JackpotPattern.ColourOf((Gate)gate).ToString(CultureInfo.InvariantCulture);
        Assert.Equal($$"""{"d1":{{colour}},"d2":{{colour}},"d3":{{colour}},"d4":{{colour}},"d5":{{colour}}}""", finish["dice"]!.ToJsonString());

        // Right after the payment, the pop: back to the seed, shared to the names shown on the side — every one of them.
        await ReceiveUntilAsync(socket, RongHoWire.PayMoney);
        var pop = await ReceiveUntilAsync(socket, JackpotFrames.Pop);
        Assert.Equal(50_000_000, pop["ba"]!.GetValue<long>());
        var winners = pop["wns"]!.AsArray().Select(winner => long.Parse(winner!["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture)).ToHashSet();
        Assert.Equal(names.Select(name => name.PlayerId).ToHashSet(), winners);

        var popped = await new JackpotStore(host.Db.App).ReadPoppedAsync(RongHoGame.GameId, round!.Id, Ct);
        Assert.Equal(pop["wns"]!.AsArray().Sum(winner => winner!["mX"]!.GetValue<long>()), popped!.Amount);
        var laid = await RongHoRoundAsync(host, round.Id);
        Assert.True(laid.Coup.ResultCode == gate && laid.Gems.AreAlike, $"{laid.Coup} {laid.Gems}");
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task With_the_rong_ho_jackpot_on_the_table_and_every_start_bring_the_meter_a_pop_follows_the_payment_and_the_history_shows_it(bool json)
    {
        await using var host = await RongHoHostAsync(crowd: RongHoJackpotOn);
        var player = await host.SignUpAsync(json ? "rhjackpot02" : "rhjackpot03", json ? "rhjackshow02" : "rhjackshow03");
        await using var socket = await DualAsync(host, player, json);

        // The meter right BEFORE the table: the client shows a meter at once only until its first table (RHViewController.ts:
        // 886-891), 5 s late after it.
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal("""[5,{"cmd":1950,"gid":507}]""", (await socket.ReceiveAsync()).ToJsonString());
        Assert.Equal("""[5,{"cmd":207,"ba":50000000,"gid":507}]""", (await socket.ReceiveAsync()).ToJsonString());
        Assert.Equal(202, (await socket.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        var round = await RongHoNextRoundAsync(host, socket);
        Assert.Equal("""{"cmd":207,"ba":50000000,"gid":507}""", (await ReceiveUntilAsync(socket, JackpotFrames.Meter)).ToJsonString());

        // A pop of this round as the core writes it (the cards' laying aside: this test reads the narration and the page).
        await RongHoPoppedForTheTestAsync(host, round, gate: 2, amount: 51_000_000, results: "{3,3,3,3,3}", (911, "Thu Trang", 3_000, 38_250_000), (912, "Hoang Nam", 1_000, 12_750_000));
        await ReceiveUntilAsync(socket, RongHoWire.PayMoney);
        Assert.Equal(
            """{"cmd":206,"ba":50000000,"wns":[{"uid":"911","mX":38250000},{"uid":"912","mX":12750000}],"gid":507}""",
            (await ReceiveUntilAsync(socket, JackpotFrames.Pop)).ToJsonString());

        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 4, ["skip"] = 0 }));
        var history = await ReceiveUntilAsync(socket, 1963);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var item = history["items"]!.AsArray().Single()!;
        Assert.Equal(51_000_000, item["jackpotAmount"]!.GetValue<long>());
        Assert.Equal("[3,3,3,3,3]", item["results"]!.ToJsonString());
        Assert.Equal(2, item["blacks"]!.GetValue<long>());
        Assert.Equal(
            """[{"displayName":"Thu Trang","jackpotWin":38250000,"betAmount":3000},{"displayName":"Hoang Nam","jackpotWin":12750000,"betAmount":1000}]""",
            item["winners"]!.ToJsonString());
        Assert.InRange(DateTimeOffset.FromUnixTimeMilliseconds(item["timestamp"]!.GetValue<long>()), DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(10));
    }

    /// <summary>
    /// Version 2 end to end (docs/THIET-KE-HU.md §6, §10): a real player bets the side an operator then asks a pop of, nobody else
    /// on it — its share is the whole pool. The PAY_MONEY gold already holds it (the house paid it before the settlement; the
    /// client adds nothing for a pop, HOP-DONG-BAU-CUA §10), and the pop lists the player by its uid with it, so its client shows
    /// its own pop.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_real_player_on_the_popped_side_has_its_share_in_the_payments_gold_and_its_own_line_in_the_pop(bool json)
    {
        await using var host = await RongHoHostAsync(crowd: RongHoJackpotOn);
        var shown = json ? "rhjackshow05" : "rhjackshow06";
        var player = await host.SignUpAsync(json ? "rhjackpot05" : "rhjackpot06", shown);
        await using var socket = await DualAsync(host, player, json);
        await RongHoJoinAsync(socket);

        var round = await RongHoNextRoundAsync(host, socket);
        await socket.SendAsync(RongHoBet(Gate.Tiger, 10_000));
        await ReceiveUntilAsync(socket, RongHoWire.SelfBet);
        var asked = await new RongHoJackpotAsker(host.Db.App).AskAsync(RongHoGame.GameId, (int)Gate.Tiger, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        Assert.Equal((long)Gate.Tiger, (await ReceiveUntilAsync(socket, RongHoWire.FinishGame))["gr"]!.GetValue<long>());
        var paid = await ReceiveUntilAsync(socket, RongHoWire.PayMoney);
        var pop = await ReceiveUntilAsync(socket, JackpotFrames.Pop);

        var store = new JackpotStore(host.Db.App);
        var popped = (await store.ReadPoppedAsync(RongHoGame.GameId, round.Id, Ct))!;
        var share = Assert.Single(await store.ReadSharesAsync(popped.Id, int.MaxValue, Ct));
        Assert.Equal((player.PlayerId, true, 10_000L, popped.Amount!.Value), (share.PlayerId, share.Wallet, share.Stake, share.Won));
        var returned = 10_000L * Paytable.ReturnMultiple(Gate.Tiger, (await RongHoRoundAsync(host, round.Id)).Coup);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + returned + share.Won, gold);
        Assert.Equal($$"""[{"dn":"{{shown}}","m":{{gold}},"wm":{{returned}}}]""", paid["ps"]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","mX":{{share.Won}}}]""", pop["wns"]!.ToJsonString());
    }

    [Fact]
    public async Task With_its_switch_on_but_sign_up_not_explicitly_closed_the_rong_ho_jackpot_is_off_no_meter_and_an_empty_history()
    {
        await using var host = await RongHoHostAsync(crowd: new Dictionary<string, string> { ["Jackpot:Games:507:Enabled"] = "true" });
        Assert.False(host.Services.GetRequiredKeyedService<RongHoJackpot>(RongHoGame.GameId).On);
        var player = await host.SignUpAsync("rhjackpot04", "rhjackshow04");
        await using var socket = await DualAsync(host, player, json: true);
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1950 }));

        // Up to the next round's start nothing of the jackpot comes.
        for (var frames = 0; frames < 64; frames++)
        {
            var frame = await socket.ReceiveAsync();
            var cmd = frame.Count > 1 && frame[1] is JsonObject body ? body["cmd"]?.GetValue<long>() : null;
            Assert.False(cmd is JackpotFrames.Pop or JackpotFrames.Meter, frame.ToJsonString());
            if (cmd == RongHoWire.StartGame)
            {
                break;
            }
        }

        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 4, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":507}""", (await ReceiveUntilAsync(socket, 1963)).ToJsonString());
    }

    // A popped ask of `round` and its shares, as the core's close writes them: what the narrator and the history read.
    private static async Task RongHoPoppedForTheTestAsync(
        GameHostOverDatabase host, RongHoRoundRecord round, int gate, long amount, string results, params (long Id, string Name, long Stake, long Won)[] shares)
    {
        await using var command = host.Db.Admin.CreateCommand(
            $"""
            WITH pop AS (
                INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
                VALUES ({RongHoGame.GameId}, {round.Id}, {round.Gn}, {gate}, now(), 'the tests', 2, now(), {amount}, '{results}')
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
