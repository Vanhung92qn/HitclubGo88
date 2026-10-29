using System.Text.Json.Nodes;
using Games.RongHo;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.RongHo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RongHo;
using Platform.Protocol.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ end to end on the Dual gateway (docs/HOP-DONG-RONG-HO.md): the real game host — its gateway, driver, narrator and bet
/// writer — a real database and ledger, real frames, in both codecs. Rounds run on a short schedule of their own, paced by
/// the database's clock: the host's clock is moved ahead so its driver never waits on it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly RongHoOptions QuickRongHoRounds = new(
        RongHoGame.GameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            reveal: TimeSpan.FromMilliseconds(1_500),
            finish: TimeSpan.FromMilliseconds(500)),
        MinimumStake: 1_000,
        GateLimits.Default);

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_rong_ho_round_is_played_from_its_start_to_its_payment(bool json)
    {
        await using var host = await RongHoHostAsync();
        var player = await host.SignUpAsync("rongho001", "ronghoshow1");
        await using var socket = await DualAsync(host, player, json);
        await RongHoJoinAsync(socket);

        var round = await RongHoNextRoundAsync(host, socket);
        await socket.SendAsync(RongHoBet(Gate.Dragon, 10_000));
        var taken = await ReceiveUntilAsync(socket, RongHoWire.SelfBet);
        Assert.Equal($$"""{"cmd":900,"eid":1,"b":10000,"m":{{Grant - 10_000}},"teb":0,"gid":507}""", taken.ToJsonString());

        // The bets told within a second: all seven totals by eid, and the seated bettor's chip.
        var told = await ReceiveUntilAsync(socket, RongHoWire.OthersBet);
        Assert.Equal(
            """[{"eid":1,"v":10000},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":0},{"eid":7,"v":0}]""",
            told["ets"]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","dn":"ronghoshow1","m":{{Grant - 10_000}},"b":[{"eid":1,"v":10000}]}]""", told["ps"]!.ToJsonString());

        // The result at the reveal: the two cards the round was dealt, its code 1/2/3 and its gems.
        var dealt = await RongHoRoundAsync(host, round.Id);
        var finished = await ReceiveUntilAsync(socket, RongHoWire.FinishGame);
        var gems = dealt.Gems;
        Assert.Equal(
            $$"""{"cmd":907,"rs":{"dra":"{{dealt.Coup.DragonCard.Wire()}}","tig":"{{dealt.Coup.TigerCard.Wire()}}"},"gr":{{dealt.Coup.ResultCode}},"wS":0,"dice":{"d1":{{gems.First}},"d2":{{gems.Second}},"d3":{{gems.Third}},"d4":{{gems.Fourth}},"d5":{{gems.Fifth}}},"gid":507}""",
            finished.ToJsonString());

        // The payment once settled: the gold the ledger holds after it, what came back — the stake doubled, refunded on a tie.
        var returned = 10_000L * Paytable.ReturnMultiple(Gate.Dragon, dealt.Coup);
        var paid = await ReceiveUntilAsync(socket, RongHoWire.PayMoney);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + returned, gold);
        Assert.Equal($$"""[{"dn":"ronghoshow1","m":{{gold}},"wm":{{returned}}}]""", paid["ps"]!.ToJsonString());
        // Every gate the round paid — won, or refunded on a tie — and the player's chips flown back from its own when it paid.
        var gates = Gates.All.Where(gate => Paytable.ReturnMultiple(gate, dealt.Coup) > 0)
            .Select(gate => gate == Gate.Dragon ? $$"""{"eid":1,"wns":["{{player.PlayerId}}"]}""" : $$"""{"eid":{{(int)gate}},"wns":[]}""");
        Assert.Equal($"[{string.Join(',', gates)}]", paid["ew"]!.ToJsonString());
    }

    [Fact]
    public async Task A_rong_ho_table_while_waiting_lays_out_the_last_cards_and_every_result()
    {
        await using var host = await RongHoHostAsync();
        var player = await host.SignUpAsync("rongho002", "ronghoshow2");
        await using var socket = await DualAsync(host, player, json: true);
        await RongHoJoinAsync(socket);
        var round = await RongHoNextRoundAsync(host, socket);
        await ReceiveUntilAsync(socket, RongHoWire.FinishGame);
        await ReceiveUntilAsync(socket, RongHoWire.PayMoney);
        var dealt = await RongHoRoundAsync(host, round.Id);

        // A new socket joining between the payment and the next start: a waiting table, the last cards on it.
        await using var late = await DualAsync(host, player, json: true);
        var table = await RongHoJoinAsync(late);
        if (table["gS"]!.GetValue<long>() == 1)
        {
            Assert.Equal(dealt.Coup.DragonCard.Wire(), table["dra"]!.GetValue<string>());
            Assert.Equal(dealt.Coup.TigerCard.Wire(), table["tig"]!.GetValue<string>());
            Assert.Equal(dealt.Coup.ResultCode, table["gr"]!.AsArray()[^1]!.GetValue<long>());
            Assert.Equal(5, table["dice"]!.AsObject().Count);
        }
        else
        {
            // The next round taking bets already: 5, counted at once — on a 4 the client empties its list of players.
            Assert.Equal(5, table["gS"]!.GetValue<long>());
            Assert.True(table["rmT"]!.GetValue<long>() > 0);
        }

        Assert.All(table["gr"]!.AsArray(), code => Assert.InRange(code!.GetValue<long>(), 1, 3));
        Assert.Equal(11, table["coins"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_closed_rong_ho_is_answered_with_its_maintenance_screen()
    {
        await using var host = await RongHoHostAsync();
        await new GameSwitchStore(host.Db.App).SetAsync(RongHoGame.GameId, open: false, "the tests", "closed", Ct);
        var player = await host.SignUpAsync("rongho003", "ronghoshow3");
        await using var socket = await DualAsync(host, player, json: true);

        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1950 }));

        Assert.Equal("""[5,{"cmd":1950,"gid":507}]""", (await socket.ReceiveAsync()).ToJsonString());
        Assert.Equal("""[5,{"cmd":369,"gid":507}]""", (await socket.ReceiveAsync()).ToJsonString());
    }

    [Fact]
    public async Task A_rong_ho_chat_line_is_told_with_its_name_and_kept_for_the_chat_history_emotions_left_out()
    {
        await using var host = await RongHoHostAsync();
        var player = await host.SignUpAsync("rongho004", "ronghoshow4");
        await using var socket = await DualAsync(host, player, json: true);
        await RongHoJoinAsync(socket);

        await socket.SendAsync(RongHoChat("rong di ae"));
        Assert.Equal($$"""{"cmd":102,"uid":"{{player.PlayerId}}","dn":"ronghoshow4","mgs":"rong di ae","gid":507}""", (await ReceiveUntilAsync(socket, 102)).ToJsonString());
        await socket.SendAsync(RongHoChat("emo_3"));
        await ReceiveUntilAsync(socket, 102);
        // Longer than the client's box: never told.
        await socket.SendAsync(RongHoChat(new string('x', RongHoChatCommand.MaxLength + 1)));

        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1969 }));
        Assert.Equal("""{"cmd":1969,"d":[{"dn":"ronghoshow4","mgs":"rong di ae"}],"gid":507}""", (await ReceiveUntilAsync(socket, 1969)).ToJsonString());
    }

    [Fact]
    public async Task Rong_ho_side_requests_are_answered_and_a_bad_bet_moves_nothing()
    {
        await using var host = await RongHoHostAsync();
        var player = await host.SignUpAsync("rongho005", "ronghoshow5");
        await using var socket = await DualAsync(host, player, json: true);
        await RongHoJoinAsync(socket);
        await RongHoNextRoundAsync(host, socket);

        // eid 8 is no gate: "Cược không hợp lệ", which the client hides; nothing taken.
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 900, ["eid"] = 8, ["v"] = 1_000 }));
        Assert.Equal("Cược không hợp lệ", (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1954, ["limit"] = 6, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1954,"items":[],"count":0,"gid":507}""", (await ReceiveUntilAsync(socket, 1954)).ToJsonString());
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        Assert.Equal("""{"cmd":1960,"d":[],"gid":507}""", (await ReceiveUntilAsync(socket, 1960)).ToJsonString());
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1963, ["limit"] = 4, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":507}""", (await ReceiveUntilAsync(socket, 1963)).ToJsonString());
    }

    [Fact]
    public async Task The_rong_ho_virtual_table_shows_its_guests_and_the_database_holds_only_the_players_own()
    {
        await using var host = await RongHoHostAsync(virtualTable: true, crowd: RongHoSmallCrowd);
        await CrowdNamesAsync(host, "rhcrowd", SmallCrowdNames);
        var player = await host.SignUpAsync("rongho006", "ronghoshow6");
        await using var socket = await DualAsync(host, player, json: true);
        await RongHoJoinAsync(socket);
        var round = await RongHoNextRoundAsync(host, socket);

        // The next table lists the guests beside the player; their chips come in the OTHERS_BET of the round.
        await using var other = await DualAsync(host, player, json: true);
        var table = await RongHoJoinAsync(other);
        Assert.True(table["ps"]!.AsArray().Count > 1, table.ToJsonString());
        await ReceiveUntilAsync(socket, RongHoWire.PayMoney);

        // Not one row, nor one ledger entry, for a guest: the round holds no position at all.
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.rongho_round_player WHERE round_id = {round.Id}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RongHoRound} AND reference_id = {round.Id}"));
    }

    private static readonly IReadOnlyDictionary<string, string> RongHoSmallCrowd = new Dictionary<string, string>
    {
        ["Crowd:Reserve"] = SmallCrowdNames.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Crowd:Uses:507:Seats:Size"] = "6",
        ["Crowd:Uses:507:Seats:StayMinutes"] = "20",
        ["Crowd:Uses:507:Guests:Size"] = "12",
        ["Crowd:Uses:507:Guests:StayMinutes"] = "20",
    };

    private async Task<GameHostOverDatabase> RongHoHostAsync(bool virtualTable = false, IReadOnlyDictionary<string, string>? crowd = null)
    {
        Dictionary<string, string>? settings = virtualTable ? new Dictionary<string, string> { [RongHoBotOptions.EnabledKey] = "true" } : null;
        foreach (var (key, value) in crowd ?? new Dictionary<string, string>())
        {
            settings ??= [];
            settings[key] = value;
        }

        // In place of the host's own options, under its key (the last registration is the one resolved).
        var host = await HostAsync(settings: settings, services: services => services.AddKeyedSingleton(RongHoGame.GameId, QuickRongHoRounds));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RongHoGame.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>1950: answered 1950, then the table (202) — returned.</summary>
    private static async Task<JsonObject> RongHoJoinAsync(TestSocket socket)
    {
        await socket.SendAsync(Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal("""[5,{"cmd":1950,"gid":507}]""", (await socket.ReceiveAsync()).ToJsonString());
        return await ReceiveUntilAsync(socket, 202);
    }

    /// <summary>The next round's START_GAME on <paramref name="socket"/>, then its betting begun: the round, as the host reads it.</summary>
    private static async Task<RongHoRoundRecord> RongHoNextRoundAsync(GameHostOverDatabase host, TestSocket socket)
    {
        var start = await ReceiveUntilAsync(socket, RongHoWire.StartGame);
        var view = host.Services.GetRequiredKeyedService<RongHoRoundView>(RongHoGame.GameId);
        var round = view.Current ?? throw new InvalidOperationException("The host shows no round.");
        Assert.Equal(round.Gn, start["sid"]!.GetValue<long>());
        while (view.DatabaseNow is not { } now || now < round.Times.Betting)
        {
            await Task.Delay(50, Ct);
        }

        return round;
    }

    private static async Task<RongHoRoundRecord> RongHoRoundAsync(GameHostOverDatabase host, long roundId) =>
        (await host.Services.GetRequiredKeyedService<IRongHoRoundStore>(RongHoGame.GameId).ReadRoundAsync(roundId, Ct))!;

    private static JsonArray RongHoBet(Gate gate, long amount) =>
        Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 900, ["eid"] = (int)gate, ["v"] = amount });

    private static JsonArray RongHoChat(string line) =>
        Frame(6, "ShakeDisk", "DragonTigerPlugin", new JsonObject { ["cmd"] = 102, ["mgs"] = line });
}
