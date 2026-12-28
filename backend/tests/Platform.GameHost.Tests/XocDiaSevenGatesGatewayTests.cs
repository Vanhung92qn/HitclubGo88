using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.XocDia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B Xóc Đĩa (2009, seven gates; docs/cong/go88/HOP-DONG-XOC-DIA.md §18) end to end: the real game host of a Hitclub
/// portal on an in-memory server and a database of its own, the card socket <c>/ws/card</c> with the <c>jwt</c> subprotocol in JSON
/// text as the client opens it, the frames as the client reads them. The lobby lists the ten rooms — six tables of nine seats, the
/// four house rooms — under the client's gid 9 and rooms of 2009; a closed game refuses them, and a room of gid 9's range is none of this wire; a join is shown the table and its
/// people; a round takes bets on the seven gates — one chip (900) and a rebet (909) —, pays them by uid (907) and to the coin in the
/// database, the ledger unmoved in all; a rebet the gold cannot cover whole writes no gate; closing the game tells the seated 910.
/// The coins are the admin's set-cầu (sign-up closed, the lab gate), so the payouts are known before the round closes.
/// </summary>
public sealed partial class XocDiaSevenGatesGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;
    private const int ClientGid = 9;

    /// <summary>About ten seconds a round: 1 s shaking, 4 s betting, 0.5 s locked, 1 s revealing, 3 s finish (the bowl open).</summary>
    private static readonly XocDiaSevenGatesOptions Short = XocDiaSevenGatesOptions.For(XocDiaSevenGatesHosting.Version) with
    {
        Schedule = new RoundSchedule(
            shaking: TimeSpan.FromSeconds(1),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            revealing: TimeSpan.FromSeconds(1),
            finish: TimeSpan.FromSeconds(3)),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static long Room(int table) => HouseRoomId.Of(XocDiaVariants.SevenGatesGameId, table);

    [Fact]
    public async Task A_closed_game_lists_no_table_and_refuses_its_rooms_and_a_room_of_gid_9s_range_is_none_of_this_wire()
    {
        // As V585 brought it in: closed.
        await using var host = await HostAsync(open: false);
        await using var client = await host.CardAsync(await host.SignUpAsync("xdseven01", "xdsevenshow1"));

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject()));
        Assert.Empty((await client.NextAsync(TableWire.TableList))["rs"]!.AsArray());

        await client.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject()));
        Assert.Equal(TableWords.GameClosed, (string)(await client.NextAsync(TableWire.QuickPlay))["mgs"]!);

        await client.SendAsync(ClientFrames.Join(Room(1)));
        var refused = await client.AnswerAsync(TableWire.JoinRoomResponse);
        Assert.Equal((false, TableWords.GameClosed), ((bool)refused[1]!, (string)refused[4]!));

        // The same table in gid 9's range — the client's gid, not the game's — is no room of this wire: 2009's rooms are of its own range.
        await client.SendAsync(ClientFrames.Join(HouseRoomId.Of(ClientGid, 1)));
        refused = await client.AnswerAsync(TableWire.JoinRoomResponse);
        Assert.Equal((false, HouseFrames.NoSuchRoom), ((bool)refused[1]!, (string)refused[4]!));
    }

    [Fact]
    public async Task The_lobby_lists_the_tables_under_gid_9_and_a_join_is_shown_the_table_and_its_people()
    {
        await using var host = await HostAsync(open: true);
        var first = await host.SignUpAsync("xdseven02", "xdsevenshow2");
        var second = await host.SignUpAsync("xdseven03", "xdsevenshow3");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(second.PlayerId, 37, Ct));
        await using var a = await host.CardAsync(first);

        // 300: the ten rooms, each a row of the client's gid 9 and a room of 2009: the six tables of nine seats, their least money ten
        // times the stake; the four house rooms, the client's "bàn chung", no least money (the rows the client paints, Rooms.cs).
        await a.SendAsync(Lobby(TableWire.TableList, new JsonObject()));
        var rows = (await a.NextAsync(TableWire.TableList))["rs"]!.AsArray();
        Assert.Equal(XocDiaSevenGatesWire.Rooms, rows.Count);
        for (var table = 0; table < XocDiaSevenGatesWire.FirstHouseRoom; table++)
        {
            var row = rows[table]!;
            var stake = Short.Of(table).Stake;
            Assert.Equal(
                ((long)ClientGid, Room(table), stake, XocDiaSevenGatesWire.TableSeats, 10 * stake, false),
                ((long)row["gid"]!, (long)row["rid"]!, (long)row["b"]!, (long)row["Mu"]!, (long)row["mM"]!, (bool)row["hpwd"]!));
        }

        // 307: the highest table the gold covers; 308: the table of the stake asked — or the words of a stake no table has.
        await a.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject()));
        var quick = (await a.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal((Room(5), (long)ClientGid, Short.Of(5).Stake), ((long)quick["rid"]!, (long)quick["gid"]!, (long)quick["b"]!));
        await a.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["b"] = Short.Of(0).Stake, ["Mu"] = 9, ["pwd"] = "", ["iJ"] = true }));
        Assert.Equal(Room(0), (long)(await a.NextAsync(TableWire.CreateTable))["ri"]!["rid"]!);
        // 1,000 is the house rooms' stake too: the answer is the table of 1,000, never a house room.
        await a.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["b"] = 1_000, ["Mu"] = 9, ["pwd"] = "", ["iJ"] = true }));
        var created = (await a.NextAsync(TableWire.CreateTable))["ri"]!;
        Assert.Equal((Room(1), XocDiaSevenGatesWire.TableSeats), ((long)created["rid"]!, (long)created["Mu"]!));
        await a.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["b"] = 2_000, ["Mu"] = 50, ["pwd"] = "", ["iJ"] = true }));
        Assert.Equal(TableWords.StakeNotOpen, (string)(await a.NextAsync(TableWire.CreateTable))["mgs"]!);

        // The join: the table's 202 — seven gates, the table's chips, its stake, the player first in its list with its name and avatar.
        var room = Room(1);
        var shown = await a.JoinAsync(room);
        Assert.Equal((XocDiaSevenGatesWire.TableSeats, 1_000L, 1L), ((long)shown["Mu"]!, (long)shown["b"]!, (long)shown["tTU"]!));
        Assert.Null(shown["md5"]);
        Assert.Equal(XocDiaSevenGatesWire.Gates, shown["ets"]!.AsArray().Count);
        Assert.Equal([1_000L, 5_000, 10_000, 50_000, 100_000], shown["coins"]!.AsArray().Select(chip => (long)chip!));
        var self = shown["ps"]![0]!;
        Assert.Equal((Uid(first), first.DisplayName), ((string)self["uid"]!, (string)self["dn"]!));
        Assert.Equal(Avatars.NameFor(first.PlayerId), (string)self["a"]!);
        // The soi cầu in booleans (true an even result), the white coins beside it.
        Assert.All(shown["tr"]!.AsArray(), result => Assert.True(result!.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False));
        Assert.Equal(shown["tr"]!.AsArray().Count, shown["trd"]!.AsArray().Count);
        if ((long)shown["gS"]! == (long)XocDiaSevenGatesPhase.Betting)
        {
            Assert.Null(shown["rsB"]);
        }

        // The second comes in: the first is told it (200, or a snapshot that lists it) and how many are in the room (206, or a snapshot's tTU).
        await using var b = await host.CardAsync(second);
        var secondShown = await b.JoinAsync(room);
        Assert.Equal((Uid(second), "Avatar36"), ((string)secondShown["ps"]![0]!["uid"]!, (string)secondShown["ps"]![0]!["a"]!));
        var told = await a.NextAsync((cmd, body) =>
            (cmd == TableWire.SeatChange && (long)body["t"]! == 1 && (string)body["p"]!["uid"]! == Uid(second))
            || (cmd == TableWire.Snapshot && Lists(body, second)));
        var arrived = told["p"] ?? told["ps"]!.AsArray().Single(person => (string)person!["uid"]! == Uid(second));
        Assert.Equal("Avatar36", (string)arrived!["a"]!);
        await a.NextAsync((cmd, body) => cmd is XocDiaSevenGatesWire.PeopleChanged or TableWire.Snapshot && (long)body["tTU"]! == 2);

        // 915: the room's people, the asker first, and how many.
        await a.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.PlayerList, new JsonObject { ["pS"] = 50, ["pI"] = 0 }));
        var people = await a.NextAsync(XocDiaSevenGatesWire.PlayerList);
        Assert.Equal(2L, (long)people["tC"]!);
        Assert.Equal(
            [Uid(first), Uid(second)],
            people["ps"]!.AsArray().Select(person => (string)person!["uid"]!));
        Assert.Equal((second.DisplayName, "Avatar36"), ((string)people["ps"]![1]!["dn"]!, (string)people["ps"]![1]!["a"]!));

        // 102: a line written at the table is told to the table, under its writer's name (dn, the chat log's).
        await a.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = "chào bàn" }));
        var line = await b.NextAsync(TableWire.Chat, body => (string)body["uid"]! == Uid(first));
        Assert.Equal(("chào bàn", first.DisplayName), ((string)line["mgs"]!, (string)line["dn"]!));

        // The second leaves: answered, and the first is told it left and how many are left.
        await b.SendAsync(ClientFrames.Leave(room));
        Assert.True((bool)(await b.AnswerAsync(TableWire.LeaveRoomResponse))[1]!);
        await a.NextAsync(TableWire.SeatChange, body => (long)body["t"]! == 2 && (string)body["p"]!["uid"]! == Uid(second));
        await a.NextAsync(XocDiaSevenGatesWire.PeopleChanged, body => (long)body["tTU"]! == 1);
    }

    [Fact]
    public async Task A_round_takes_a_chip_and_a_rebet_on_the_seven_gates_pays_sap_doi_by_uid_to_the_coin_and_closing_tells_910()
    {
        await using var host = await HostAsync(open: true);
        var bettor = await host.SignUpAsync("xdseven04", "xdsevenshow4");
        var rebettor = await host.SignUpAsync("xdseven05", "xdsevenshow5");
        var midRound = await host.SignUpAsync("xdseven06", "xdsevenshow6");
        var late = await host.SignUpAsync("xdseven07", "xdsevenshow7");
        await using var a = await host.CardAsync(bettor);
        await using var b = await host.CardAsync(rebettor);
        await using var c = await host.CardAsync(midRound);
        await using var d = await host.CardAsync(late);
        var room = Room(1);
        await a.JoinAsync(room);
        await b.JoinAsync(room);
        var sinceJoined = b.Count;
        var coins = await CoinsAsync(host.Db);

        // A round both watch from its start: the client shakes, then counts the betting down.
        await a.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);

        // 900, one chip each: Sấp Đôi (eid 6, the seventh gate) and Chẵn, 1,000 each.
        await a.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.SelfBet, new JsonObject { ["eid"] = 6, ["v"] = 1_000 }));
        Assert.Equal(
            $$"""{"cmd":900,"eid":6,"b":1000,"m":{{Grant - 1_000}},"teb":0}""",
            (await a.NextAsync(XocDiaSevenGatesWire.SelfBet)).ToJsonString());
        await a.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = 1_000 }));
        Assert.Equal(
            $$"""{"cmd":900,"eid":2,"b":1000,"m":{{Grant - 2_000}},"teb":0}""",
            (await a.NextAsync(XocDiaSevenGatesWire.SelfBet)).ToJsonString());

        // 909, "đặt lại": two gates in one request, answered as one.
        await b.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.Rebet, new JsonObject
        {
            ["b"] = new JsonArray(new JsonObject { ["eid"] = 0, ["v"] = 1_000 }, new JsonObject { ["eid"] = 5, ["v"] = 2_000 }),
        }));
        Assert.Equal(
            $$"""{"cmd":909,"m":{{Grant - 3_000}},"ets":[{"eid":0,"b":1000,"teb":0},{"eid":5,"b":2000,"teb":0}]}""",
            (await b.NextAsync(XocDiaSevenGatesWire.Rebet)).ToJsonString());

        // The admin's set-cầu for this round: 2 white — Chẵn and Sấp Đôi win, 4 Đỏ and Lẻ lose.
        await SetCoinsAsync(host.Db, table: 1, 1, 1, 0, 0);

        // A socket that joins while bets are taken is shown what each holds, and no bowl.
        var whileBetting = await c.JoinAsync(room);
        Assert.Equal((long)XocDiaSevenGatesPhase.Betting, (long)whileBetting["gS"]!);
        Assert.Null(whileBetting["rsB"]);

        // 901: the rebettor is told the bettor's chips by uid — in one 901 or two, as the beats fall —, never its name. A beat may
        // fall before the rebettor's own 909 is answered, and that 901 was read past while the answer was awaited: every 901 since
        // the joins counts.
        bool NamesBettor(JsonObject body) => body["ps"]!.AsArray().Any(player => (string)player!["uid"]! == Uid(bettor));
        var held = new Dictionary<long, long>();
        JsonObject others;
        while (true)
        {
            var told = b.Since(sinceJoined, XocDiaSevenGatesWire.OthersBet).Where(NamesBettor).ToList();
            held.Clear();
            foreach (var row in told.Select(body => body["ps"]!.AsArray().Single(player => (string)player!["uid"]! == Uid(bettor))!))
            {
                Assert.Null(row["dn"]);
                foreach (var stake in row["b"]!.AsArray())
                {
                    held[(long)stake!["eid"]!] = (long)stake["v"]!;
                }
            }

            if (held.Count >= 2)
            {
                others = told[^1];
                break;
            }

            await b.NextAsync(XocDiaSevenGatesWire.OthersBet, NamesBettor);
        }

        Assert.Equal(new Dictionary<long, long> { [2] = 1_000, [6] = 1_000 }, held);
        Assert.Equal(XocDiaSevenGatesWire.Gates, others["ets"]!.AsArray().Count);

        // 907, once: the result, each player of the round by uid with its gold and what came back (the stake in), every winning gate.
        var finish = await a.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(15));
        Assert.Equal(2L, (long)finish["rt"]!);
        Assert.Equal("""[{"eid":2},{"eid":6}]""", finish["ew"]!.ToJsonString());
        var paid = finish["ps"]!.AsArray().ToDictionary(payee => (string)payee!["uid"]!, payee => ((long)payee!["m"]!, (long)payee["wm"]!));
        Assert.Equal((Grant - 2_000 + 2_640 + 1_980, 2_640L + 1_980), paid[Uid(bettor)]);
        Assert.Equal((Grant - 3_000, 0L), paid[Uid(rebettor)]);
        Assert.All(finish["ps"]!.AsArray(), payee => Assert.Null(payee!["dn"]));

        // A socket that joins while the bowl is open is shown it — and the result at the end of the soi cầu.
        var opened = await d.JoinAsync(room);
        Assert.Equal(2L, (long)opened["rsB"]!);
        Assert.True((bool)opened["tr"]!.AsArray()[^1]!);
        Assert.Equal(2L, (long)opened["trd"]!.AsArray()[^1]!);

        // The database: the round's bets and its positions, every wallet to the coin; no coin made or lost; the ledger reconciles.
        Assert.Equal(Grant - 2_000 + 2_640 + 1_980, await host.BalanceAsync(bettor.PlayerId));
        Assert.Equal(Grant - 3_000, await host.BalanceAsync(rebettor.PlayerId));
        // The one round anybody bet on: a round of the table's own draw may show the same four coins.
        var round = $"(SELECT id FROM game.xocdia_round AS r WHERE game_id = {XocDiaVariants.SevenGatesGameId} AND room = 1 AND coin1 = 1 AND coin2 = 1 AND coin3 = 0 AND coin4 = 0 AND status = 3 "
            + "AND EXISTS (SELECT FROM game.xocdia_bet AS placed WHERE placed.round_id = r.id))";
        var letters = $"(VALUES ({bettor.PlayerId}, 'A'), ({rebettor.PlayerId}, 'B')) AS l(id, letter)";
        Assert.Equal("A:2:1000 A:6:1000 B:0:1000 B:5:2000", await host.Db.ScalarAsync<string>(
            $"SELECT string_agg(format('%s:%s:%s', l.letter, b.gate, b.amount), ' ' ORDER BY l.letter, b.gate) FROM game.xocdia_bet AS b JOIN {letters} ON l.id = b.player_id WHERE b.round_id = {round}"));
        Assert.Equal("A:2000:4620 B:3000:0", await host.Db.ScalarAsync<string>(
            $"SELECT string_agg(format('%s:%s:%s', l.letter, p.stake, p.returned), ' ' ORDER BY l.letter) FROM game.xocdia_round_player AS p JOIN {letters} ON l.id = p.player_id WHERE p.round_id = {round}"));
        Assert.Equal(coins, await CoinsAsync(host.Db));
        await LedgerProbe.AssertReconciledAsync(host.Db, (await LedgerProbe.SnapshotAsync(host.Db, Ct)).Transactions, Ct);

        // The operator closes the game: the seated are told the table is closing — 910, the generation-B client's own, never a
        // GLOBAL_MESSAGE (7).
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaVariants.SevenGatesGameId, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal("""{"cmd":910}""", (await a.NextAsync(XocDiaSevenGatesWire.TableClosed, within: TimeSpan.FromSeconds(30))).ToJsonString());
        Assert.Empty(a.Of(7));
    }

    [Fact]
    public async Task A_rebet_the_gold_cannot_cover_whole_is_refused_whole_and_writes_no_gate()
    {
        await using var host = await HostAsync(open: true, grant: 3_000);
        var player = await host.SignUpAsync("xdseven08", "xdsevenshow8");
        await using var client = await host.CardAsync(player);
        // The table of 100: its least money, 1,000, is what 3,000 covers (the table of 1,000 asks 10,000).
        var room = Room(0);
        await client.JoinAsync(room);
        await client.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);

        // 4,000 asked of 3,000: refused whole — the first gate, which 3,000 covers alone, is not written either.
        await client.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.Rebet, Rebet((2, 2_000), (5, 2_000))));
        Assert.Equal(XocDiaMessages.InsufficientFunds, (string)(await client.NextAsync(TableWire.Error))["mgs"]!);
        Assert.Equal(0L, await BetsAsync(host.Db, player));
        Assert.Equal(3_000L, await host.BalanceAsync(player.PlayerId));

        // What the client never sends: a gate twice, a gate there is not, nothing, nothing added. Refused, nothing written.
        foreach (var never in new[] { Rebet((2, 1_000), (2, 1_000)), Rebet((7, 1_000)), Rebet(), Rebet((2, 0)) })
        {
            await client.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.Rebet, never));
            Assert.Equal(XocDiaMessages.InvalidBet, (string)(await client.NextAsync(TableWire.Error))["mgs"]!);
        }

        Assert.Equal(0L, await BetsAsync(host.Db, player));

        // 2,000 of 3,000, Sấp Đôi among it: taken whole, one 909.
        await client.SendAsync(ClientFrames.Room(room, XocDiaSevenGatesWire.Rebet, Rebet((2, 1_000), (6, 1_000))));
        Assert.Equal(
            """{"cmd":909,"m":1000,"ets":[{"eid":2,"b":1000,"teb":0},{"eid":6,"b":1000,"teb":0}]}""",
            (await client.NextAsync(XocDiaSevenGatesWire.Rebet)).ToJsonString());
        Assert.Equal(2L, await BetsAsync(host.Db, player));
        Assert.Equal(1_000L, await host.BalanceAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_line_of_a_writer_seated_elsewhere_is_told_under_the_name_the_database_holds_and_without_one_when_that_read_fails()
    {
        await using var host = await HostAsync(open: true);
        var reader = await host.SignUpAsync("xdseven09", "xdsevenshow9");
        var away = await host.SignUpAsync("xdseven10", "xdsevenshw10");
        var unread = await host.SignUpAsync("xdseven11", "xdsevenshw11");
        await using var client = await host.CardAsync(reader);
        var room = Room(1);
        await client.JoinAsync(room);

        // A line another host's player wrote — the chat is the database's —: its writer is named by one read of the players.
        await PostAsync(host.Db, table: 1, away, "từ bàn khác");
        var told = await client.NextAsync(TableWire.Chat, body => (string)body["uid"]! == Uid(away), within: TimeSpan.FromSeconds(15));
        Assert.Equal(("từ bàn khác", away.DisplayName), ((string)told["mgs"]!, (string)told["dn"]!));
        Assert.Equal(1, host.Names.Reads);

        // That read failing: the line is told all the same, under no name.
        host.Names.Fail = true;
        await PostAsync(host.Db, table: 1, unread, "không tên");
        told = await client.NextAsync(TableWire.Chat, body => (string)body["uid"]! == Uid(unread), within: TimeSpan.FromSeconds(15));
        Assert.Equal(("không tên", ""), ((string)told["mgs"]!, (string)told["dn"]!));
        Assert.Equal(2, host.Names.Reads);
    }

    private static async Task PostAsync(TestDatabase db, int table, SignedIn writer, string line)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES ({XocDiaVariants.SevenGatesGameId}, {table}, {writer.PlayerId}, $1)");
        insert.Parameters.Add(new NpgsqlParameter { Value = line });
        await insert.ExecuteNonQueryAsync(Ct);
    }

    private static JsonObject Rebet(params (int Gate, long Amount)[] bets) =>
        new() { ["b"] = new JsonArray([.. bets.Select(bet => (JsonNode)new JsonObject { ["eid"] = bet.Gate, ["v"] = bet.Amount })]) };

    /// <summary>A lobby request as the generation-B client writes it: <c>aid</c> the text "1" (MGVM:46-50), the client's gid 9.</summary>
    private static JsonArray Lobby(long command, JsonObject body)
    {
        body["cmd"] = command;
        body["aid"] = "1";
        body["gid"] = ClientGid;
        return [6, TableWire.Zone, "channelPlugin", body];
    }

    private static string Uid(SignedIn player) => TableWire.Uid(player.PlayerId);

    private static bool Lists(JsonObject snapshot, SignedIn player) =>
        snapshot["ps"]!.AsArray().Any(person => (string)person!["uid"]! == Uid(player));

    /// <summary>Every coin of the ledger: what a round moves between accounts, it neither makes nor destroys.</summary>
    private static Task<long> CoinsAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT sum(balance)::bigint FROM ledger.account");

    private static Task<long> BetsAsync(TestDatabase db, SignedIn player) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE player_id = {player.PlayerId}");

    /// <summary>A pending set-cầu of 2009's <paramref name="table"/>, written as the owner: the next of its rounds to close shows these coins.</summary>
    private static async Task SetCoinsAsync(TestDatabase db, int table, int coin1, int coin2, int coin3, int coin4)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES ({XocDiaVariants.SevenGatesGameId}, {table}, {coin1}, {coin2}, {coin3}, {coin4}, 'admin:seven_gates')");
        await insert.ExecuteNonQueryAsync(Ct);
    }

    private async Task<SevenGatesHost> HostAsync(bool open, long grant = Grant, IBotKnobs? knobs = null, bool jackpot = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(XocDiaVariants.SevenGatesGameId, open: true, "the tests", "open for the tests", Ct));
        }

        var host = new SevenGatesHost(db, grant, knobs: knobs, jackpot: jackpot);
        if (open)
        {
            await host.PlaysAsync();
        }

        return host;
    }

    /// <summary>
    /// The real game host of a Hitclub portal — the generation-B wire, its card socket on slot 1 — on an in-memory server and a fresh
    /// database, 2009 on the short schedule, the lab gate closed (sign-up closed) so that the set-cầu holds; its virtual table on when
    /// <paramref name="virtualTable"/> says so, every balance read then watched for a guest's id; the bot settings
    /// <paramref name="knobs"/> when given; "Hũ Phụng" on when <paramref name="jackpot"/> says so (its switch, as compose turns it on).
    /// </summary>
    private sealed class SevenGatesHost(TestDatabase db, long grant, SevenGatesVirtual? virtualTable = null, IBotKnobs? knobs = null, bool jackpot = false) : GameHostFactory
    {
        private const string PortalName = "hitclub";

        private static readonly ClientInfo Device = new("device-xdseven", 4, IPAddress.Loopback, "test-agent/1.0");

        public TestDatabase Db { get; } = db;

        /// <summary>The watch on the host's balance reads: a host with its virtual table on only.</summary>
        public GuestGuard Guard => virtualTable?.Guard ?? throw new InvalidOperationException("The virtual table is off in this host.");

        /// <summary>2009's reads of its chat writers' names: the real store's, failed at the test's word.</summary>
        public ToggledNames Names { get; private set; } = null!;

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>The card socket, admitted by its <c>jwt</c> subprotocol (WSC:29-38), logged in as the client does (LS:615-620): [1,true] and cmd 100 read.</summary>
        public async Task<SevenGatesClient> CardAsync(SignedIn player)
        {
            var connector = Server.CreateWebSocketClient();
            connector.SubProtocols.Add(SimmsJsonSocketDialect.JwtSubProtocol);
            connector.SubProtocols.Add(player.Tokens.WsToken);
            var client = new SevenGatesClient(await connector.ConnectAsync(new Uri(Server.BaseAddress, "/ws/card"), Ct));
            await client.SendAsync([1, TableWire.Zone, "", "", new JsonObject { ["agentId"] = "1", ["accessToken"] = player.Tokens.Signature, ["reconnect"] = false }]);
            Assert.Equal("[1,true]", (await client.ReceiveAsync()).ToJsonString());
            await client.NextAsync(TableWire.UserInfo);
            return client;
        }

        /// <summary>Until 2009's narrator has seen a round played: within the driver's first opening and a tick.</summary>
        public async Task PlaysAsync()
        {
            var narrator = Services.GetRequiredKeyedService<XocDiaSevenGatesNarrator>(Short.GameId);
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!narrator.IsOpen)
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(20), "The seven-gate game never played: no round was read.");
                await Task.Delay(50, Ct);
            }
        }

        public Task<long> BalanceAsync(long playerId) =>
            Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE owner_id = {playerId} AND kind = 1");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", grant.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            builder.UseSetting(TableHostOptions.SlotKey, "1");
            builder.UseSetting(Portal.ConfigurationKey, PortalName);
            if (jackpot)
            {
                builder.UseSetting($"Jackpot:Games:{XocDiaSevenGatesJackpotRoom.GameId}:Enabled", "true");
            }

            virtualTable?.Configure(builder);
            builder.ConfigureServices(services =>
            {
                // 2009's options under its gid, in place of the host's own (the last registration is the one resolved).
                services.AddKeyedSingleton(Short.GameId, Short);
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(PortalName));
                services.AddSingleton<IXocDiaSevenGatesNames>(provider =>
                    Names = new ToggledNames(new XocDiaSevenGatesNameStore(provider.GetRequiredService<NpgsqlDataSource>())));
                virtualTable?.Register(services);
                if (knobs is not null)
                {
                    // The bot settings in force, in place of the host's own (the last registration is the one resolved).
                    services.AddSingleton(knobs);
                }
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The names' store as the host has it — or a read that fails, once <see cref="Fail"/> — and how many reads were asked.</summary>
    private sealed class ToggledNames(IXocDiaSevenGatesNames real) : IXocDiaSevenGatesNames
    {
        private int _reads;

        public volatile bool Fail;

        public int Reads => Volatile.Read(ref _reads);

        public Task<IReadOnlyDictionary<long, string>> ReadAsync(IReadOnlyList<long> playerIds, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            return Fail ? Task.FromException<IReadOnlyDictionary<long, string>>(new NpgsqlException("the test's failed read")) : real.ReadAsync(playerIds, cancellationToken);
        }
    }

    /// <summary>The client's side of the card socket, JSON text, as the page of the generation-B Xóc Đĩa reads it.</summary>
    private sealed class SevenGatesClient(WebSocket socket) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

        private readonly List<JsonArray> _seen = [];

        public Task SendAsync(JsonArray frame) => socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct);

        /// <summary>The bodies of the extension frames of <paramref name="cmd"/> read so far.</summary>
        public IReadOnlyList<JsonObject> Of(long cmd) => [.. _seen.Where(frame => Command(frame) == cmd).Select(frame => (JsonObject)frame[1]!)];

        /// <summary>How many frames were read so far: a mark for <see cref="Since"/>.</summary>
        public int Count => _seen.Count;

        /// <summary>Every frame read since <paramref name="mark"/>, as its JSON text, in the order read.</summary>
        public IReadOnlyList<string> Frames(int mark = 0) => [.. _seen.Skip(mark).Select(frame => frame.ToJsonString())];

        /// <summary>The bodies of <paramref name="cmd"/> read since <paramref name="mark"/>, those read past while another was awaited among them.</summary>
        public IReadOnlyList<JsonObject> Since(int mark, long cmd) =>
            [.. _seen.Skip(mark).Where(frame => Command(frame) == cmd).Select(frame => (JsonObject)frame[1]!)];

        /// <summary>A JoinRoom of <paramref name="roomId"/>, answered: <c>[3, true, 0, rid, ""]</c> — then the table's snapshot (202), whose body this is.</summary>
        public async Task<JsonObject> JoinAsync(long roomId)
        {
            await SendAsync(ClientFrames.Join(roomId));
            Assert.Equal($"[3,true,0,{roomId},\"\"]", (await AnswerAsync(TableWire.JoinRoomResponse)).ToJsonString());
            return await NextAsync(TableWire.Snapshot);
        }

        /// <summary>The next frame of response type <paramref name="type"/> (3 a join's answer, 4 a leave's), the frames before it kept.</summary>
        public async Task<JsonArray> AnswerAsync(long type)
        {
            var deadline = DateTimeOffset.UtcNow + Patience;
            while (true)
            {
                var frame = await ReceiveAsync(deadline - DateTimeOffset.UtcNow);
                if ((long)frame[0]! == type)
                {
                    return frame;
                }
            }
        }

        /// <summary>The body of the next extension frame of <paramref name="cmd"/> (and <paramref name="where"/>), the frames before it kept.</summary>
        public Task<JsonObject> NextAsync(long cmd, Func<JsonObject, bool>? where = null, TimeSpan? within = null) =>
            NextAsync((command, body) => command == cmd && (where is null || where(body)), within);

        /// <summary>The body of the next extension frame <paramref name="match"/> takes by its command and body, the frames before it kept.</summary>
        public async Task<JsonObject> NextAsync(Func<long, JsonObject, bool> match, TimeSpan? within = null)
        {
            var deadline = DateTimeOffset.UtcNow + (within ?? Patience);
            while (true)
            {
                var left = deadline - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    throw new Xunit.Sdk.XunitException($"No frame looked for came; read so far: {string.Join(" ", _seen.Select(frame => frame.ToJsonString()))}");
                }

                var frame = await ReceiveAsync(left);
                if (Command(frame) is { } command && match(command, (JsonObject)frame[1]!))
                {
                    return (JsonObject)frame[1]!;
                }
            }
        }

        public async Task<JsonArray> ReceiveAsync(TimeSpan? within = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var wait = within ?? Patience;
            timeout.CancelAfter(wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1));
            var buffer = new byte[64 * 1024];
            var length = 0;
            try
            {
                while (true)
                {
                    if (length == buffer.Length)
                    {
                        Array.Resize(ref buffer, buffer.Length * 2);
                    }

                    var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
                    length += result.Count;
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        throw new Xunit.Sdk.XunitException($"The socket closed: {socket.CloseStatus} {socket.CloseStatusDescription}.");
                    }

                    if (result.EndOfMessage)
                    {
                        // JSON text, the generation-B client's only codec.
                        Assert.Equal(WebSocketMessageType.Text, result.MessageType);
                        var frame = Assert.IsType<JsonArray>(WireCodec.DecodeJson(buffer.AsMemory(0, length), int.MaxValue));
                        _seen.Add(frame);
                        return frame;
                    }
                }
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                throw new Xunit.Sdk.XunitException($"Nothing came in time; read so far: {string.Join(" ", _seen.Select(frame => frame.ToJsonString()))}");
            }
        }

        public ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            return ValueTask.CompletedTask;
        }

        private static long? Command(JsonArray frame) =>
            frame.Count > 1 && (long)frame[0]! == TableWire.ExtensionResponse && frame[1] is JsonObject body && body["cmd"] is { } cmd ? (long)cmd : null;
    }
}
