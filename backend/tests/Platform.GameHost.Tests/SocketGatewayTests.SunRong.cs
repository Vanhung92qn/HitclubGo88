using System.Globalization;
using System.Text.Json.Nodes;
using Games.SunRong;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.SunRong;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sun Rồng end to end on the gateway (docs/HOP-DONG-SUN-RONG.md): the real game host — its driver, narrator and requests — a real
/// database and ledger, real frames in both codecs, and the client's own zone "XGame". Rounds run on a short schedule with a short
/// wheel, paced by the database's clock; the wheel stops where a scripted source says, which the test knows and the socket does not.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly SunRongOptions QuickSunRongRounds = new(
        SunRongGame.GameId,
        new RoundSchedule(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(500), spin: TimeSpan.FromMilliseconds(300)),
        BetAdmission.LeastStake,
        BetAdmission.MostStake);

    /// <summary>Red (Games.SunRong.Wheel): 18 x the stake back.</summary>
    private const int SunRongRedSegment = 9;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_sun_rong_round_is_played_from_its_start_to_its_result_and_nothing_tells_the_result_before_the_spin(bool json)
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong001", "sunrongshow1");
        await using var socket = await XGameAsync(host, player, json);

        var table = await SunRongJoinAsync(socket);
        Assert.Equal("""{"version":"1.0.2"}""", table["version"]!.ToJsonString());
        Assert.Equal(
            """[{"name":"YELLOW","rate":36},{"name":"PINK","rate":36},{"name":"RED","rate":18},{"name":"PURPLE","rate":12},{"name":"BLUE","rate":9},{"name":"GREEN","rate":4},{"name":"WHITE","rate":2}]""",
            table["odds"]!.ToJsonString());
        Assert.Equal(7, table["bs"]!.AsArray().Count);
        Assert.Equal(7, table["b"]!.AsArray().Count);
        Assert.Equal(9, table["coins"]!.AsArray().Count);

        // 🔴 Every frame up to the spin is scanned: none names a segment, none shows the slot's gems.
        var sid = (await ReceiveScanningAsync(socket, SunRongWire.StartGame))["sessionId"]!.GetValue<long>();
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 10_000, ["eid"] = "RED", ["sid"] = sid }));
        var taken = await ReceiveScanningAsync(socket, SunRongWire.Bet);
        Assert.Equal($$"""{"cmd":1952,"bs":[{"eid":"RED","b":10000}],"m":{{Grant - 10_000}},"gid":501}""", taken.ToJsonString());

        // "Đặt lại" / "X2": one request, every colour in it, answered 1952 with the totals.
        await socket.SendAsync(SunRongFrame(new JsonObject
        {
            ["cmd"] = SunRongWire.BetMulti,
            ["bs"] = new JsonArray(new JsonObject { ["b"] = 1_000, ["eid"] = "GREEN" }, new JsonObject { ["b"] = 2_000, ["eid"] = "RED" }),
            ["sid"] = sid,
        }));
        var rebet = await ReceiveScanningAsync(socket, SunRongWire.Bet);
        Assert.Equal($$"""{"cmd":1952,"bs":[{"eid":"GREEN","b":1000},{"eid":"RED","b":12000}],"m":{{Grant - 13_000}},"gid":501}""", rebet.ToJsonString());

        // The colours' totals, every colour, the real money.
        var totals = await ReceiveScanningAsync(socket, SunRongWire.UpdateBetInfo, info => info["bs"]![2]!["v"]!.GetValue<long>() == 12_000);
        Assert.Equal(
            """[{"eid":"YELLOW","v":0},{"eid":"PINK","v":0},{"eid":"RED","v":12000},{"eid":"PURPLE","v":0},{"eid":"BLUE","v":0},{"eid":"GREEN","v":1000},{"eid":"WHITE","v":0}]""",
            totals["bs"]!.ToJsonString());
        Assert.Equal(1, totals["uC"]!.GetValue<long>());

        // The spin, only once the close is committed: the round's own segment.
        var spin = await ReceiveScanningAsync(socket, SunRongWire.SlotMachineResult);
        var round = (await host.Services.GetRequiredKeyedService<ISunRongRoundStore>(SunRongGame.GameId).ReadLatestRoundAsync(Ct))!;
        Assert.Equal(sid, round.Gn);
        Assert.NotNull(round.ClosedAt);
        Assert.Equal(SunRongRedSegment, spin["resultIndex"]!.GetValue<long>());
        Assert.Equal(round.Turn!.Spin.StopStyle, spin["anim"]!.GetValue<long>());

        // The result once the round is settled: the reader's own line with the gold the ledger holds after it.
        var finish = await ReceiveUntilAsync(socket, SunRongWire.Finish);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 13_000 + 216_000, gold);
        var gems = round.Turn.Spin.Gems;
        Assert.Equal(
            $$"""{"cmd":1956,"wns":[{"uid":"{{player.PlayerId}}","wm":216000,"m":{{gold}},"jW":0}],"result":"RED","sessionId":{{sid}},"startTime":{{round.Times.Opens.ToUnixTimeMilliseconds()}},"jackpotResultRaw":"{{SunRongWire.GemName((int)gems.First)}},{{SunRongWire.GemName((int)gems.Second)}},{{SunRongWire.GemName((int)gems.Third)}}","jackpotAmount":10000000,"jackpot":false,"gid":501}""",
            finish.ToJsonString());

        // Its history: one round, the net signed, its colours.
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.BetHistory, ["limit"] = 6, ["skip"] = 0 }));
        var history = await ReceiveUntilAsync(socket, SunRongWire.BetHistory);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var line = history["items"]![0]!;
        Assert.Equal((sid, "RED", 203_000L), (line["sid"]!.GetValue<long>(), line["rs"]!.GetValue<string>(), line["wm"]!.GetValue<long>()));
        Assert.Equal("""[{"eid":"RED","b":12000},{"eid":"GREEN","b":1000}]""", line["bs"]!.ToJsonString());
    }

    /// <summary>
    /// 🔴 The virtual table end to end (docs/THIET-KE-SUN-RONG.md §11): the guests in the colours' totals, the room's count and its list, the day's top and
    /// the chat; and in the database not one row or entry of theirs, the player's own bet alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_sun_rong_virtual_table_shows_its_guests_and_the_database_holds_only_the_players_own(bool json)
    {
        await using var host = await SunRongHostAsync(settings: SunRongSmallCrowd);
        var names = await CrowdNamesAsync(host, json ? "srcrj" : "srcrm", SmallCrowdNames);
        var uids = names.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync(json ? "sunrong901" : "sunrong902", "sunrongshow9");
        var playerUid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var socket = await XGameAsync(host, player, json);
        await SunRongJoinAsync(socket);

        // Rounds until the guests were seen in the totals and the player bet once: their names are read when a round opens.
        var guestBettors = 0L;
        var mostInRoom = 0L;
        var betsTaken = 0;
        var betSent = false;
        for (var round = 0; round < 6 && (guestBettors == 0 || !betSent); round++)
        {
            var ended = false;
            var started = false;
            for (var frames = 0; !ended; frames++)
            {
                Assert.True(frames < 2_000, "a round that does not end");
                var body = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
                AssertTellsNoResult(body);
                switch (body["cmd"]!.GetValue<long>())
                {
                    case SunRongWire.StartGame:
                        started = true;
                        if (!betSent && guestBettors > 0)
                        {
                            await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 10_000, ["eid"] = "RED", ["sid"] = body["sessionId"]!.GetValue<long>() }));
                            betSent = true;
                        }

                        break;
                    case SunRongWire.UpdateBetInfo:
                        // The bettors of the round: the guests, beside the player once it bet.
                        guestBettors = Math.Max(guestBettors, body["uC"]!.GetValue<long>() - (betSent ? 1 : 0));
                        break;
                    case SunRongWire.UserCount:
                        mostInRoom = Math.Max(mostInRoom, body["uC"]!.GetValue<long>());
                        break;

                    // 🔴 The frame that sets the gold on whoever reads it: this player's own alone.
                    case SunRongWire.Bet:
                        betsTaken++;
                        Assert.Equal(Grant - 10_000, body["m"]!.GetValue<long>());
                        break;
                    case SunRongWire.Finish:
                        ended = started;
                        break;
                }
            }
        }

        Assert.True(guestBettors > 0, "no guest in the colours' totals");
        Assert.True(mostInRoom > 1, $"the room counted {mostInRoom}");
        Assert.True(betSent);
        Assert.Equal(1, betsTaken);

        // Who is in the room: the player first, then the guests, with money of theirs.
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Players, ["limit"] = 12, ["skip"] = 0 }));
        var room = (await ReceiveUntilAsync(socket, SunRongWire.Players))["ps"]!.AsArray();
        Assert.Equal(playerUid, room[0]!["uid"]!.GetValue<string>());
        Assert.True(room.Count > 1, room.ToJsonString());
        Assert.All(room.Skip(1), line =>
        {
            Assert.Contains(line!["uid"]!.GetValue<string>(), uids);
            Assert.True(line["m"]!.GetValue<long>() > 0);
            Assert.Matches("avatar[_-]?\\d+", line["a"]!.GetValue<string>());
        });

        // The day's top has racers, and only its answer does.
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.FetchTop, ["t"] = "BET" }));
        var top = (await ReceiveUntilAsync(socket, SunRongWire.FetchTop))["d"]!.AsArray();
        Assert.True(top.Count > 0, "no racer on the day's top");
        Assert.Equal(1, top[0]!["r"]!.GetValue<long>());

        // The guests talked: what the next table's history shows.
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.ChatHistory }));
        Assert.NotEmpty((await ReceiveUntilAsync(socket, SunRongWire.ChatHistory))["d"]!.AsArray());

        // 🔴 Not one row, nor one entry, of a guest: its money is the host's memory.
        var crowd = string.Join(',', names);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sunrong_bet WHERE player_id IN ({crowd})"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sunrong_round_player WHERE player_id IN ({crowd})"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sunrong_bet WHERE player_id = {player.PlayerId}"));
        string Entries(string owners) =>
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({owners}) AND t.reference_kind = {LedgerReferenceKind.SunRongRound}
            """;
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(Entries(crowd)));

        // The same question sees the player's own bet: it does look at the right rows.
        Assert.True(await host.Db.ScalarAsync<long>(Entries(playerUid)) > 0);
    }

    private static readonly IReadOnlyDictionary<string, string> SunRongSmallCrowd = new Dictionary<string, string>
    {
        [SunRongBotOptions.EnabledKey] = "true",
        [SunRongBotOptions.ChatEnabledKey] = "true",
        [SunRongBotOptions.VirtualTopEnabledKey] = "true",
        ["Crowd:Reserve"] = SmallCrowdNames.ToString(CultureInfo.InvariantCulture),
        ["Crowd:Uses:501:Seats:Size"] = "6",
        ["Crowd:Uses:501:Seats:StayMinutes"] = "20",
        ["Crowd:Uses:501:Guests:Size"] = "12",
        ["Crowd:Uses:501:Guests:StayMinutes"] = "20",
        ["Crowd:Uses:501:Racers:Size"] = "12",
    };

    /// <summary>
    /// A round that pops the jackpot (docs/THIET-KE-SUN-RONG.md §10): the wheel stops on the asked colour, the slot shows three of it only in
    /// the result, and the reader's own line carries its share (<c>jW</c>, inside <c>wm</c>) and the balance with it in — which only the
    /// settlement's commit can have written —, the meter back at its seed. The history of pops (1963) lists the round only once it ended.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_sun_rong_round_pops_the_jackpot_on_its_colour_and_pays_its_player(bool json)
    {
        await using var host = await SunRongHostAsync(settings: new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:501:Enabled"] = "true",
        });
        var player = await host.SignUpAsync(json ? "sunrong021" : "sunrong020", "sunrongpops1");
        await using var socket = await XGameAsync(host, player, json);
        await SunRongJoinAsync(socket);

        var sid = (await ReceiveScanningAsync(socket, SunRongWire.StartGame))["sessionId"]!.GetValue<long>();
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 10_000, ["eid"] = "PURPLE", ["sid"] = sid }));
        await ReceiveScanningAsync(socket, SunRongWire.Bet);
        Assert.True((await new SunRongJackpotAsker(host.Db.App).AskAsync(SunRongGame.GameId, (int)Gem.Purple, "admin:owner", null, Ct)).Stands);

        // The wheel stops on Purple, not where it would have; the round turns, and the pop waits for its end.
        var spin = await ReceiveScanningAsync(socket, SunRongWire.SlotMachineResult);
        Assert.Contains((int)spin["resultIndex"]!.GetValue<long>(), Wheel.SegmentsOf(Gem.Purple));
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.JackpotHistory, ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":501}""", (await ReceiveScanningAsync(socket, SunRongWire.JackpotHistory)).ToJsonString());

        var finish = await ReceiveScanningAsync(socket, SunRongWire.Finish);
        var pool = 10_000_000 + (10_000L * 100 / 10_000);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + 120_000 + pool, gold);
        Assert.Equal($$"""[{"uid":"{{player.PlayerId}}","wm":{{120_000 + pool}},"m":{{gold}},"jW":{{pool}}}]""", finish["wns"]!.ToJsonString());
        Assert.Equal(
            ("PURPLE", "PURPLE,PURPLE,PURPLE", true, 10_000_000L),
            (finish["result"]!.GetValue<string>(), finish["jackpotResultRaw"]!.GetValue<string>(), finish["jackpot"]!.GetValue<bool>(), finish["jackpotAmount"]!.GetValue<long>()));

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.JackpotHistory, ["limit"] = 5, ["skip"] = 0 }));
        var history = await ReceiveScanningAsync(socket, SunRongWire.JackpotHistory);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var pop = history["items"]![0]!;
        Assert.Equal((pool, sid, "PURPLE,PURPLE,PURPLE"), (pop["jackpotValue"]!.GetValue<long>(), pop["sid"]!.GetValue<long>(), pop["jackpotResult"]!.GetValue<string>()));
        Assert.Equal((pool, 10_000L), (pop["wns"]![0]!["wm"]!.GetValue<long>(), pop["wns"]![0]!["bA"]!.GetValue<long>()));
    }

    /// <summary>
    /// 🔴 M9 (docs/THIET-KE-SUN-RONG.md §12): the spin is told only once the close is COMMITTED. The test holds the round's row (FOR SHARE,
    /// as a bet does): the driver's close waits for it, past the close time, and nothing names a segment meanwhile — a ping sent at the
    /// end of the hold is answered before any spin. Released, the close commits and the spin follows, on the segment the round stored.
    /// </summary>
    [Fact]
    public async Task The_sun_rong_spin_is_told_only_once_the_close_is_committed()
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong007", "sunrongshow7");
        await using var socket = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(socket);
        var sid = (await ReceiveScanningAsync(socket, SunRongWire.StartGame))["sessionId"]!.GetValue<long>();
        var store = host.Services.GetRequiredKeyedService<ISunRongRoundStore>(SunRongGame.GameId);
        var round = (await store.ReadLatestRoundAsync(Ct))!;
        Assert.Equal(sid, round.Gn);

        await using (var connection = await host.Db.Admin.OpenConnectionAsync(Ct))
        {
            await using var hold = await connection.BeginTransactionAsync(Ct);
            await using (var share = new Npgsql.NpgsqlCommand($"SELECT id FROM game.sunrong_round WHERE id = {round.Id} FOR SHARE", connection, hold))
            {
                Assert.Equal(round.Id, await share.ExecuteScalarAsync(Ct));
            }

            // A second and a half past the close time on the database's clock: the driver has been trying to close since.
            while (await host.Db.ScalarAsync<bool>($"SELECT clock_timestamp() < closes_at + interval '1500 milliseconds' FROM game.sunrong_round WHERE id = {round.Id}"))
            {
                await Task.Delay(50, Ct);
            }

            Assert.Equal(SunRongRoundStatus.Open, (await store.ReadRoundAsync(round.Id, Ct))!.Status);
            await socket.SendAsync(Frame(7, "XGame", 77, 0));
            await hold.RollbackAsync(Ct);
        }

        while (await socket.ReceiveAsync() is var frame && frame.ToJsonString() != "[6,77]")
        {
            var body = frame[1]!.AsObject();
            Assert.NotEqual(SunRongWire.SlotMachineResult, body["cmd"]!.GetValue<long>());
            AssertTellsNoResult(body);
        }

        var spin = await ReceiveScanningAsync(socket, SunRongWire.SlotMachineResult);
        var closed = (await store.ReadRoundAsync(round.Id, Ct))!;
        Assert.NotNull(closed.Turn);
        Assert.Equal(closed.Turn!.Spin.Segment, spin["resultIndex"]!.GetValue<long>());
    }

    /// <summary>
    /// The owner's words for what is refused (docs/HOP-DONG-SUN-RONG.md §9), each with its wallet untouched: below the least stake, an
    /// unknown colour, another round's number, more than the wallet holds, a bet after the close.
    /// </summary>
    [Fact]
    public async Task Sun_rong_refuses_with_the_owners_words_and_takes_nothing()
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong002", "sunrongshow2");
        await using var socket = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(socket);
        var sid = (await ReceiveUntilAsync(socket, SunRongWire.StartGame))["sessionId"]!.GetValue<long>();

        Assert.Equal(SunRongMessages.BadStake, await SunRongRefusalAsync(socket, 500, "RED", sid));
        Assert.Equal(SunRongMessages.BadBet, await SunRongRefusalAsync(socket, 1_000, "ORANGE", sid));
        Assert.Equal(SunRongMessages.BadBet, await SunRongRefusalAsync(socket, 1_000, "RED", sid + 1));
        Assert.Equal(SunRongMessages.NoFunds, await SunRongRefusalAsync(socket, 50_000_000, "RED", sid));
        await ReceiveUntilAsync(socket, SunRongWire.SlotMachineResult);
        Assert.Equal(SunRongMessages.BettingClosed, await SunRongRefusalAsync(socket, 1_000, "RED", sid));

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// 🔴 A zone that joins while the wheel turns gets the turn — the spin told it to everybody — and NOT the slot's gems
    /// (<c>jackpotResultRaw: ""</c>), with how long the wheel has left; once the round ended, a table shows the gems.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_join_while_the_wheel_turns_gets_the_turn_but_not_the_gems()
    {
        await using var host = await SunRongHostAsync(spin: TimeSpan.FromSeconds(4));
        var watcher = await host.SignUpAsync("sunrong003", "sunrongshow3");
        var late = await host.SignUpAsync("sunrong004", "sunrongshow4");
        await using var first = await XGameAsync(host, watcher, json: true);
        await SunRongJoinAsync(first);
        var spin = await ReceiveUntilAsync(first, SunRongWire.SlotMachineResult);

        await using var second = await XGameAsync(host, late, json: false);
        var turning = await SunRongJoinAsync(second);

        Assert.Equal("RESULTING", turning["status"]!.GetValue<string>());
        Assert.Equal(spin["resultIndex"]!.GetValue<long>(), turning["resultIndex"]!.GetValue<long>());
        Assert.Equal(string.Empty, turning["jackpotResultRaw"]!.GetValue<string>());
        Assert.InRange(double.Parse(turning["second"]!.ToJsonString(), CultureInfo.InvariantCulture), 0.1, 5.0);

        // Once the round ended its gems are shown: as its own (ENDED), or as the last round's once the next one opened.
        var shown = (await ReceiveUntilAsync(second, SunRongWire.Finish))["jackpotResultRaw"]!.GetValue<string>();
        await using var third = await XGameAsync(host, late, json: true);
        var after = await SunRongJoinAsync(third);
        var gems = after["status"]!.GetValue<string>() == "ENDED" ? after["jackpotResultRaw"] : after["lastJackpotResultRaw"];
        Assert.Equal(shown, gems!.GetValue<string>());
        Assert.Equal(3, shown.Split(',').Length);
    }

    /// <summary>The game closed by its switch: the room all the same, then the maintenance words (the client has no maintenance screen).</summary>
    [Fact]
    public async Task A_sun_rong_join_with_the_game_closed_gets_the_room_and_the_maintenance_words()
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong005", "sunrongshow5");
        await using var socket = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(socket);
        await ReceiveUntilAsync(socket, SunRongWire.StartGame);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SunRongGame.GameId, open: false, "the tests", "maintenance", Ct));

        await using var again = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(again);

        Assert.Equal(SunRongMessages.Maintenance, (await ReceiveUntilAsync(again, 1))["mgs"]!.GetValue<string>());
    }

    /// <summary>
    /// A round refunded (frozen here as the database owner, as a drain with nobody to take the lease does; the driver refunds it): its
    /// bettor is told so with the balance it is back to (1964, kept through the table every zone then gets), and the next round opens.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_round_refunded_tells_its_bettor_its_balance()
    {
        await using var host = await SunRongHostAsync(betting: TimeSpan.FromSeconds(30));
        var player = await host.SignUpAsync("sunrong008", "sunrongshow8");
        await using var socket = await XGameAsync(host, player, json: true);
        var table = await SunRongJoinAsync(socket);
        Assert.Equal("BETTING", table["status"]!.GetValue<string>());
        var sid = table["sessionId"]!.GetValue<long>();
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 5_000, ["eid"] = "BLUE", ["sid"] = sid }));
        await ReceiveUntilAsync(socket, SunRongWire.Bet);

        Assert.Equal(1, await host.Db.ScalarAsync<int>(
            $"WITH f AS (UPDATE game.sunrong_round SET status = 5, closed_at = clock_timestamp() WHERE gn = {sid} AND status = 1 RETURNING 1) SELECT count(*)::int FROM f"));

        var refunded = await ReceiveUntilAsync(socket, SunRongWire.UpdateSessionInfo);
        Assert.Equal(SameText(JsonNode.Parse($$"""{"cmd":1964,"msg":"{{SunRongMessages.Voided}}","m":{{Grant}},"gid":501}""")!), SameText(refunded));
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(sid + 1, (await ReceiveUntilAsync(socket, SunRongWire.StartGame))["sessionId"]!.GetValue<long>());
    }

    /// <summary>
    /// The refund's words come after the room on every run (as Aviator's, SocketGatewayTests.Aviator.cs): a second zone of the bettor
    /// takes each turn on the narrator's own thread the moment it is queued, so a turn between two of its calls runs whenever it can.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_refunds_words_follow_its_room_whatever_turn_runs_in_between()
    {
        await using var host = await SunRongHostAsync(betting: TimeSpan.FromSeconds(30));
        var player = await host.SignUpAsync("sunrong022", "sunrongshow22");
        await using var socket = await XGameAsync(host, player, json: true);
        var sid = (await SunRongJoinAsync(socket))["sessionId"]!.GetValue<long>();
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 5_000, ["eid"] = "BLUE", ["sid"] = sid }));
        await ReceiveUntilAsync(socket, SunRongWire.Bet);

        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<SunRongNarrator>().Watch(player.PlayerId, "sunrongshow22", zone);
        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct));
        var since = zone.Frames.Count;
        Assert.Equal(SunRongWire.Subscribe, InlineZone.Cmd(zone.Frames[0]));

        Assert.Equal(1, await host.Db.ScalarAsync<int>(
            $"WITH f AS (UPDATE game.sunrong_round SET status = 5, closed_at = clock_timestamp() WHERE gn = {sid} AND status = 1 RETURNING 1) SELECT count(*)::int FROM f"));

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var frames = await zone.UntilAsync(seen => seen.Skip(since).Any(IsVoided), wait.Token);
        var told = InlineZone.AssertAfterTable(frames, since, SunRongWire.Subscribe, IsVoided);
        Assert.Equal(Grant, told[^1][1]!["m"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) =>
            InlineZone.Cmd(frame) == SunRongWire.UpdateSessionInfo && frame[1]!["msg"]?.GetValue<string>() == SunRongMessages.Voided;
    }

    /// <summary>
    /// A refund told while a stale zone's table is being read waits for the next table (see the Aviator test of the same name): the
    /// zone's 1950 held in its first store read, the round refunded and told meanwhile, then the held table goes alone and the next one
    /// brings the words with the balance.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_refund_told_while_a_stale_table_is_read_waits_for_the_next_table()
    {
        var hold = new StoreHold(nameof(ISunRongRoundStore.ReadLatestRoundSeenAsync));
        await using var host = await SunRongHostAsync(betting: TimeSpan.FromSeconds(30), hold: hold);
        var player = await host.SignUpAsync("sunrong023", "sunrongshow23");
        await using var socket = await XGameAsync(host, player, json: true);
        var sid = (await SunRongJoinAsync(socket))["sessionId"]!.GetValue<long>();
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 5_000, ["eid"] = "BLUE", ["sid"] = sid }));
        await ReceiveUntilAsync(socket, SunRongWire.Bet);

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<SunRongNarrator>().Watch(player.PlayerId, "sunrongshow23", zone);
        Task held;
        try
        {
            held = hold.Run(() => zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct)));
            await hold.Reached.WaitAsync(wait.Token);

            Assert.Equal(1, await host.Db.ScalarAsync<int>(
                $"WITH f AS (UPDATE game.sunrong_round SET status = 5, closed_at = clock_timestamp() WHERE gn = {sid} AND status = 1 RETURNING 1) SELECT count(*)::int FROM f"));

            // Refunded and committed: the narrator's next look tells it.
            while (await host.Db.ScalarAsync<int>($"SELECT status::int FROM game.sunrong_round WHERE gn = {sid}") != (int)SunRongRoundStatus.Voided)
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
        var told = InlineZone.AssertAfterNextTable(frames, SunRongWire.Subscribe, IsVoided);
        Assert.Equal(Grant, told[^1][1]!["m"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) =>
            InlineZone.Cmd(frame) == SunRongWire.UpdateSessionInfo && frame[1]!["msg"]?.GetValue<string>() == SunRongMessages.Voided;
    }

    /// <summary>
    /// The round a zone is owed its result line of (1956, kept through any table) is not in the soi cầu of a table read before that
    /// line goes: the client adds the round when the 1956 comes, unchecked (SDBViewController.ts:656), and a table replaces the soi cầu
    /// whole (:551-561), so the round shows once. Here the bettor's zone reads nothing while the round settles and its result is told
    /// (a deaf zone), then answers its 1950: the table without the round, then the 1956 with it.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_table_read_before_a_zones_own_result_line_leaves_the_round_to_that_line()
    {
        var heads = new StoreHold(nameof(ISunRongRoundStore.ReadLatestRoundSeenAsync));
        await using var host = await SunRongHostAsync(betting: SunRongShortBetting, result: TimeSpan.FromSeconds(30), hold: heads);
        var player = await host.SignUpAsync("sunrong024", "sunrongshow24");
        await using var socket = await XGameAsync(host, player, json: true);
        var sid = await SunRongBettingAsync(socket);
        var zone = new InlineZone(deaf: true);
        using var watcher = host.Services.GetRequiredService<SunRongNarrator>().Watch(player.PlayerId, "sunrongshow24", zone);
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 5_000, ["eid"] = "RED", ["sid"] = sid }));
        await ReceiveUntilAsync(socket, SunRongWire.Bet);

        // The result told: the socket's own zone has it; the step that told it is over two looks later (its loop: look, step, sleep).
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        Assert.Equal(sid, (await ReceiveUntilAsync(socket, SunRongWire.Finish))["sessionId"]!.GetValue<long>());
        var told = heads.HeadReads;
        await heads.UntilHeadReadsAsync(told + 2, wait.Token);

        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct)).WaitAsync(wait.Token);
        var frames = zone.Frames;
        Assert.Equal(SunRongWire.Subscribe, InlineZone.Cmd(frames[0]));
        var inTable = frames[0][1]!["htr"]!.AsArray().Count(row => row!["sessionId"]!.GetValue<long>() == sid);
        var after = frames.Skip(1).Count(frame => InlineZone.Cmd(frame) == SunRongWire.Finish && frame[1]!["sessionId"]!.GetValue<long>() == sid);
        Assert.False(inTable > 0 && after > 0, $"Round {sid} twice in the soi cầu: in the table's ({inTable}) and added by the 1956 after it ({after}).");
        Assert.Equal((0, 1), (inTable, after));
        var line = frames.Single(frame => InlineZone.Cmd(frame) == SunRongWire.Finish)[1]!["wns"]!.AsArray().Single()!;
        Assert.Equal(player.PlayerId.ToString(CultureInfo.InvariantCulture), line["uid"]!.GetValue<string>());
    }

    /// <summary>
    /// Once a zone's result line went out, its round is in the soi cầu of every later table: the 1956 added it, the table replaces the
    /// soi cầu whole and must keep it. Here the bettor's zone follows the telling turn by turn, takes its 1956, then answers a 1950 in
    /// the same rest: the round in the table.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_table_read_after_a_zones_own_result_line_went_out_keeps_the_round()
    {
        await using var host = await SunRongHostAsync(betting: SunRongShortBetting, result: TimeSpan.FromSeconds(30));
        var player = await host.SignUpAsync("sunrong025", "sunrongshow25");
        await using var socket = await XGameAsync(host, player, json: true);
        var sid = await SunRongBettingAsync(socket);
        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<SunRongNarrator>().Watch(player.PlayerId, "sunrongshow25", zone);
        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct));
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 5_000, ["eid"] = "RED", ["sid"] = sid }));
        await ReceiveUntilAsync(socket, SunRongWire.Bet);

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        await zone.UntilAsync(seen => seen.Any(IsOwnFinish), wait.Token);
        var since = zone.Frames.Count;

        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct)).WaitAsync(wait.Token);
        var table = zone.Frames.Skip(since).First(frame => InlineZone.Cmd(frame) == SunRongWire.Subscribe);
        Assert.True(
            table[1]!["htr"]!.AsArray().Any(row => row!["sessionId"]!.GetValue<long>() == sid),
            $"The table after the 1956 went out lost round {sid} from the soi cầu.");
        Assert.DoesNotContain(zone.Frames.Skip(since), IsOwnFinish);

        bool IsOwnFinish(JsonArray frame) => InlineZone.Cmd(frame) == SunRongWire.Finish && frame[1]!["sessionId"]!.GetValue<long>() == sid;
    }

    /// <summary>
    /// 🔴 Review round 1, finding 1 (CLAUDE.md rule 10): a bet whose COMMIT went through and whose answer was lost is retried with the
    /// SAME key — found taken, never applied again. The store here commits the first attempt and then says its outcome is unknown, as
    /// a COMMIT without an answer does: one Bet transaction, one bet row, the answer the total of the one chip.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_bet_whose_answer_was_lost_is_retried_with_its_own_key_and_taken_once()
    {
        await using var host = await SunRongHostAsync(betting: TimeSpan.FromSeconds(30), answerLost: true);
        var player = await host.SignUpAsync("sunrong011", "sunrongshow11");
        await using var socket = await XGameAsync(host, player, json: true);
        var table = await SunRongJoinAsync(socket);
        Assert.Equal("BETTING", table["status"]!.GetValue<string>());
        var sid = table["sessionId"]!.GetValue<long>();

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = 10_000, ["eid"] = "RED", ["sid"] = sid }));

        var taken = await ReceiveUntilAsync(socket, SunRongWire.Bet);
        Assert.Equal($$"""{"cmd":1952,"bs":[{"eid":"RED","b":10000}],"m":{{Grant - 10_000}},"gid":501}""", taken.ToJsonString());
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SunRongRound} AND kind = {(short)TransactionKind.Bet}"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.sunrong_bet"));
    }

    /// <summary>
    /// The jackpot's meter is taken when a round opens and once it settled, never while it turns (review round 2): the pool moved
    /// during a spin shows in no table of that spin, and in the result that follows it.
    /// </summary>
    [Fact]
    public async Task The_sun_rong_meter_never_moves_while_the_wheel_turns()
    {
        await using var host = await SunRongHostAsync(spin: TimeSpan.FromSeconds(4));
        var watcher = await host.SignUpAsync("sunrong012", "sunrongshow12");
        var late = await host.SignUpAsync("sunrong013", "sunrongshow13");
        await using var first = await XGameAsync(host, watcher, json: true);
        await SunRongJoinAsync(first);
        Assert.Equal(10_000_000, (await ReceiveUntilAsync(first, SunRongWire.StartGame))["jackpotAmount"]!.GetValue<long>());
        await ReceiveUntilAsync(first, SunRongWire.SlotMachineResult);

        Assert.Equal(1, await host.Db.ScalarAsync<int>(
            "WITH m AS (UPDATE game.jackpot_pool SET amount = 77000000 WHERE game_id = 501 RETURNING 1) SELECT count(*)::int FROM m"));
        await using var second = await XGameAsync(host, late, json: true);
        var turning = await SunRongJoinAsync(second);

        Assert.Equal("RESULTING", turning["status"]!.GetValue<string>());
        Assert.Equal(10_000_000, turning["jackpotAmount"]!.GetValue<long>());
        Assert.Equal(77_000_000, (await ReceiveUntilAsync(first, SunRongWire.Finish))["jackpotAmount"]!.GetValue<long>());
    }

    /// <summary>The room's count (1967) is told to those in it when it changes.</summary>
    [Fact]
    public async Task Sun_rong_tells_the_room_how_many_are_in_it()
    {
        await using var host = await SunRongHostAsync();
        var first = await host.SignUpAsync("sunrong009", "sunrongshow9");
        var second = await host.SignUpAsync("sunrong010", "sunrongshow10");
        await using var one = await XGameAsync(host, first, json: true);
        await SunRongJoinAsync(one);
        await using var two = await XGameAsync(host, second, json: false);
        await SunRongJoinAsync(two);

        await ReceiveScanningAsync(one, SunRongWire.UserCount, count => count["uC"]!.GetValue<long>() == 2);
    }

    /// <summary>
    /// Part B3, gate C5 on a Dual game: a Sun Rồng line of a person whose chat the admin closed is refused in the Dual error frame with the
    /// owner's words, and kept nowhere — the room's history holds nothing of it.
    /// </summary>
    [Fact]
    public async Task A_sun_rong_line_of_a_person_whose_chat_is_closed_is_refused_and_kept_nowhere()
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong009", "sunrongshow9");
        await using var socket = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(socket);
        await using (var mute = host.Db.Admin.CreateCommand(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({player.PlayerId}, 3, NULL, NULL, 'kiểm tra', 1)"))
        {
            Assert.Equal(1, await mute.ExecuteNonQueryAsync(Ct));
        }

        await host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>().ReadAsync(Ct);
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Chat, ["mgs"] = "xin chào" }));
        Assert.Equal(Platform.Core.Identity.IdentityMessages.ChatBanned, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.ChatHistory }));
        Assert.DoesNotContain("xin chào", (await ReceiveUntilAsync(socket, SunRongWire.ChatHistory))["d"]!.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>The room's other requests, each answered as the client reads it: chat and its history, who is in the room, the ranking, the jackpot's history.</summary>
    [Fact]
    public async Task Sun_rong_answers_the_rooms_other_requests()
    {
        await using var host = await SunRongHostAsync();
        var player = await host.SignUpAsync("sunrong006", "sunrongshow6");
        await using var socket = await XGameAsync(host, player, json: true);
        await SunRongJoinAsync(socket);

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Chat, ["mgs"] = "xin chào" }));
        Assert.Equal("""{"cmd":1958,"dn":"sunrongshow6","mgs":"xin chào","gid":501}""", SameText(await ReceiveUntilAsync(socket, SunRongWire.Chat)));
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.ChatHistory }));
        Assert.Equal("""[{"dn":"sunrongshow6","mgs":"xin chào"}]""", SameText((await ReceiveUntilAsync(socket, SunRongWire.ChatHistory))["d"]!));

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Players, ["limit"] = 12, ["skip"] = 0 }));
        var people = (await ReceiveUntilAsync(socket, SunRongWire.Players))["ps"]!.AsArray();
        var me = Assert.Single(people)!;
        Assert.Equal((player.PlayerId.ToString(CultureInfo.InvariantCulture), Grant), (me["uid"]!.GetValue<string>(), me["m"]!.GetValue<long>()));
        Assert.Matches("avatar[_-]?\\d+", me["a"]!.GetValue<string>());

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.FetchTop, ["t"] = "BET" }));
        Assert.Equal("""{"cmd":1960,"t":"BET","d":[],"gid":501}""", (await ReceiveUntilAsync(socket, SunRongWire.FetchTop)).ToJsonString());

        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.JackpotHistory, ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":501}""", (await ReceiveUntilAsync(socket, SunRongWire.JackpotHistory)).ToJsonString());

        // 1951: the zone leaves and nothing answers it; the socket goes on (its ping is answered).
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Unsubscribe }));
        await socket.SendAsync(Frame(7, "XGame", 3, 0));
        while (await socket.ReceiveAsync() is var frame && frame.ToJsonString() != "[6,3]")
        {
            Assert.NotEqual(SunRongWire.Unsubscribe, frame[1]!["cmd"]?.GetValue<long>());
        }
    }

    /// <param name="answerLost">The first bet's COMMIT goes through and its answer is lost (<see cref="SunRongAnswerLostOnce"/>).</param>
    /// <param name="settings">The host's settings over the defaults: the lab gate and the jackpot's switch.</param>
    private async Task<GameHostOverDatabase> SunRongHostAsync(
        TimeSpan? spin = null,
        TimeSpan? betting = null,
        bool answerLost = false,
        IReadOnlyDictionary<string, string>? settings = null,
        TimeSpan? result = null,
        StoreHold? hold = null)
    {
        var quick = QuickSunRongRounds.Schedule;
        var options = QuickSunRongRounds with { Schedule = new RoundSchedule(betting ?? quick.Betting, result ?? quick.Result, spin ?? quick.Spin) };
        var host = await HostAsync(settings: settings, services: services =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            services.AddKeyedSingleton(SunRongGame.GameId, options);
            services.AddKeyedSingleton<IRandomSource>(SunRongGame.GameId, (_, _) => new SunRongDriverTests.WheelOn(SunRongRedSegment));
            if (answerLost)
            {
                services.AddKeyedSingleton<ISunRongRoundStore>(SunRongGame.GameId, (provider, _) => new SunRongAnswerLostOnce(new SunRongRoundStore(
                    provider.GetRequiredService<NpgsqlDataSource>(),
                    provider.GetRequiredService<PostgresLedger>(),
                    provider.GetRequiredService<TimeProvider>(),
                    SunRongGame.GameId)));
            }

            hold?.Wrap<ISunRongRoundStore>(services, SunRongGame.GameId);
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SunRongGame.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    private static JsonArray SunRongFrame(JsonObject body) => Frame(6, "XGame", SunRongWire.Plugin, body);

    /// <summary>
    /// Betting long enough for a join and a bet in the first round, short enough for its end to come within a test: the first round opens
    /// with the game, before a socket logs in.
    /// </summary>
    private static readonly TimeSpan SunRongShortBetting = TimeSpan.FromSeconds(8);

    /// <summary>1950 answered while the first round takes bets: its number.</summary>
    private static async Task<long> SunRongBettingAsync(TestSocket socket)
    {
        var table = await SunRongJoinAsync(socket);
        Assert.Equal("BETTING", table["status"]!.GetValue<string>());
        return table["sessionId"]!.GetValue<long>();
    }

    /// <summary>1950: answered with the room (1950), returned.</summary>
    private static Task<JsonObject> SunRongJoinAsync(TestSocket socket) =>
        SunRongJoinedAsync(socket, socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Subscribe })));

    private static async Task<JsonObject> SunRongJoinedAsync(TestSocket socket, Task sent)
    {
        await sent;
        return await ReceiveUntilAsync(socket, SunRongWire.Subscribe);
    }

    private static async Task<string> SunRongRefusalAsync(TestSocket socket, long amount, string colour, long sid)
    {
        await socket.SendAsync(SunRongFrame(new JsonObject { ["cmd"] = SunRongWire.Bet, ["b"] = amount, ["eid"] = colour, ["sid"] = sid }));
        while (true)
        {
            var frame = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            Assert.NotEqual(SunRongWire.Bet, frame["cmd"]!.GetValue<long>());
            if (frame["cmd"]!.GetValue<long>() == 1)
            {
                return frame["mgs"]!.GetValue<string>();
            }
        }
    }

    /// <summary>
    /// The next frame of <paramref name="cmd"/> (that <paramref name="matches"/>), every frame before it scanned: 🔴 a segment travels only
    /// in the spin (1962) and a table, the slot's gems only in the result (1956) and a table (docs/THIET-KE-SUN-RONG.md §7.3) — a table
    /// is read from the round as committed, which the test of a held close below holds to it.
    /// </summary>
    private static async Task<JsonObject> ReceiveScanningAsync(TestSocket socket, long cmd, Func<JsonObject, bool>? matches = null)
    {
        for (var frames = 0; frames < 500; frames++)
        {
            var body = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            AssertTellsNoResult(body);
            if (body["cmd"]!.GetValue<long>() == cmd && (matches is null || matches(body)))
            {
                return body;
            }
        }

        throw new InvalidOperationException($"No frame of cmd {cmd}.");
    }

    private static void AssertTellsNoResult(JsonObject body)
    {
        var kind = body["cmd"]!.GetValue<long>();
        if (kind is not (SunRongWire.SlotMachineResult or SunRongWire.Subscribe))
        {
            Assert.False(body.ContainsKey("resultIndex"), $"A frame that is no spin names a segment: {body.ToJsonString()}");
        }

        if (kind is not (SunRongWire.Finish or SunRongWire.Subscribe))
        {
            Assert.False(body.ContainsKey("jackpotResultRaw"), $"A frame that is no result shows gems: {body.ToJsonString()}");
        }
    }

    /// <summary>
    /// The real store, but the first bet's answer is lost after its COMMIT: the outcome of that attempt is unknown to the host, as when
    /// a COMMIT goes through and the connection drops before its answer (PostgresLedger: CommitUnanswered).
    /// </summary>
    private sealed class SunRongAnswerLostOnce(ISunRongRoundStore inner) : ISunRongRoundStore
    {
        private int _lost;

        public short GameId => inner.GameId;

        public async Task<SunRongBetOutcome> PlaceBetAsync(SunRongBetRequest request, CancellationToken cancellationToken)
        {
            var outcome = await inner.PlaceBetAsync(request, cancellationToken);
            if (Interlocked.Exchange(ref _lost, 1) == 0)
            {
                // Only a bet that went in loses its answer: a refused first attempt would prove nothing (review round 2, finding 5).
                if (outcome is not { Taken: true, AlreadyTaken: false })
                {
                    throw new InvalidOperationException($"The first attempt was not taken ({outcome.Refusal}): the test proves nothing.");
                }

                var key = IdempotencyKey.From($"sr:bet:{request.RoundId}:{request.PlayerId}:{request.RequestId:N}");
                throw new LedgerOutcomeUnknownException(key, new TimeoutException("The COMMIT went through; its answer was lost."));
            }

            return outcome;
        }

        public Task<SunRongLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);

        public Task<bool> RenewLeaseAsync(SunRongLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.RenewLeaseAsync(lease, lifetime, cancellationToken);

        public Task<bool> OfferLeaseAsync(SunRongLease lease, CancellationToken cancellationToken) => inner.OfferLeaseAsync(lease, cancellationToken);

        public Task<SunRongRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) => inner.ReadLatestRoundAsync(cancellationToken);

        public Task<SunRongRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken) => inner.ReadLatestRoundSeenAsync(cancellationToken);

        public Task<SunRongRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => inner.ReadRoundAsync(roundId, cancellationToken);

        public Task<SunRongStanding> ReadStandingAsync(CancellationToken cancellationToken) => inner.ReadStandingAsync(cancellationToken);

        public Task<SunRongRoundRecord?> OpenAsync(SunRongLease lease, RoundSchedule schedule, long minimumStake, long maximumStake, CancellationToken cancellationToken) =>
            inner.OpenAsync(lease, schedule, minimumStake, maximumStake, cancellationToken);

        public Task<SunRongClose> CloseAsync(SunRongLease lease, long roundId, Spin drawn, RoundSchedule schedule, JackpotClose? jackpot, CancellationToken cancellationToken) =>
            inner.CloseAsync(lease, roundId, drawn, schedule, jackpot, cancellationToken);

        public Task<bool> FreezeForVoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) => inner.FreezeForVoidAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeMissedCloseAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) => inner.FreezeMissedCloseAsync(lease, roundId, cancellationToken);

        public Task<bool> SettleAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) => inner.SettleAsync(lease, roundId, cancellationToken);

        public Task<bool> VoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) => inner.VoidAsync(lease, roundId, cancellationToken);

        public Task<IReadOnlyDictionary<int, long>> ReadPlayerStakesAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
            inner.ReadPlayerStakesAsync(roundId, playerId, cancellationToken);

        public Task<SunRongTableMoney> ReadTableMoneyAsync(long roundId, CancellationToken cancellationToken) => inner.ReadTableMoneyAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<SunRongPosition>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken) => inner.ReadPositionsAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) => inner.ReadRoundBetsAsync(roundId, cancellationToken);
    }

    private static string SameText(JsonNode node) => JsonNode.Parse(node.ToJsonString())!.ToJsonString(new System.Text.Json.JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
