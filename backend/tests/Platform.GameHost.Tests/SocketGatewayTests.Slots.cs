using Games.Slots;
using System.Text.Json.Nodes;
using Games.Slots.MiniPoker;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// The mini slots end to end (docs/HOP-DONG-MINI-SLOT.md): the real game host, a real database, real frames in both codecs,
/// every name as the client reads it. Sunwin's wire serves Mini Poker alone; Kim Cương AnyTwo plays on the generation-B wire
/// (SocketGatewayTests.GenerationBSlots). What a spin lays is set the way an operator sets it, so the frame can be read to the coin.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The lab's production: an operator's order applies only with public sign-up closed.</summary>
    private static readonly Dictionary<string, string> LeversOn = new() { ["Identity:RegistrationOpen"] = "false" };

    private const string Seeds = """{"J":500000,"aid":1,"b":100},{"J":5000000,"aid":1,"b":1000},{"J":50000000,"aid":1,"b":10000}""";

    private static readonly short[] Queens = [44, 45, 28, 22, 9];
    private static readonly short[] PopHand = [34, 38, 42, 46, 50];
    private static readonly short[] Nothing = [4, 13, 22, 31, 36];

    /// <summary>What <see cref="DrainAsync"/> leaves a player: less than Mini Poker's dearest spin.</summary>
    private const long Left = 5_000;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_subscription_is_answered_with_every_stakes_jackpot(bool json)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("slotsub01", "slotsubshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await mini.SendAsync(SlotSubscribe(MiniPokerMachine.Gid));
        Assert.Equal($$"""[5,{"cmd":1300,"gid":199,"Js":[{{Seeds}}]}]""", (await mini.ReceiveAsync()).ToJsonString());
    }

    /// <summary>
    /// Sent in a row, two windows' subscriptions must not fold into one: they name different games. On the generation-B wire, which
    /// serves two mini slots.
    /// </summary>
    [Fact]
    public async Task Two_windows_subscribing_at_once_are_each_answered()
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync("slotsub02", "slotsubshow2");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":199}]""");
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":202}]""");

        Assert.Equal(199, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["gid"]!.GetValue<long>());
        Assert.Equal(202, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["gid"]!.GetValue<long>());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Mini_poker_tells_a_spin_as_its_client_reads_it_after_its_commit(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenSlotsAsync(host);
        var player = await host.SignUpAsync("slotspin1", "slotspinshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, MiniPokerMachine.Gid, Queens);
        await mini.SendAsync(SlotSpin(MiniPokerMachine.Gid, 100, 0));
        Assert.Equal("""[5,{"cmd":1302,"gid":199,"aid":1,"mX":250,"sbs":[44,45,28,22,9],"iJ":0}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(Grant + 150, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_pop_says_so_where_mini_poker_reads_it(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenSlotsAsync(host);
        var player = await host.SignUpAsync("slotpop01", "slotpopshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, MiniPokerMachine.Gid, PopHand);
        await mini.SendAsync(SlotSpin(MiniPokerMachine.Gid, 100, 0));
        var poker = (await mini.ReceiveAsync())[1]!;
        Assert.Equal(1, poker["iJ"]!.GetValue<long>());
        Assert.Equal(500_001, poker["mX"]!.GetValue<long>());
    }

    [Fact]
    public async Task Each_refused_spin_is_answered_with_its_gid_and_its_reason_and_moves_nothing()
    {
        await using var host = await HostAsync();
        await OpenSlotsAsync(host);
        var player = await host.SignUpAsync("slotref01", "slotrefshow1");
        await using var mini = await MiniGameAsync(host, player, json: false);

        Assert.Equal(
            """[5,{"cmd":1302,"gid":199,"mgs":"Bet không hợp lệ!"}]""",
            System.Text.Json.JsonSerializer.Serialize(await SpinAnswerAsync(mini, SlotSpin(MiniPokerMachine.Gid, 150, 0)), Unescaped));
        Assert.Equal("Bet không hợp lệ!", await SlotRefusalAsync(mini, SlotSpin(MiniPokerMachine.Gid, 100, 1)));

        var bare = new JsonObject { ["cmd"] = 1302, ["gid"] = (long)MiniPokerMachine.Gid, ["b"] = 100, ["ls"] = new JsonArray(0) };
        Assert.Equal("Bet không hợp lệ!", await SlotRefusalAsync(mini, Frame(6, "MiniGame", "slotMachinePlugin", bare)));

        // A spin of 10,000; drain the player down to less.
        await DrainAsync(host, player.PlayerId);
        Assert.Equal("Số dư không đủ.", await SlotRefusalAsync(mini, SlotSpin(MiniPokerMachine.Gid, 10_000, 0)));

        await new GameSwitchStore(host.Db.App).SetAsync(MiniPokerMachine.Gid, open: false, "the tests", null, Ct);
        Assert.Equal("Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.", await SlotRefusalAsync(mini, SlotSpin(MiniPokerMachine.Gid, 100, 0)));

        Assert.Equal(Left, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    [Fact]
    public async Task A_closed_game_answers_its_subscription_and_the_lobby_is_told_nothing_of_it()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("slotcls01", "slotclsshow1");
        await using var mini = await MiniGameAsync(host, player, json: false);

        // Closed by its migration: the lobby's 10001 gets no frame; what comes next is the answer to what is asked next.
        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));
        await mini.SendAsync(SlotSubscribe(MiniPokerMachine.Gid));
        var answer = await mini.ReceiveAsync();
        Assert.Equal(1300, answer[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(199, answer[1]!["gid"]!.GetValue<long>());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task The_lobby_is_told_the_open_games_jackpots_each_row_naming_its_game(bool json)
    {
        await using var host = await HostAsync();
        await new GameSwitchStore(host.Db.App).SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct);
        var player = await host.SignUpAsync("slotlob01", "slotlobshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));

        Assert.Equal(
            """[5,{"cmd":10000,"Js":[{"J":500000,"aid":1,"b":100,"gid":199},{"J":5000000,"aid":1,"b":1000,"gid":199},{"J":50000000,"aid":1,"b":10000,"gid":199}]}]""",
            (await mini.ReceiveAsync()).ToJsonString());
    }

    /// <summary>
    /// Kim Cương AnyTwo (2202) is a canonical id with no gid in Sunwin's client (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4, step 1).
    /// Opened beside Mini Poker, with its three jackpots there to be read, Sunwin's lobby is told Mini Poker's and never 2202's.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task The_lobby_is_never_told_the_jackpots_of_a_game_its_wire_does_not_serve_even_open(bool json)
    {
        await using var host = await HostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        await switches.SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct);
        await switches.SetAsync(SlotMachines.KimCuongAnyTwoGid, open: true, "the tests", null, Ct);
        Assert.Equal(
            "100,1000,10000",
            await host.Db.ScalarAsync<string>("SELECT string_agg(stake::text, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = 2202"));
        Assert.True(await host.Db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 2202"));
        var player = await host.SignUpAsync("slotany01", "slotanyshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));

        Assert.Equal(
            """[5,{"cmd":10000,"Js":[{"J":500000,"aid":1,"b":100,"gid":199},{"J":5000000,"aid":1,"b":1000,"gid":199},{"J":50000000,"aid":1,"b":10000,"gid":199}]}]""",
            (await mini.ReceiveAsync()).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_jackpot_that_moves_is_pushed_to_the_zones_following_its_game_and_only_those(bool json)
    {
        await using var host = await HostAsync();
        await OpenSlotsAsync(host);
        var watcher = await host.SignUpAsync("slotwat01", "slotwatshow1");
        var spinner = await host.SignUpAsync("slotwat02", "slotwatshow2");
        await using var watching = await MiniGameAsync(host, watcher, json);
        await using var spinning = await MiniGameAsync(host, spinner, json);
        await watching.SendAsync(SlotSubscribe(MiniPokerMachine.Gid));
        await watching.ReceiveAsync();

        // A spin of its game by another zone: 1% of 1,000 on top of the seed.
        await spinning.SendAsync(SlotSpin(MiniPokerMachine.Gid, 1_000, 0));
        await spinning.ReceiveAsync();

        var pushed = await watching.ReceiveAsync();
        Assert.Equal(
            """[5,{"cmd":1304,"gid":199,"Js":[{"J":500000,"aid":1,"b":100},{"J":5000010,"aid":1,"b":1000},{"J":50000000,"aid":1,"b":10000}]}]""",
            pushed.ToJsonString());
    }

    [Fact]
    public async Task A_minigame_zone_not_logged_in_is_answered_busy_and_spins_over_the_budget_too_fast_never_dropped()
    {
        await using var host = await HostAsync();
        await OpenSlotsAsync(host);
        var player = await host.SignUpAsync("slotbud01", "slotbudshow1");

        await using var unlogged = await host.ConnectAsync("minigame", player.Tokens.WsToken, json: false);
        await unlogged.SendAsync(SlotSpin(MiniPokerMachine.Gid, 100, 0));
        Assert.Equal("""[5,{"cmd":1302,"gid":199,"mgs":"Hệ thống đang bận, vui lòng thử lại."}]""", System.Text.Json.JsonSerializer.Serialize(await unlogged.ReceiveAsync(), Unescaped));

        await using var mini = await MiniGameAsync(host, player, json: false);
        var sent = SlotCommands.Spins.Burst + 3;
        for (var i = 0; i < sent; i++)
        {
            await mini.SendAsync(SlotSpin(MiniPokerMachine.Gid, 100, 0));
        }

        var tooFast = 0;
        for (var i = 0; i < sent; i++)
        {
            var answer = (await mini.ReceiveAsync())[1]!;
            Assert.Equal(1302, answer["cmd"]!.GetValue<long>());
            if (answer["mgs"]?.GetValue<string>() == "Thao tác quá nhanh, vui lòng thử lại.")
            {
                tooFast++;
            }
        }

        Assert.True(tooFast >= 1, "Every spin over the budget is answered, and at least one was over it.");
        Assert.Equal(sent - tooFast, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    private static JsonArray SlotSubscribe(short game) =>
        Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = 1300, ["gid"] = (long)game });

    private static JsonArray SlotSpin(short game, long stake, params int[] lines)
    {
        var ls = new JsonArray();
        foreach (var line in lines)
        {
            ls.Add(line);
        }

        // Mini Poker's ls:[0], as MiniPokerGameView.ts:243 sends it.
        return Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = 1302, ["b"] = stake, ["aid"] = 1, ["ls"] = ls, ["gid"] = (long)game });
    }

    private static async Task<JsonArray> SpinAnswerAsync(TestSocket mini, JsonArray spin)
    {
        // A player's own budget: this test is not about it.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(spin);
        return await mini.ReceiveAsync();
    }

    private static async Task<string> SlotRefusalAsync(TestSocket mini, JsonArray spin)
    {
        var answer = await SpinAnswerAsync(mini, spin);
        Assert.Equal(1302, answer[1]!["cmd"]!.GetValue<long>());
        return answer[1]!["mgs"]!.GetValue<string>();
    }

    /// <summary>Leaves the player <see cref="Left"/> on its main account, the rest gone to the house.</summary>
    private static async Task DrainAsync(GameHostOverDatabase host, long playerId)
    {
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, Ct);
        var house = await host.Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From($"test:drain:{playerId}"), TransactionKind.Transfer, [new Posting(main, Left - Grant), new Posting(house, Grant - Left)]),
            Ct);
    }

    private static async Task OpenSlotsAsync(GameHostOverDatabase host)
    {
        var switches = new GameSwitchStore(host.Db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid })
        {
            Assert.NotNull(await switches.SetAsync(game, open: true, "the tests", "open for the tests", Ct));
        }
    }

    private static async Task SlotOrderAsync(GameHostOverDatabase host, long playerId, short game, short[]? symbols)
    {
        await using var insert = host.Db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)symbols ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync(Ct);
    }
}
