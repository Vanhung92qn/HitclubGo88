using System.Text.Json.Nodes;
using Games.BauCua;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Classic end to end on its own socket, ws_bc (docs/HOP-DONG-BAU-CUA.md §9): the real game host — its house room,
/// driver, narrator and bet writer — a real database and ledger, real JSON frames as the classic client sends and reads them.
/// Rounds run on Lộc Thú's tests' short schedule, paced by the database's clock: the host's clock is moved ahead so its driver
/// never waits on it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// Lộc Thú's tests' short rounds, for game 12, held settled longer: the narrator tells a round's finish (1104) only once
    /// it sees the round settled before the next opens — else, by design, every socket here gets a room instead, which shows
    /// the result (BauCuaClassicNarrator.NewRoundAsync, StaleAll). Half a second, two polls of the view, was missed on a busy
    /// CI (15a9e48: the next round's 1104 read as the one bet in); production holds it 6.5 s (RoundSchedule.Default).
    /// A property: the partial files' static fields start in no set order.
    /// </summary>
    private static BauCuaOptions QuickClassicRounds => QuickRounds with
    {
        GameId = BauCuaClassicOptions.GameId,
        Schedule = new RoundSchedule(
            QuickRounds.Schedule.Start, QuickRounds.Schedule.Betting, QuickRounds.Schedule.Locked, QuickRounds.Schedule.Reveal, TimeSpan.FromSeconds(2)),
    };

    [Fact]
    public async Task A_classic_round_is_played_on_ws_bc_from_its_start_to_its_finish_and_shown_in_the_next_rooms_soi_cau()
    {
        await using var host = await BauCuaClassicHostAsync();
        var player = await host.SignUpAsync("bcclassic01", "bcshow01");
        await using var room = await ClassicRoomAsync(host, player);

        var round = await NextClassicRoundAsync(host, room);
        await room.SendAsync(ClassicBet(gate: 0, amount: 10_000));
        Assert.Equal(
            $$"""{"cmd":1101,"eid":0,"b":10000,"m":{{Grant - 10_000}},"teb":0}""",
            (await ReceiveUntilAsync(room, BauCuaClassicWire.SelfBet)).ToJsonString());

        // The bets told within half a second: every gate's total, and what the bettor holds IN ALL on each gate it bet.
        var told = await ReceiveUntilAsync(room, BauCuaClassicWire.OthersBet);
        Assert.Equal("""[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}]""", told["ets"]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","dn":"bcshow01","m":{{Grant - 10_000}},"b":[{"eid":0,"v":10000}]}]""", told["ps"]!.ToJsonString());

        // A second chip on the same gate: told as the total the player holds there, never as the chip — the client flies the difference.
        await room.SendAsync(ClassicBet(gate: 0, amount: 5_000));
        await ReceiveUntilAsync(room, BauCuaClassicWire.SelfBet);
        var again = await ReceiveUntilAsync(room, BauCuaClassicWire.OthersBet);
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","dn":"bcshow01","m":{{Grant - 15_000}},"b":[{"eid":0,"v":15000}]}]""", again["ps"]!.ToJsonString());

        // The finish once settled, in one frame: the dice — the third again as d4 —, the gold the ledger holds after the
        // settlement and what the round gave back, the gates that won with the uid of the player who held each.
        var finished = await ReceiveUntilAsync(room, BauCuaClassicWire.FinishGame);
        var dice = await ClassicDiceOfAsync(host, round.Id);
        var returned = 15_000L * Paytable.ReturnMultiple(Animal.Deer, dice);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 15_000 + returned, gold);
        var winning = Gates.Winning(dice).Select(gate => gate == 0 ? $$"""{"eid":0,"wns":["{{player.PlayerId}}"]}""" : $$"""{"eid":{{gate}},"wns":[]}""");
        var faces = $$"""{"d1":{{(int)dice.First}},"d2":{{(int)dice.Second}},"d3":{{(int)dice.Third}}""";
        Assert.Equal(
            $$"""{"cmd":1104,"rt":{{faces}},"d4":{{(int)dice.Third}}},"ps":[{"dn":"bcshow01","m":{{gold}},"wm":{{returned}}}],"ew":[{{string.Join(',', winning)}}]}""",
            finished.ToJsonString());

        // Another page joining now: its soi cầu is the results told so far, the round's last.
        var other = await host.SignUpAsync("bcclassic02", "bcshow02");
        var (joining, shown) = await JoinClassicRoomAsync(host, other);
        await using (joining)
        {
            Assert.Equal(faces + "}", shown["htr"]!.AsArray()[^1]!.ToJsonString());
        }
    }

    [Fact]
    public async Task Each_refused_classic_bet_is_answered_with_its_reason_and_moves_nothing()
    {
        await using var host = await BauCuaClassicHostAsync();
        var player = await host.SignUpAsync("bcclassic03", "bcshow03");
        await using var room = await ClassicRoomAsync(host, player);
        await NextClassicRoundAsync(host, room);

        Assert.Equal("Số dư không đủ.", await ClassicRefusalAsync(room, ClassicBet(gate: 1, amount: Grant + 1)));
        Assert.Equal("Mức cược tối thiểu là 1.000.", await ClassicRefusalAsync(room, ClassicBet(gate: 1, amount: 999)));
        Assert.Equal("Mức cược tối đa mỗi cửa là 100.000.000.", await ClassicRefusalAsync(room, ClassicBet(gate: 1, amount: 100_000_001)));
        Assert.Equal("Cược không hợp lệ", await ClassicRefusalAsync(room, ClassicBet(gate: 6, amount: 1_000)));
        // "Đặt lại" and "x2" send v 0 for the gates they leave as they are.
        Assert.Equal("Cược không hợp lệ", await ClassicRefusalAsync(room, ClassicBet(gate: 1, amount: 0)));

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_bet"));
    }

    [Fact]
    public async Task A_player_in_the_classic_room_is_shown_anothers_chips_payment_and_chat_line_and_none_of_its_own_money_moves()
    {
        await using var host = await BauCuaClassicHostAsync();
        var bettor = await host.SignUpAsync("bcclassic04", "bcshow04");
        var watcher = await host.SignUpAsync("bcclassic05", "bcshow05");
        await using var betting = await ClassicRoomAsync(host, bettor);
        await using var watching = await ClassicRoomAsync(host, watcher);

        await NextClassicRoundAsync(host, betting);
        await ReceiveUntilAsync(watching, BauCuaClassicWire.StartGame);
        await betting.SendAsync(ClassicBet(gate: 3, amount: 25_000));
        await ReceiveUntilAsync(betting, BauCuaClassicWire.SelfBet);

        var told = await ReceiveUntilAsync(watching, BauCuaClassicWire.OthersBet);
        Assert.Contains($$"""{"uid":"{{bettor.PlayerId}}","dn":"bcshow04","m":{{Grant - 25_000}},"b":[{"eid":3,"v":25000}]}""", told["ps"]!.ToJsonString(), StringComparison.Ordinal);

        // A chat line, told to everybody in the room — its writer too — under its writer's uid.
        await betting.SendAsync(Frame(5, "Simms", BauCuaClassicWire.RoomId, new JsonObject { ["cmd"] = 102, ["mgs"] = "e_cuoi" }));
        foreach (var socket in new[] { betting, watching })
        {
            var line = await ReceiveUntilAsync(socket, 102);
            Assert.Equal((bettor.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), "e_cuoi"), (line["uid"]!.GetValue<string>(), line["mgs"]!.GetValue<string>()));
        }

        var finished = await ReceiveUntilAsync(watching, BauCuaClassicWire.FinishGame);
        Assert.Contains("bcshow04", finished["ps"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("bcshow05", finished["ps"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, watcher.PlayerId, Ct));
    }

    [Fact]
    public async Task A_classic_room_closed_from_its_switch_tells_its_seated_player_the_game_is_closing_after_the_round()
    {
        await using var host = await BauCuaClassicHostAsync();
        var player = await host.SignUpAsync("bcclassic06", "bcshow06");
        await using var room = await ClassicRoomAsync(host, player);

        await NextClassicRoundAsync(host, room);

        // The operator closes the game while the round is in play: the round still settles (the switch stops only NEW
        // rounds), then — at the idle phase, with the result already shown — the seated socket is told the game is closing,
        // and the classic client puts the notice up and leaves for the lobby (BauCuaClassicFrames.Closing, MESSAGE_INGAME t 3).
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaClassicOptions.GameId, open: false, "the tests", "closed for the tests", Ct));

        await ReceiveUntilAsync(room, BauCuaClassicWire.FinishGame);
        var closing = await ReceiveUntilAsync(room, BauCuaClassicWire.MessageInGame);
        Assert.Equal(3, closing["t"]!.GetValue<int>());
        Assert.Equal(BauCuaClassicGame.NotServed, closing["message"]!.GetValue<string>());
    }

    /// <summary>
    /// A host of a fresh database with the classic game's switch open and its quick rounds — the switch set before the host
    /// starts its rounds, so its driver opens the first at once — and its clock moved ahead: the database paces the rounds.
    /// </summary>
    private async Task<GameHostOverDatabase> BauCuaClassicHostAsync()
    {
        var host = await HostAsync(services: services => services.AddKeyedSingleton(BauCuaClassicOptions.GameId, QuickClassicRounds));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaClassicOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>A classic page in the room: its socket on ws_bc logged in to "Simms", its quick play and join answered, its room read.</summary>
    private static async Task<TestSocket> ClassicRoomAsync(GameHostOverDatabase host, SignedIn player) => (await JoinClassicRoomAsync(host, player)).Socket;

    /// <summary>As <see cref="ClassicRoomAsync"/>, with the body of the room (202) the join was given.</summary>
    private static async Task<(TestSocket Socket, JsonObject Room)> JoinClassicRoomAsync(GameHostOverDatabase host, SignedIn player)
    {
        var socket = await host.ConnectAsync(BauCuaClassicServiceCollectionExtensions.Endpoint, player.Tokens.WsToken, json: true);
        await socket.LogInAndDrainAsync(player.Tokens.Signature);
        await socket.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 307, ["gid"] = 12, ["aid"] = 1 }));
        Assert.Equal("""[5,{"cmd":307,"ri":{"rid":2100120000,"sid":1012,"gid":12,"b":1000,"Mu":8}}]""", (await socket.ReceiveAsync()).ToJsonString());
        await socket.SendAsync(Frame(3, "Simms", BauCuaClassicWire.RoomId, ""));
        Assert.Equal("""[3,true,0,2100120000,""]""", (await socket.ReceiveAsync()).ToJsonString());
        return (socket, await ReceiveUntilAsync(socket, 202));
    }

    /// <summary>The next round's START_GAME on <paramref name="room"/>, then its betting begun: the round, as the host reads it.</summary>
    private static async Task<BauCuaRoundRecord> NextClassicRoundAsync(GameHostOverDatabase host, TestSocket room)
    {
        await ReceiveUntilAsync(room, BauCuaClassicWire.StartGame);
        var view = host.Services.GetRequiredKeyedService<BauCuaRoundView>(BauCuaClassicOptions.GameId);
        var round = view.Current ?? throw new InvalidOperationException("The host shows no round.");
        while (view.DatabaseNow is not { } now || now < round.Times.Betting)
        {
            await Task.Delay(50, Ct);
        }

        return round;
    }

    /// <summary>The words of the ERROR_MESSAGE <paramref name="bet"/> is answered with.</summary>
    private static async Task<string> ClassicRefusalAsync(TestSocket room, JsonArray bet)
    {
        await room.SendAsync(bet);
        return (await ReceiveUntilAsync(room, 1))["mgs"]!.GetValue<string>();
    }

    private static async Task<Dice> ClassicDiceOfAsync(GameHostOverDatabase host, long roundId) =>
        (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaClassicOptions.GameId).ReadRoundAsync(roundId, Ct))!.Dice;

    private static JsonArray ClassicBet(int gate, long amount) =>
        Frame(5, "Simms", BauCuaClassicWire.RoomId, new JsonObject { ["cmd"] = BauCuaClassicWire.SelfBet, ["eid"] = gate, ["v"] = amount });
}
