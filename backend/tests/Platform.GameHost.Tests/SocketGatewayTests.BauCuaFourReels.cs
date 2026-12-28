using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Games.BauCua;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua.FourReels;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B Bầu Cua (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md) end to end: the real game host — its house room,
/// driver, narrator and bet writer —, a real database and ledger, real JSON frames as the Hitclub and Go88 clients send and read
/// them: a Hitclub portal's card socket (<c>/ws/card</c>, the <c>jwt</c> subprotocol, JSON text; its card slot 1), the room listed under
/// the client's gid 14 and reached as a house room of 2012 (<c>SocketDialects.SimmsJsonHouses</c>). Rounds run on a short schedule of
/// their own, paced by the database's clock.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// The family's gate of each generation-B eid, written out here apart from the code under test (docs/cong/go88/HOP-DONG-BAU-CUA.md §3):
    /// eid 0 Bầu = Gourd 1, 1 Cua = Crab 4, 2 Tôm = Shrimp 5, 3 Cá = Fish 3, 4 Gà = Rooster 2, 5 Nai = Deer 0.
    /// </summary>
    private static readonly int[] GateOfFourReelsEid = [1, 4, 5, 3, 2, 0];

    private static readonly Regex PopTime = new(@"^\d\d/\d\d/\d{4} \d\d:\d\d:\d\d$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The names each frame of a round may carry before its 1407 (§4–§7, §13), by cmd: a frame of another cmd, or a name not
    /// listed, is a leak — the dice and the cells have names of their own (<c>rt</c>, <c>jpMS</c>, <c>jpf</c>, <c>jpl</c>).
    /// </summary>
    private static readonly Dictionary<long, HashSet<string>> NamesBeforeTheFinish = new()
    {
        [BauCuaFourReelsWire.StartGame] = ["cmd"],
        [BauCuaFourReelsWire.OthersBet] = ["cmd", "ets", "eid", "v", "ps", "uid", "m", "b", "tTU"],
        [202] = ["cmd", "gS", "rmT", "ps", "uid", "dn", "m", "a", "b", "eid", "v", "tTU", "coins", "ets", "tr", "jSRs", "jpa", "cH", "tst", "mgs", "fu"],
        [200] = ["cmd", "t", "p", "uid", "dn", "m", "a"],
        [102] = ["cmd", "uid", "mgs", "dn"],
    };

    /// <summary>Quick rounds for game 2012 with four reels — held closed and settled long enough for a page to join in them.</summary>
    private static BauCuaOptions QuickFourReelsRounds => new(
        BauCuaFourReelsOptions.GameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            reveal: TimeSpan.FromSeconds(3),
            finish: TimeSpan.FromSeconds(2)),
        MinimumStake: 1_000,
        GateLimits.Default,
        Reels: ReelLayout.Four);

    [Fact]
    public async Task A_2012_round_takes_a_chip_and_a_rebet_by_the_generation_B_eid_and_pays_them_in_one_1407_with_its_four_cells()
    {
        await using var host = await FourReelsHostAsync();
        var player = await host.SignUpAsync("bcfour01", "bcfourshow01");
        var (room, shown) = await JoinFourReelsRoomAsync(host, player);
        await using var held = room;
        Assert.All(shown["tr"]!.AsArray(), result => Assert.Equal(3, result!.AsArray().Count));

        var round = await NextFourReelsRoundAsync(host, room);
        // eid 0 is Bầu: the family's Gourd.
        await room.SendAsync(FourReelsBet(eid: 0, amount: 10_000));
        Assert.Equal($$"""{"cmd":1400,"eid":0,"b":10000,"m":{{Grant - 10_000}},"teb":0}""", (await ReceiveUntilAsync(room, BauCuaFourReelsWire.SelfBet)).ToJsonString());

        // "Đặt lại": Bầu again and Nai (eid 5, the family's Deer) — ONE request, answered once.
        await room.SendAsync(FourReelsRebet((0, 10_000), (5, 5_000)));
        Assert.Equal(
            $$"""{"cmd":1409,"m":{{Grant - 25_000}},"ets":[{"eid":0,"b":10000,"teb":0},{"eid":5,"b":5000,"teb":0}]}""",
            (await ReceiveUntilAsync(room, BauCuaFourReelsWire.Rebet)).ToJsonString());
        Assert.Equal(
            "0:5000,1:20000",
            await host.Db.ScalarAsync<string>(
                $"SELECT string_agg(gate || ':' || total, ',' ORDER BY gate) FROM (SELECT gate, sum(amount) AS total FROM game.baucua_bet WHERE round_id = {round.Id} GROUP BY gate) AS s"));

        // The bets told: every gate's total by eid, and what the player holds IN ALL on each gate.
        JsonObject told;
        do
        {
            told = await ReceiveUntilAsync(room, BauCuaFourReelsWire.OthersBet);
        }
        while (told["ps"]!.AsArray().SingleOrDefault()?["b"]?.AsArray().Count != 2);

        Assert.Equal("""[{"eid":0,"v":20000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":5000}]""", told["ets"]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","m":{{Grant - 25_000}},"b":[{"eid":5,"v":5000},{"eid":0,"v":20000}]}]""", told["ps"]!.ToJsonString());
        Assert.Equal(1, told["tTU"]!.GetValue<long>());

        // The finish once settled, in one frame: the dice and the cells as eids, the gold the ledger holds after the settlement and
        // what the round gave back, each animal of the dice once, the jackpot off — 0 and nobody.
        var finished = await ReceiveUntilAsync(room, BauCuaFourReelsWire.FinishGame);
        var settled = (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaFourReelsOptions.GameId).ReadRoundAsync(round.Id, Ct))!;
        var returned = (20_000L * Paytable.ReturnMultiple(Animal.Gourd, settled.Dice)) + (5_000L * Paytable.ReturnMultiple(Animal.Deer, settled.Dice));
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 25_000 + returned, gold);
        var cells = settled.Reels!.Value.Animals;
        Assert.Equal(4, cells.Count);
        Assert.False(cells.All(cell => cell == cells[0]), "a round nobody popped shows four cells alike");
        Assert.Equal(
            $$"""{"cmd":1407,"rt":{{Eids(settled.Dice.First, settled.Dice.Second, settled.Dice.Third)}},"ps":[{"uid":"{{player.PlayerId}}","m":{{gold}},"wm":{{returned}}}],"ew":{{Winning(settled.Dice)}},"jpl":[{"jpMS":{{Eids([.. cells])}},"jpf":false,"jpa":0,"jpi":0,"jpl":[]}]}""",
            finished.ToJsonString());
    }

    /// <summary>The face beside a name in the room is the one its player picked in the profile popup, else its id's: its own row, a player here, a bettor.</summary>
    [Fact]
    public async Task A_2012_room_lists_each_player_with_the_face_it_picked()
    {
        await using var host = await FourReelsHostAsync();
        var picked = await host.SignUpAsync("bcfour31", "bcfourshow31");
        var other = await host.SignUpAsync("bcfour32", "bcfourshow32");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(picked.PlayerId, 37, Ct));
        var (first, own) = await JoinFourReelsRoomAsync(host, picked);
        await using var firstSocket = first;
        Assert.Equal("Avatar36", FaceOf(own, picked));

        // Here without a bet: listed as a player of the room. Then with one: as the round's bettor, read with it from the database.
        var (second, before) = await JoinFourReelsRoomAsync(host, other);
        await using (second)
        {
            Assert.Equal(("Avatar36", Avatars.NameFor(other.PlayerId)), (FaceOf(before, picked), FaceOf(before, other)));
        }

        await NextFourReelsRoundAsync(host, first);
        await first.SendAsync(FourReelsBet(eid: 0, amount: 10_000));
        JsonObject told;
        do
        {
            told = await ReceiveUntilAsync(first, BauCuaFourReelsWire.OthersBet);
        }
        while (told["ps"]!.AsArray().Count == 0);

        var (third, betting) = await JoinFourReelsRoomAsync(host, other);
        await using var thirdSocket = third;
        Assert.Equal("Avatar36", FaceOf(betting, picked));

        static string Uid(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);
        static string FaceOf(JsonObject room, SignedIn player) => (string)room["ps"]!.AsArray().Single(row => (string)row!["uid"]! == Uid(player))!["a"]!;
    }

    [Fact]
    public async Task Nothing_told_before_a_rounds_1407_carries_its_dice_or_cells_and_a_room_in_its_lock_shows_the_round_befores()
    {
        await using var host = await FourReelsHostAsync();
        var bettor = await host.SignUpAsync("bcfour02", "bcfourshow02");
        var watcher = await host.SignUpAsync("bcfour03", "bcfourshow03");
        var (watching, _) = await JoinFourReelsRoomAsync(host, watcher);
        var (betting, _) = await JoinFourReelsRoomAsync(host, bettor);
        await using var watchingSocket = watching;
        await using var bettingSocket = betting;

        // A round finished first: a room in the lock of the next one shows its cells and its dice last.
        var before = await ReceiveUntilAsync(watching, BauCuaFourReelsWire.FinishGame);
        var beforeCells = before["jpl"]![0]!["jpMS"]!.ToJsonString();
        var beforeDice = before["rt"]!.ToJsonString();

        // The next round: a bet, a page joining while it takes bets, another while it is locked.
        var round = await NextFourReelsRoundAsync(host, betting);
        await betting.SendAsync(FourReelsBet(eid: 3, amount: 7_000));
        await ReceiveUntilAsync(betting, BauCuaFourReelsWire.SelfBet);
        var (early, earlyRoom) = await JoinFourReelsRoomAsync(host, await host.SignUpAsync("bcfour04", "bcfourshow04"));
        await using (early)
        {
            Assert.Equal(4, earlyRoom["gS"]!.GetValue<long>());
            Assert.Null(earlyRoom["jSRs"]);
        }

        var view = host.Services.GetRequiredKeyedService<BauCuaRoundView>(BauCuaFourReelsOptions.GameId);
        while (view.Current is not { Status: BauCuaRoundStatus.Closed } locked || locked.Id != round.Id)
        {
            Assert.True(view.Current?.Id == round.Id, "the round ended before it was seen locked");
            await Task.Delay(20, Ct);
        }

        var (late, lateRoom) = await JoinFourReelsRoomAsync(host, await host.SignUpAsync("bcfour05", "bcfourshow05"));
        await using (late)
        {
            Assert.Equal(1, lateRoom["gS"]!.GetValue<long>());
            Assert.Equal(beforeCells, lateRoom["jSRs"]!.ToJsonString());
            Assert.Equal(beforeDice, lateRoom["tr"]!.AsArray()[^1]!.ToJsonString());
        }

        // Every frame the watching page was told from the round's 1404 to its 1407, by name: none of the round's dice or cells.
        var frames = 0;
        var seen = new HashSet<long>();
        var startSeen = false;
        while (true)
        {
            var frame = await watching.ReceiveAsync();
            if (frame.Count < 2 || frame[0]!.GetValue<long>() != 5 || frame[1] is not JsonObject body)
            {
                Assert.Fail($"a frame no room frame: {frame.ToJsonString()}");
                return;
            }

            var cmd = body["cmd"]!.GetValue<long>();
            if (cmd == BauCuaFourReelsWire.StartGame)
            {
                startSeen = true;
            }

            if (!startSeen)
            {
                continue;
            }

            if (cmd == BauCuaFourReelsWire.FinishGame)
            {
                break;
            }

            frames++;
            seen.Add(cmd);
            Assert.True(NamesBeforeTheFinish.TryGetValue(cmd, out var allowed), $"cmd {cmd} before the finish: {body.ToJsonString()}");
            Assert.Empty(NamesIn(body).Except(allowed));
            if (cmd == 202)
            {
                Assert.True(body["jSRs"] is null || body["gS"]!.GetValue<long>() == 1, "jSRs while the round takes bets");
            }
        }

        Assert.Contains(BauCuaFourReelsWire.StartGame, seen);
        Assert.Contains(BauCuaFourReelsWire.OthersBet, seen);
        Assert.True(frames >= 2, $"{frames} frames read before the finish");
    }

    [Fact]
    public async Task A_rebet_the_player_cannot_pay_whole_is_refused_whole_and_moves_nothing()
    {
        await using var host = await FourReelsHostAsync();
        var player = await host.SignUpAsync("bcfour06", "bcfourshow06");
        var (room, _) = await JoinFourReelsRoomAsync(host, player);
        await using var held = room;
        await NextFourReelsRoundAsync(host, room);

        // Each gate alone the player could pay; together it cannot.
        await room.SendAsync(FourReelsRebet((0, 6_000_000), (1, 6_000_000)));
        Assert.Equal("Số dư không đủ.", (await ReceiveUntilAsync(room, 1))["mgs"]!.GetValue<string>());
        await room.SendAsync(FourReelsRebet((0, 1_000), (0, 1_000)));
        Assert.Equal("Cược không hợp lệ", (await ReceiveUntilAsync(room, 1))["mgs"]!.GetValue<string>());
        await room.SendAsync(FourReelsBet(eid: 6, amount: 1_000));
        Assert.Equal("Cược không hợp lệ", (await ReceiveUntilAsync(room, 1))["mgs"]!.GetValue<string>());

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_bet"));
    }

    [Fact]
    public async Task A_2012_room_closed_from_its_switch_finishes_its_round_then_sends_the_page_to_the_lobby_and_a_join_is_refused_with_why()
    {
        await using var host = await FourReelsHostAsync();
        var player = await host.SignUpAsync("bcfour07", "bcfourshow07");
        var (room, _) = await JoinFourReelsRoomAsync(host, player);
        await using var held = room;
        await NextFourReelsRoundAsync(host, room);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaFourReelsOptions.GameId, open: false, "the tests", "closed for the tests", Ct));
        await ReceiveUntilAsync(room, BauCuaFourReelsWire.FinishGame);
        JsonArray closing;
        do
        {
            closing = await room.ReceiveAsync();
        }
        while (closing[0]!.GetValue<long>() == 5);

        Assert.Equal("""[4,true,2,0,0,"Bầu Cua đang bảo trì, mời bạn quay lại sau."]""", closing.ToJsonString(Unescaped));

        // A page coming now is shown the room still, and told why it cannot join (§2).
        await using var refused = await FourReelsCardAsync(host, await host.SignUpAsync("bcfour09", "bcfourshow09"));
        Assert.Single((await FourReelsRoomsAsync(refused))["rs"]!.AsArray());
        await refused.SendAsync(Frame(3, "Simms", BauCuaFourReelsWire.RoomId, ""));
        Assert.Equal("""[3,false,0,0,"Bầu Cua đang bảo trì, mời bạn quay lại sau."]""", (await refused.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task An_admin_pop_of_2012_lays_the_gate_on_the_four_cells_pays_the_real_player_on_it_and_the_1407_and_1415_show_the_ledgers_share()
    {
        await using var host = await FourReelsHostAsync(new Dictionary<string, string>
        {
            ["Jackpot:Games:2012:Enabled"] = "true",
            ["Identity:RegistrationOpen"] = "false",
        });
        var player = await host.SignUpAsync("bcfour10", "bcfourshow10");
        var (room, _) = await JoinFourReelsRoomAsync(host, player);
        await using var held = room;

        var round = await NextFourReelsRoundAsync(host, room);
        // eid 1 is Cua: the family's Crab — the gate the operator asks.
        await room.SendAsync(FourReelsBet(eid: 1, amount: 10_000));
        await ReceiveUntilAsync(room, BauCuaFourReelsWire.SelfBet);
        var asked = await new BauCuaJackpotAsker(host.Db.App, [BauCuaFourReelsOptions.GameId], sharingGames: [BauCuaFourReelsOptions.GameId])
            .AskAsync(BauCuaFourReelsOptions.GameId, (int)Animal.Crab, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        var finished = await ReceiveUntilAsync(room, BauCuaFourReelsWire.FinishGame);
        var store = new JackpotStore(host.Db.App);
        var popped = (await store.ReadPoppedAsync(BauCuaFourReelsOptions.GameId, round.Id, Ct))!;
        var share = popped.Amount!.Value;
        var pool = (await store.ReadPoolAsync(BauCuaFourReelsOptions.GameId, Ct))!.Amount;
        var settled = (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaFourReelsOptions.GameId).ReadRoundAsync(round.Id, Ct))!;
        var returned = 10_000L * Paytable.ReturnMultiple(Animal.Crab, settled.Dice);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + returned + share, gold);
        Assert.Equal(
            $$"""{"jpMS":[1,1,1,1],"jpf":true,"jpa":{{pool}},"jpi":{{pool}},"jpl":[{"un":"{{player.PlayerId}}","jpr":{{share}}}]}""",
            finished["jpl"]![0]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","m":{{gold}},"wm":{{returned}}}]""", finished["ps"]!.ToJsonString());

        // The history: the pop by its round, its gate as an eid, its amount, its time, its share.
        await room.SendAsync(Frame(5, "Simms", BauCuaFourReelsWire.RoomId, new JsonObject { ["cmd"] = BauCuaFourReelsWire.JackpotHistory }));
        var pops = (await ReceiveUntilAsync(room, BauCuaFourReelsWire.JackpotHistory))["jpl"]!.AsArray();
        var pop = Assert.Single(pops)!;
        Assert.Matches(PopTime, pop["tfeg"]!.GetValue<string>());
        pop.AsObject().Remove("tfeg");
        Assert.Equal(
            $$"""{"id":"{{round.Gn.ToString(CultureInfo.InvariantCulture)}}","eid":1,"jpa":{{share}},"ps":[{"dn":"bcfourshow10","jpa":{{share}}}]}""",
            pop.ToJsonString());

        // A page joining now is shown the jackpot as the 1407 left it.
        var (joining, joined) = await JoinFourReelsRoomAsync(host, await host.SignUpAsync("bcfour11", "bcfourshow11"));
        await using (joining)
        {
            Assert.Equal(pool, joined["jpa"]!.GetValue<long>());
        }
    }

    /// <summary>
    /// A Hitclub portal's host — the generation-B wire, its card socket on slot 1 — of a fresh database with 2012's switch open and its
    /// quick rounds — the switch set before the host starts its rounds — and its clock moved ahead: the database paces the rounds.
    /// </summary>
    private async Task<GameHostOverDatabase> FourReelsHostAsync(IReadOnlyDictionary<string, string>? settings = null)
    {
        var host = await HostAsync(
            settings: new Dictionary<string, string>(settings ?? new Dictionary<string, string>())
            {
                [Portal.ConfigurationKey] = "hitclub",
                [TableHostOptions.SlotKey] = "1",
            },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddKeyedSingleton(BauCuaFourReelsOptions.GameId, QuickFourReelsRounds);
            });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaFourReelsOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>
    /// A page in the room: its card socket logged in to "Simms", the room listed (300, one row), joined, its room (202) read.
    /// </summary>
    private static async Task<(TestSocket Socket, JsonObject Room)> JoinFourReelsRoomAsync(GameHostOverDatabase host, SignedIn player)
    {
        var socket = await FourReelsCardAsync(host, player);
        var row = Assert.Single((await FourReelsRoomsAsync(socket))["rs"]!.AsArray())!;
        Assert.Equal((14L, 2_120_120_000L), (row["gid"]!.GetValue<long>(), row["rid"]!.GetValue<long>()));
        await socket.SendAsync(Frame(3, "Simms", BauCuaFourReelsWire.RoomId, ""));
        Assert.Equal("""[3,true,0,2120120000,""]""", (await socket.ReceiveAsync()).ToJsonString());
        return (socket, await ReceiveUntilAsync(socket, 202));
    }

    /// <summary>
    /// The card socket as the generation-B client opens it — admitted by its <c>jwt</c> subprotocol, JSON text — logged in as the client
    /// logs in (<c>agentId</c>, <c>accessToken</c>): <c>[1,true]</c>, then the lobby's frames up to the balances (317) read.
    /// </summary>
    private static async Task<TestSocket> FourReelsCardAsync(GameHostOverDatabase host, SignedIn player)
    {
        var socket = new TestSocket(await ConnectJwtAsync(host, player.Tokens.WsToken), json: true);
        await socket.SendAsync(Frame(1, "Simms", "", "", new JsonObject { ["agentId"] = "1", ["accessToken"] = player.Tokens.Signature, ["reconnect"] = false }));
        Assert.Equal("[1,true]", (await socket.ReceiveAsync()).ToJsonString());
        await ReceiveUntilAsync(socket, 317);
        return socket;
    }

    /// <summary>300 as the generation-B client asks it for its Bầu Cua (BCVM:93-97, MGVM:46-51): <c>aid</c> the text "1", the client's gid 14.</summary>
    private static async Task<JsonObject> FourReelsRoomsAsync(TestSocket socket)
    {
        await socket.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 300, ["aid"] = "1", ["gid"] = 14 }));
        return await ReceiveUntilAsync(socket, 300);
    }

    /// <summary>The next round's 1404 on <paramref name="room"/> — nothing but its cmd —, then its betting begun: the round, as the host reads it.</summary>
    private static async Task<BauCuaRoundRecord> NextFourReelsRoundAsync(GameHostOverDatabase host, TestSocket room)
    {
        Assert.Equal("""{"cmd":1404}""", (await ReceiveUntilAsync(room, BauCuaFourReelsWire.StartGame)).ToJsonString());
        var view = host.Services.GetRequiredKeyedService<BauCuaRoundView>(BauCuaFourReelsOptions.GameId);
        var round = view.Current ?? throw new InvalidOperationException("The host shows no round.");
        while (view.DatabaseNow is not { } now || now < round.Times.Betting)
        {
            await Task.Delay(50, Ct);
        }

        return round;
    }

    private static JsonArray FourReelsBet(int eid, long amount) =>
        Frame(5, "Simms", BauCuaFourReelsWire.RoomId, new JsonObject { ["cmd"] = BauCuaFourReelsWire.SelfBet, ["eid"] = eid, ["v"] = amount });

    private static JsonArray FourReelsRebet(params (int Eid, long Amount)[] stakes)
    {
        var list = new JsonArray();
        foreach (var (eid, amount) in stakes)
        {
            list.Add(new JsonObject { ["eid"] = eid, ["v"] = amount });
        }

        return Frame(5, "Simms", BauCuaFourReelsWire.RoomId, new JsonObject { ["cmd"] = BauCuaFourReelsWire.Rebet, ["b"] = list });
    }

    /// <summary>Animals as the generation-B eids, through this test's own table.</summary>
    private static string Eids(params Animal[] animals) =>
        "[" + string.Join(',', animals.Select(animal => Array.IndexOf(GateOfFourReelsEid, (int)animal))) + "]";

    /// <summary><c>ew</c>: each animal of the dice once, in the dice's order, as eids.</summary>
    private static string Winning(Dice dice) =>
        "[" + string.Join(',', new[] { dice.First, dice.Second, dice.Third }.Distinct().Select(animal => $$"""{"eid":{{Array.IndexOf(GateOfFourReelsEid, (int)animal)}}}""")) + "]";

    /// <summary>Every name in <paramref name="node"/>, however deep.</summary>
    private static IEnumerable<string> NamesIn(JsonNode? node) => node switch
    {
        JsonObject body => body.SelectMany(entry => NamesIn(entry.Value).Prepend(entry.Key)),
        JsonArray list => list.SelectMany(NamesIn),
        _ => [],
    };
}
