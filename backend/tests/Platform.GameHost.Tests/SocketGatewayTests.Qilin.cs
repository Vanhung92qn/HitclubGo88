using System.Globalization;
using System.Text.Json.Nodes;
using Games.Qilin;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Qilin;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Protocol.Dual;
using Platform.Protocol.Jackpot;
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

    /// <summary>
    /// A round refunded (frozen as the database owner, as a drain with nobody to take the lease does; the driver refunds it): its
    /// bettor's balance and words come after the table on every run (as Aviator's, SocketGatewayTests.Aviator.cs) — a second zone of
    /// the bettor takes each turn on the narrator's own thread the moment it is queued, so a turn between two of its calls runs
    /// whenever it can.
    /// </summary>
    [Fact]
    public async Task A_qilin_refunds_balance_and_words_follow_its_table_whatever_turn_runs_in_between()
    {
        await using var host = await QilinHostAsync(betting: TimeSpan.FromSeconds(30));
        var player = await host.SignUpAsync("qilin032", "qilinshow32");
        await using var socket = await DualAsync(host, player, json: true);
        // The first round takes bets for 30 s: the join finds it betting, its number in the table (no round starts before it ends).
        var (_, table) = await QilinJoinAsync(socket);
        Assert.Equal(5, table["gS"]!.GetValue<long>());
        var sid = table["sid"]!.GetValue<long>();
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = 10_000 }));
        await QilinReceiveScanningAsync(socket, QilinWire.SelfBet);

        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<QilinNarrator>().Watch(player.PlayerId, "qilinshow32", zone);
        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct));
        var since = zone.Frames.Count;
        Assert.Equal(202, InlineZone.Cmd(zone.Frames[0]));

        Assert.Equal(1, await host.Db.ScalarAsync<int>(
            $"WITH f AS (UPDATE game.qilin_round SET status = 5, closed_at = clock_timestamp() WHERE gn = {sid} AND status = 1 RETURNING 1) SELECT count(*)::int FROM f"));

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var frames = await zone.UntilAsync(seen => seen.Skip(since).Any(IsVoided), wait.Token);
        var told = InlineZone.AssertAfterTable(frames, since, 202, IsVoided);
        Assert.Equal(QilinWire.RefreshMoney, InlineZone.Cmd(told[^2]));
        Assert.Equal(Grant, told[^2][1]!["m"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) => InlineZone.Cmd(frame) == 1 && frame[1]!["mgs"]?.GetValue<string>() == QilinMessages.Voided;
    }

    /// <summary>
    /// A refund told while a stale zone's table is being read waits for the next table (see the Aviator test of the same name): the
    /// zone's 1950 table held in its first store read, the round refunded and told meanwhile, then the held table goes alone and the
    /// next one brings the balance and the words.
    /// </summary>
    [Fact]
    public async Task A_qilin_refund_told_while_a_stale_table_is_read_waits_for_the_next_table()
    {
        var hold = new StoreHold(nameof(IQilinRoundStore.ReadLatestRoundSeenAsync));
        await using var host = await QilinHostAsync(betting: TimeSpan.FromSeconds(30), hold: hold);
        var player = await host.SignUpAsync("qilin033", "qilinshow33");
        await using var socket = await DualAsync(host, player, json: true);
        // The first round takes bets for 30 s: the join finds it betting, its number in the table (no round starts before it ends).
        var (_, table) = await QilinJoinAsync(socket);
        Assert.Equal(5, table["gS"]!.GetValue<long>());
        var sid = table["sid"]!.GetValue<long>();
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = 6, ["v"] = 10_000 }));
        await QilinReceiveScanningAsync(socket, QilinWire.SelfBet);

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<QilinNarrator>().Watch(player.PlayerId, "qilinshow33", zone);
        Task held;
        try
        {
            held = hold.Run(() => zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct)));
            await hold.Reached.WaitAsync(wait.Token);

            Assert.Equal(1, await host.Db.ScalarAsync<int>(
                $"WITH f AS (UPDATE game.qilin_round SET status = 5, closed_at = clock_timestamp() WHERE gn = {sid} AND status = 1 RETURNING 1) SELECT count(*)::int FROM f"));

            // Refunded and committed: the narrator's next look tells it.
            while (await host.Db.ScalarAsync<int>($"SELECT status::int FROM game.qilin_round WHERE gn = {sid}") != (int)QilinRoundStatus.Voided)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), wait.Token);
            }

            var refunded = hold.HeadReads;
            await hold.UntilHeadReadsAsync(refunded + 2, wait.Token);
            Assert.True(hold.HeadReads >= refunded + 2);
        }
        finally
        {
            hold.Release();
        }

        await held.WaitAsync(wait.Token);
        Assert.Equal(1, hold.Held);
        var frames = await zone.UntilAsync(seen => seen.Any(IsVoided), wait.Token);
        var told = InlineZone.AssertAfterNextTable(frames, 202, IsVoided);
        Assert.Equal(QilinWire.RefreshMoney, InlineZone.Cmd(told[^2]));
        Assert.Equal(Grant, told[^2][1]!["m"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) => InlineZone.Cmd(frame) == 1 && frame[1]!["mgs"]?.GetValue<string>() == QilinMessages.Voided;
    }

    /// <summary>
    /// A round that pops the jackpot (docs/THIET-KE-QILIN.md §11, docs/HOP-DONG-QILIN.md §8): the meter in the table (<c>J</c>) and
    /// told as a round starts (207); the qilin stops on a tile that wins the asked gate, three of its gems in the end of betting; at the
    /// settlement the pop (206: the pool back at its seed, the player's uid with its share) BEFORE the payout, whose own line carries the
    /// share inside <c>wm</c> and the gold with it in — which only the settlement's commit can have written. The history of pops (1963)
    /// lists the round only once it ended.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_qilin_round_pops_the_jackpot_on_its_gate_and_pays_its_player(bool json)
    {
        await using var host = await QilinHostAsync(settings: new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:508:Enabled"] = "true",
        });
        var player = await host.SignUpAsync(json ? "qilinpop1" : "qilinpop2", "qilinpops1");
        await using var socket = await DualAsync(host, player, json);
        var (_, table) = await QilinJoinAsync(socket);
        Assert.Equal(QilinSeed, table["J"]!.GetValue<long>());

        await QilinReceiveScanningAsync(socket, QilinWire.StartGame);
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = (int)Gate.Blue, ["v"] = 10_000 }));
        await QilinReceiveScanningAsync(socket, QilinWire.SelfBet);
        Assert.True((await new QilinJackpotAsker(host.Db.App).AskAsync(QilinGame.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);

        // The qilin stops on a tile that wins Lam — not where the dice 2-3-4 would have taken it —, three Lam gems; the pop waits for the end.
        var end = await QilinReceiveScanningAsync(socket, QilinWire.EndGame);
        var stop = (int)end["qP"]!.GetValue<long>();
        Assert.True(Board.Wins(Gate.Blue, stop));
        Assert.Equal("""{"d1":6,"d2":6,"d3":6}""", end["dice"]!.ToJsonString());
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = DualWire.JackpotHistory, ["limit"] = 7, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":508}""", (await QilinReceiveScanningAsync(socket, DualWire.JackpotHistory)).ToJsonString());

        // 🔴 The pop before the payout: the client marks the soi cầu from the payout, and only once it knows the round popped.
        var pool = QilinSeed + (10_000L * 650 / 10_000);
        JsonObject? popped = null;
        JsonObject payout;
        while (true)
        {
            var body = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            var kind = body["cmd"]!.GetValue<long>();
            if (kind == JackpotFrames.Pop)
            {
                popped = body;
            }
            else if (kind == QilinWire.Payout)
            {
                payout = body;
                break;
            }
        }

        Assert.NotNull(popped);
        Assert.Equal($$"""{"cmd":206,"ba":{{QilinSeed}},"wns":[{"uid":"{{player.PlayerId}}","mX":{{pool}}}],"gid":508}""", popped.ToJsonString());
        var dice = end["resultDice"]!;
        var triple = dice["d1"]!.GetValue<long>() == dice["d2"]!.GetValue<long>() && dice["d2"]!.GetValue<long>() == dice["d3"]!.GetValue<long>();
        var back = triple ? 45_000L : 30_000L;
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + back + pool, gold);
        var line = payout["ps"]![0]!;
        Assert.Equal((player.PlayerId.ToString(CultureInfo.InvariantCulture), gold, back + pool), (line["uid"]!.GetValue<string>(), line["m"]!.GetValue<long>(), line["wm"]!.GetValue<long>()));

        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = DualWire.JackpotHistory, ["limit"] = 7, ["skip"] = 0 }));
        var history = await QilinReceiveScanningAsync(socket, DualWire.JackpotHistory);
        var item = Assert.Single(history["items"]!.AsArray())!;
        Assert.Equal((pool, "[6,6,6]"), (item["jackpotAmount"]!.GetValue<long>(), item["results"]!.ToJsonString()));
        Assert.Equal((10_000L, pool), (item["winners"]![0]!["betAmount"]!.GetValue<long>(), item["winners"]![0]!["jackpotWin"]!.GetValue<long>()));
    }

    /// <summary>
    /// 🔴 The virtual table end to end (docs/THIET-KE-QILIN.md §12): the guests in the gates' totals and counts (901), the room's count (1105) and its
    /// list (1106), the day's top and the chat; and in the database not one row or entry of theirs, the player's own bet alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_qilin_virtual_table_shows_its_guests_and_the_database_holds_only_the_players_own(bool json)
    {
        await using var host = await QilinHostAsync(betting: TimeSpan.FromSeconds(6), settings: QilinSmallCrowd);
        var names = await CrowdNamesAsync(host, json ? "qlcrj" : "qlcrm", SmallCrowdNames);
        var uids = names.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync(json ? "qilinvt1" : "qilinvt2", "qilinshow9");
        var playerUid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var socket = await DualAsync(host, player, json);
        await QilinJoinAsync(socket);

        // Rounds until the guests were seen in the totals and the player bet once: their names are read when a round opens.
        var guestStaked = 0L;
        var mostInRoom = 0L;
        var betsTaken = 0;
        var betSent = false;
        for (var round = 0; round < 6 && (guestStaked == 0 || !betSent); round++)
        {
            var ended = false;
            var started = false;
            for (var frames = 0; !ended; frames++)
            {
                Assert.True(frames < 2_000, "a round that does not end");
                var body = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
                var kind = body["cmd"]!.GetValue<long>();
                if (kind != QilinWire.EndGame)
                {
                    Assert.False(body.ContainsKey("qP") || body.ContainsKey("qM"), $"A frame that is not the end of betting walks the qilin: {body.ToJsonString()}");
                }

                switch (kind)
                {
                    case QilinWire.StartGame:
                        started = true;
                        if (!betSent && guestStaked > 0)
                        {
                            await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.SelfBet, ["eid"] = (int)Gate.Red, ["v"] = 10_000 }));
                            betSent = true;
                        }

                        break;
                    case QilinWire.OthersBet when !betSent:
                        // The gates' totals before the player bet anything: the guests' alone, with how many of them on each gate.
                        var gates = body["ets"]!.AsArray();
                        guestStaked = Math.Max(guestStaked, gates.Sum(gate => gate!["v"]!.GetValue<long>()));
                        Assert.All(gates, gate => Assert.Equal(gate!["v"]!.GetValue<long>() > 0, gate["uC"]!.GetValue<long>() > 0));
                        break;
                    case QilinWire.HiddenCount:
                        mostInRoom = Math.Max(mostInRoom, body["ruc"]!.GetValue<long>());
                        break;

                    // 🔴 The frame that sets the gold on whoever reads it: this player's own alone.
                    case QilinWire.SelfBet:
                        betsTaken++;
                        Assert.Equal(Grant - 10_000, body["m"]!.GetValue<long>());
                        break;
                    case QilinWire.Payout:
                        ended = started;
                        break;
                }
            }
        }

        Assert.True(guestStaked > 0, "no guest in the gates' totals");
        Assert.True(mostInRoom > 0, $"the room counted {mostInRoom} others");
        Assert.True(betSent);
        Assert.Equal(1, betsTaken);

        // Who is in the room: the player first, then the guests, with money of theirs.
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.HiddenPage, ["L"] = 13, ["S"] = 0 }));
        var room = (await QilinReceiveScanningAsync(socket, QilinWire.HiddenPage))["ps"]!.AsArray();
        Assert.Equal(playerUid, room[0]!["uid"]!.GetValue<string>());
        Assert.True(room.Count > 1, room.ToJsonString());
        Assert.All(room.Skip(1), line =>
        {
            Assert.Contains(line!["uid"]!.GetValue<string>(), uids);
            Assert.True(line["m"]!.GetValue<long>() > 0);
            Assert.Matches("avatar[_-]?\\d+", line["a"]!.GetValue<string>());
        });

        // The day's top has racers, and only its answer does.
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = DualWire.FetchTop, ["t"] = "BET" }));
        var top = (await QilinReceiveScanningAsync(socket, DualWire.FetchTop))["d"]!.AsArray();
        Assert.True(top.Count > 0, "no racer on the day's top");
        Assert.Equal(1, top[0]!["r"]!.GetValue<long>());

        // The guests talked: what the next table's history shows.
        await socket.SendAsync(QilinFrame(new JsonObject { ["cmd"] = QilinWire.FetchChatHistory }));
        Assert.NotEmpty((await QilinReceiveScanningAsync(socket, QilinWire.FetchChatHistory))["d"]!.AsArray());

        // 🔴 Not one row, nor one entry, of a guest: its money is the host's memory.
        var crowd = string.Join(',', names);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.qilin_bet WHERE player_id IN ({crowd})"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.qilin_round_player WHERE player_id IN ({crowd})"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.qilin_bet WHERE player_id = {player.PlayerId}"));
        string Entries(string owners) =>
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({owners}) AND t.reference_kind = {LedgerReferenceKind.QilinRound}
            """;
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(Entries(crowd)));

        // The same question sees the player's own bet: it does look at the right rows.
        Assert.True(await host.Db.ScalarAsync<long>(Entries(playerUid)) > 0);
    }

    private static readonly IReadOnlyDictionary<string, string> QilinSmallCrowd = new Dictionary<string, string>
    {
        [QilinBotOptions.EnabledKey] = "true",
        [QilinBotOptions.ChatEnabledKey] = "true",
        [QilinBotOptions.VirtualTopEnabledKey] = "true",
        ["Crowd:Reserve"] = SmallCrowdNames.ToString(CultureInfo.InvariantCulture),
        ["Crowd:Uses:508:Seats:Size"] = "6",
        ["Crowd:Uses:508:Seats:StayMinutes"] = "20",
        ["Crowd:Uses:508:Guests:Size"] = "12",
        ["Crowd:Uses:508:Guests:StayMinutes"] = "20",
        ["Crowd:Uses:508:Racers:Size"] = "12",
    };

    /// <summary>Kỳ Lân's jackpot seed (V293).</summary>
    private const long QilinSeed = 50_000_000;

    /// <param name="betting">Longer betting than the quick rounds' 3 s: a test that sends many requests in one round.</param>
    /// <param name="open">False: the game stays closed by its migration, no round ever opens.</param>
    /// <param name="settings">The host's settings over the defaults: the lab gate and the jackpot's switch.</param>
    private async Task<GameHostOverDatabase> QilinHostAsync(
        TimeSpan? betting = null,
        bool open = true,
        IReadOnlyDictionary<string, string>? settings = null,
        StoreHold? hold = null)
    {
        var quick = QuickQilinRounds.Schedule;
        var options = QuickQilinRounds with { Schedule = new RoundSchedule(betting ?? quick.Betting, quick.Reveal, quick.Rest, quick.JackpotRest) };
        var host = await HostAsync(settings: settings, services: services =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            services.AddKeyedSingleton(QilinGame.GameId, options);
            services.AddKeyedSingleton<IRandomSource>(QilinGame.GameId, (_, _) => new QilinThrows(new Dice(2, 3, 4)));
            hold?.Wrap<IQilinRoundStore>(services, QilinGame.GameId);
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
