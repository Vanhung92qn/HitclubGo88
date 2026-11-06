using System.Text.Json.Nodes;
using Games.Qilin;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Qilin;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Protocol.Qilin;

namespace Platform.GameHost.Tests;

/// <summary>
/// Kỳ Lân end to end on the gateway (docs/HOP-DONG-QILIN.md): the real game host — its driver, narrator and requests — a real database
/// and ledger, real frames in both codecs, and the client's own zone "ShakeDisk" and plugin "QilinPlugin". Rounds run on a short schedule
/// paced by the database's clock; the dice fall where a scripted source says (2-3-4), which the test knows and the socket does not.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly QilinOptions QuickQilinRounds = new(
        QilinGame.GameId,
        new RoundSchedule(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(300), TimeSpan.Zero),
        BetAdmission.LeastStake,
        BetAdmission.MostStake);

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_qilin_round_is_played_from_its_start_to_its_payout_and_nothing_tells_the_result_before_the_close(bool json)
    {
        await using var host = await QilinHostAsync();
        var player = await host.SignUpAsync(json ? "qilin001" : "qilin002", json ? "qilinshow1" : "qilinshow2");
        await using var socket = await DualAsync(host, player, json);

        // 1950: answered 1950, then who the player is (100), then the table (202).
        var (info, table) = await QilinJoinAsync(socket);
        Assert.Equal(
            $$"""{"cmd":100,"uid":"{{player.PlayerId}}","id":{{player.PlayerId}},"dn":"{{(json ? "qilinshow1" : "qilinshow2")}}","a":"{{Avatars.UrlFor(player.PlayerId)}}","As":{"gold":{{Grant}},"safe":0},"gid":508}""",
            info.ToJsonString());
        Assert.Equal(
            """[2,2,10,10,5,3,3]""",
            new JsonArray([.. table["ets"]!.AsArray().Select(gate => (JsonNode)JsonValue.Create(gate!["ert"]!.GetValue<long>()))]).ToJsonString());
        Assert.Equal(11, table["coins"]!.AsArray().Count);
        Assert.Equal(player.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), table["ps"]![0]!["uid"]!.GetValue<string>());

        // 🔴 Every frame up to the close is scanned: none walks the qilin, none tells this round's dice.
        var sid = (await QilinReceiveScanningAsync(socket, QilinWire.StartGame))["sid"]!.GetValue<long>();
        var round = (await host.Services.GetRequiredKeyedService<IQilinRoundStore>(QilinGame.GameId).ReadLatestRoundAsync(Ct))!;
        Assert.Equal(sid, round.Gn);
        // The dice fall 2-3-4: the test knows where the qilin will stop, and bets the stop's colour and parity.
        var walk = new Walk(round.StartPosition, new Dice(2, 3, 4));
        var colour = (int)Board.ColourOf(walk.End);
        var parity = (int)Board.ParityOf(walk.End);

        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = colour, ["v"] = 10_000 }));
        var taken = await QilinReceiveScanningAsync(socket, QilinWire.SelfBet);
        Assert.Equal($$"""{"cmd":900,"eid":{{colour}},"b":10000,"m":{{Grant - 10_000}},"teb":10000,"gid":508}""", taken.ToJsonString());

        // "Cược lại" / "Cược x2": one request, every gate in it, answered with the player's totals and no ps nor ets.
        await socket.SendAsync(QilinFrame(new JsonObject
        {
            ["cmd"] = 1953,
            ["bs"] = new JsonArray(new JsonObject { ["eid"] = parity, ["v"] = 1_000 }, new JsonObject { ["eid"] = colour, ["v"] = 2_000 }),
        }));
        var rebet = await QilinReceiveScanningAsync(socket, 1953);
        Assert.Equal($$"""{"cmd":1953,"m":{{Grant - 13_000}},"bs":[{"eid":{{parity}},"b":1000},{"eid":{{colour}},"b":12000}],"gid":508}""", rebet.ToJsonString());

        // The gates' totals, all seven, the real money and how many bet each.
        var totals = await QilinReceiveScanningAsync(socket, QilinWire.OthersBet, frame => frame["ets"]![colour]!["v"]!.GetValue<long>() == 12_000);
        Assert.Equal(7, totals["ets"]!.AsArray().Count);
        Assert.All(totals["ets"]!.AsArray(), gate =>
        {
            var eid = (int)gate!["eid"]!.GetValue<long>();
            long expected = eid == colour ? 12_000 : eid == parity ? 1_000 : 0;
            Assert.Equal((expected, expected > 0 ? 1L : 0L), (gate["v"]!.GetValue<long>(), gate["uC"]!.GetValue<long>()));
            Assert.Equal(Paytable.ReturnMultiple(Gates.Of(eid)), gate["ert"]!.GetValue<long>());
        });

        // The throw, only once the close is committed: 2-3-4 walks the qilin 9 tiles from where the round started.
        var end = await QilinReceiveScanningAsync(socket, QilinWire.EndGame);
        round = (await host.Services.GetRequiredKeyedService<IQilinRoundStore>(QilinGame.GameId).ReadRoundAsync(round.Id, Ct))!;
        Assert.NotNull(round.ClosedAt);
        var gems = round.Throw!.Gems;
        Assert.Equal(
            $$"""{"cmd":907,"resultDice":{"d1":2,"d2":3,"d3":4},"qM":9,"qP":{{walk.End}},"dice":{"d1":{{(int)gems.First}},"d2":{{(int)gems.Second}},"d3":{{(int)gems.Third}}},"isB":false,"gid":508}""",
            end.ToJsonString());

        // The payout once the round is settled: the reader's own line with the gold the ledger holds after it — 12,000 on the colour at
        // its multiple, 1,000 on the parity x2.
        var payout = await ReceiveUntilAsync(socket, QilinWire.Payout);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        var returned = (12_000L * Paytable.ReturnMultiple(Gates.Of(colour))) + 2_000;
        Assert.Equal(Grant - 13_000 + returned, gold);
        Assert.Equal(
            $$"""{"cmd":908,"ew":[{"eid":{{parity}},"wns":[]},{"eid":{{colour}},"wns":[]}],"ps":[{"uid":"{{player.PlayerId}}","dn":"{{(json ? "qilinshow1" : "qilinshow2")}}","m":{{gold}},"wm":{{returned}}}],"dice":{"d1":{{(int)gems.First}},"d2":{{(int)gems.Second}},"d3":{{(int)gems.Third}}},"isD":0,"gid":508}""",
            payout.ToJsonString());

        // The next round starts where this one left the qilin.
        var next = await QilinReceiveScanningAsync(socket, QilinWire.StartGame);
        Assert.Equal(sid + 1, next["sid"]!.GetValue<long>());
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1950 }));
        var (_, again) = await QilinJoinedAsync(socket);
        Assert.Equal(walk.End, again["cpos"]!.GetValue<long>());
        var soi = again["gr"]!.AsArray();
        Assert.Equal($"{colour},{parity},0", soi[soi.Count - 1]!.GetValue<string>());

        // Its history: the round, the net signed, its gates, its result in two parts.
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1954, ["limit"] = 7, ["skip"] = 0 }));
        var history = await ReceiveUntilAsync(socket, 1954);
        var line = history["items"]![0]!;
        Assert.Equal((sid, $"{colour},{parity}", returned - 13_000L), (line["sid"]!.GetValue<long>(), line["ew"]!.GetValue<string>(), line["wm"]!.GetValue<long>()));
        var lowFirst = parity < colour ? $$"""[{"eid":{{parity}},"v":1000},{"eid":{{colour}},"v":12000}]""" : $$"""[{"eid":{{colour}},"v":12000},{"eid":{{parity}},"v":1000}]""";
        Assert.Equal(lowFirst, line["bs"]!.ToJsonString());
    }

    [Fact]
    public async Task A_qilin_bet_the_round_cannot_take_is_refused_with_the_banners_words_and_moves_no_money()
    {
        await using var host = await QilinHostAsync(betting: TimeSpan.FromSeconds(30));
        var player = await host.SignUpAsync("qilin011", "qilinshow11");
        await using var socket = await DualAsync(host, player, json: true);
        // The first round takes bets for 30 s: the join finds it betting.
        var (_, table) = await QilinJoinAsync(socket);
        Assert.Equal(5, table["gS"]!.GetValue<long>());

        Assert.Equal("Cược không hợp lệ", await QilinRefusalAsync(socket, new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = 999 }));
        Assert.Equal("Cược không hợp lệ", await QilinRefusalAsync(socket, new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 7, ["v"] = 1_000 }));
        Assert.Equal("Cược không hợp lệ", await QilinRefusalAsync(socket, new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = 0 }));
        Assert.Equal("Không đủ tiền để cược", await QilinRefusalAsync(socket, new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = Grant + 1_000 }));
        Assert.Equal("Vượt mức cược tối đa của cửa", await QilinRefusalAsync(socket, new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = BetAdmission.MostStake + 1_000 }));

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.qilin_bet"));
    }

    [Fact]
    public async Task A_qilin_chat_line_comes_back_to_its_writer_and_into_the_history_and_the_popups_are_answered()
    {
        await using var host = await QilinHostAsync();
        var player = await host.SignUpAsync("qilin021", "qilinshow21");
        await using var socket = await DualAsync(host, player, json: true);
        await QilinJoinAsync(socket);

        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 102, ["mgs"] = "  vao Lam  " }));
        Assert.Equal(
            $$"""{"cmd":102,"uid":"{{player.PlayerId}}","dn":"qilinshow21","mgs":"vao Lam","gid":508}""",
            (await ReceiveUntilAsync(socket, 102)).ToJsonString());
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.FetchChatHistory }));
        Assert.Equal("""[{"dn":"qilinshow21","mgs":"vao Lam"}]""", (await ReceiveUntilAsync(socket, QilinWire.FetchChatHistory))["d"]!.ToJsonString());

        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        Assert.Equal("""{"cmd":1960,"d":[],"gid":508}""", (await ReceiveUntilAsync(socket, 1960)).ToJsonString());
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1963, ["limit"] = 7, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":508}""", (await ReceiveUntilAsync(socket, 1963)).ToJsonString());
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.HiddenPage, ["L"] = 13, ["S"] = 0 }));
        var page = (await ReceiveUntilAsync(socket, QilinWire.HiddenPage))["ps"]!.AsArray();
        Assert.Equal(player.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(page)!["uid"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_qilin_game_closed_by_its_switch_answers_the_join_then_says_maintenance()
    {
        await using var host = await QilinHostAsync(open: false);
        var player = await host.SignUpAsync("qilin031", "qilinshow31");
        await using var socket = await DualAsync(host, player, json: true);

        // No round ever opened: no table to show — the join, who the player is, and the maintenance words (the client leaves 3 s later).
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal("""[5,{"cmd":1950,"gid":508}]""", (await socket.ReceiveAsync()).ToJsonString());
        Assert.Equal(QilinWire.UserInfo, (await socket.ReceiveAsync()).AsArray()[1]!["cmd"]!.GetValue<long>());
        Assert.Equal("""[5,{"cmd":369,"gid":508}]""", (await socket.ReceiveAsync()).ToJsonString());
    }

    /// <param name="betting">Longer betting than the quick rounds' 3 s: a test that sends many requests in one round.</param>
    /// <param name="open">False: the game stays closed by its migration, no round ever opens.</param>
    private async Task<GameHostOverDatabase> QilinHostAsync(TimeSpan? betting = null, bool open = true)
    {
        var quick = QuickQilinRounds.Schedule;
        var options = QuickQilinRounds with { Schedule = new RoundSchedule(betting ?? quick.Betting, quick.Reveal, quick.Rest, quick.JackpotRest) };
        var host = await HostAsync(services: services =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            services.AddKeyedSingleton(QilinGame.GameId, options);
            services.AddKeyedSingleton<IRandomSource>(QilinGame.GameId, (_, _) => new QilinThrows(new Dice(2, 3, 4)));
        });
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(QilinGame.GameId, open: true, "the tests", "open for the tests", Ct));
        }

        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    private static JsonArray QilinFrame(JsonObject body) => Frame(6, "ShakeDisk", QilinWire.Plugin, body);

    /// <summary>1950: answered 1950, then 100, then the table (202) — 100 and 202 returned.</summary>
    private static async Task<(JsonObject Info, JsonObject Table)> QilinJoinAsync(TestSocket socket)
    {
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = 1950 }));
        return await QilinJoinedAsync(socket);
    }

    private static async Task<(JsonObject Info, JsonObject Table)> QilinJoinedAsync(TestSocket socket)
    {
        Assert.Equal("""{"cmd":1950,"gid":508}""", (await ReceiveUntilAsync(socket, 1950)).ToJsonString());
        var info = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
        Assert.Equal(QilinWire.UserInfo, info["cmd"]!.GetValue<long>());
        var table = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
        Assert.Equal(202, table["cmd"]!.GetValue<long>());
        return (info, table);
    }

    private static async Task<string> QilinRefusalAsync(TestSocket socket, JsonObject bet)
    {
        await socket.SendAsync(QilinFrame(bet));
        while (true)
        {
            var frame = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            Assert.NotEqual(QilinWire.SelfBet, frame["cmd"]!.GetValue<long>());
            if (frame["cmd"]!.GetValue<long>() == 1)
            {
                return frame["mgs"]!.GetValue<string>();
            }
        }
    }

    /// <summary>
    /// The next frame of <paramref name="cmd"/> (that <paramref name="matches"/>), every frame before it scanned: 🔴 the steps and the stop
    /// travel only in the end of betting (907); a table (202) of a round taking bets shows the qilin where the round started.
    /// </summary>
    private static async Task<JsonObject> QilinReceiveScanningAsync(TestSocket socket, long cmd, Func<JsonObject, bool>? matches = null)
    {
        for (var frames = 0; frames < 500; frames++)
        {
            var body = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            var kind = body["cmd"]!.GetValue<long>();
            if (kind != QilinWire.EndGame)
            {
                Assert.False(body.ContainsKey("qP") || body.ContainsKey("qM"), $"A frame that is not the end of betting walks the qilin: {body.ToJsonString()}");
            }

            if (kind is not (QilinWire.EndGame or QilinWire.Payout or 202))
            {
                Assert.False(body.ContainsKey("resultDice") || body.ContainsKey("dice"), $"A frame that is no result tells dice: {body.ToJsonString()}");
            }

            if (kind == cmd && (matches is null || matches(body)))
            {
                return body;
            }
        }

        throw new InvalidOperationException($"No frame of cmd {cmd}.");
    }

    /// <summary>The driver's source: every throw <paramref name="dice"/>, the gems the first ordinary three, anything else at random.</summary>
    private sealed class QilinThrows(Dice dice) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();
        private int _die;

        public int NextBelow(int exclusiveMax) => exclusiveMax switch
        {
            Dice.Faces => (Interlocked.Increment(ref _die) % 3) switch { 1 => dice.D1 - 1, 2 => dice.D2 - 1, _ => dice.D3 - 1 },
            _ when exclusiveMax == SlotGems.OrdinaryCount => 0,
            _ => _others.NextBelow(exclusiveMax),
        };
    }
}
