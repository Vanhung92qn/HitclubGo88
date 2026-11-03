using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Blackjack;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.GameHost.Games.Blackjack;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.Blackjack;
using Platform.Protocol.Tables;
using IRandomSource = Games.Blackjack.IRandomSource;

namespace Platform.GameHost.Tests;

/// <summary>
/// Blackjack end to end (docs/HOP-DONG-BLACKJACK.md): the real game host on an in-memory server and a database of its own, the lobby's socket as the
/// client opens it, in BOTH codecs, the frames as the client reads them. The deals are stacked, and the phases' clocks moved as the owner so a round
/// takes seconds; everything else is the real thing: every route a page uses, every frame it reads, and the money read back from the ledger.
/// </summary>
public sealed class BlackjackGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 1_000_000;

    /// <summary>The table of stake 1,000.</summary>
    private const int Table = 2;

    private static readonly long Room = BlackjackWire.RoomOf(Table);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Card C(int rank, int suit = 0) => Card.Of(rank, suit);

    [Fact]
    public async Task A_closed_game_lists_no_table_and_refuses_its_tables()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("bjclosed1", "bjclosedshow1");
        await using var client = await host.LogInAsync(player, Codec.Json);

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject { ["gid"] = 13, ["aid"] = 1 }));
        Assert.Empty((await client.NextAsync(TableWire.TableList))["rs"]!.AsArray());
        await client.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject { ["gid"] = 13, ["aid"] = 1 }));
        Assert.Equal(TableWords.GameClosed, (string)(await client.NextAsync(TableWire.QuickPlay))["mgs"]!);
        await client.SendAsync(ClientFrames.Join(Room));
        var refused = await client.AnswerAsync(TableWire.JoinRoomResponse);
        Assert.Equal((false, TableWords.GameClosed), ((bool)refused[1]!, (string)refused[4]!));
    }

    [Fact]
    public async Task The_lobby_lists_the_twelve_tables_and_makes_none()
    {
        await using var host = await HostAsync(open: true, grant: 50_000);
        var player = await host.SignUpAsync("bjlobby1", "bjlobbyshow1");
        await using var client = await host.LogInAsync(player, Codec.Json);

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject { ["gid"] = 13, ["aid"] = 1 }));
        var rows = (await client.NextAsync(TableWire.TableList))["rs"]!.AsArray();
        Assert.Equal(12, rows.Count);
        var row = rows[Table]!;
        Assert.Equal(
            (13L, Room, 1_000L, 0L, 5L, 0L, 10_000L, 0L),
            ((long)row["gid"]!, (long)row["rid"]!, (long)row["b"]!, (long)row["sid"]!, (long)row["Mu"]!, (long)row["uC"]!, (long)row["mM"]!, (long)row["mMBI"]!));

        // 50,000 covers ten stakes of 5,000 and not of 10,000.
        await client.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject { ["gid"] = 13, ["aid"] = 1 }));
        var quick = (await client.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal((BlackjackWire.RoomOf(4), 5_000L, 5L, 13L), ((long)quick["rid"]!, (long)quick["b"]!, (long)quick["Mu"]!, (long)quick["gid"]!));

        // Three seats asked: the table of the stake has five.
        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 13, ["aid"] = 1, ["b"] = 1_000, ["Mu"] = 3, ["pwd"] = "", ["iJ"] = true }));
        Assert.Equal(Room, (long)(await client.NextAsync(TableWire.CreateTable))["ri"]!["rid"]!);
        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 13, ["aid"] = 1, ["b"] = 1_000, ["Mu"] = 5, ["pwd"] = "secret", ["iJ"] = false }));
        Assert.Equal(TableTileCommand.PasswordNotServed, (string)(await client.NextAsync(TableWire.CreateTable))["mgs"]!);
        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 13, ["aid"] = 1, ["b"] = 1_500, ["Mu"] = 5, ["pwd"] = "", ["iJ"] = false }));
        Assert.Equal(TableWords.StakeNotOpen, (string)(await client.NextAsync(TableWire.CreateTable))["mgs"]!);

        await client.SendAsync(ClientFrames.Join(BlackjackWire.RoomOf(5)));
        Assert.Equal(TableWords.NeedsAtLeast(100_000, 10_000), (string)(await client.AnswerAsync(TableWire.JoinRoomResponse))[4]!);
    }

    [Theory]
    [InlineData(Codec.Json)]
    [InlineData(Codec.MessagePack)]
    public async Task A_round_of_two_seats_is_told_to_the_table_and_paid_to_the_coin(Codec codec)
    {
        await using var host = await HostAsync(open: true);
        var first = await host.SignUpAsync("bjround1" + codec, "bjroundshow1");
        var second = await host.SignUpAsync("bjround2" + codec, "bjroundshow2");
        await using var a = await host.LogInAsync(first, codec);
        await using var b = await host.LogInAsync(second, codec);

        var shown = await a.JoinAsync(Room);
        Assert.Equal((1_000L, 5L, 100_000L, 15_000L, 1L), ((long)shown["b"]!, (long)shown["Mu"]!, (long)shown["MB"]!, (long)shown["tft"]!, (long)shown["aid"]!));
        Assert.Equal(Uid(first), (string)shown["ps"]![0]!["uid"]!);
        Assert.False((bool)shown["ps"]![0]!["C"]!);
        await b.JoinAsync(Room);
        await a.NextAsync(TableWire.SeatChange, body => (long)body["t"]! == 1 && (string)body["p"]!["uid"]! == Uid(second));

        // A betting window both watch: a chip of each, and a pair bet of the second on the first.
        var round = await host.WaitForBettingAsync(a, b);
        host.Cards.Now = new Stacked(C(9), C(10), C(13), C(7), C(8), C(8, 1));
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = 2_000 }));
        var taken = await b.NextAsync(BlackjackWire.Bet);
        Assert.Equal((Uid(first), 2_000L, Grant - 2_000), ((string)taken["uid"]!, (long)taken["tb"]!, (long)taken["m"]!));
        await b.SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = 1_000 }));
        await a.NextAsync(BlackjackWire.Bet, body => (string)body["uid"]! == Uid(second));
        await b.SendAsync(ClientFrames.Room(Room, BlackjackWire.BetPair, new JsonObject { ["b"] = 1_000, ["uid"] = Uid(first) }));
        var pair = await a.NextAsync(BlackjackWire.BetPair);
        Assert.Equal((Uid(second), Uid(first), 1_000L, 1_000L), ((string)pair["uid"]!, (string)pair["tar"]!["uid"]!, (long)pair["tar"]!["tbP"]!, (long)pair["b"]!));

        // Chat goes to the table.
        await a.SendAsync(ClientFrames.Room(Room, TableWire.Chat, new JsonObject { ["mgs"] = "BlackJack nào" }));
        Assert.Equal("BlackJack nào", (string)(await b.NextAsync(TableWire.Chat))["mgs"]!);

        // A refusal is its sender's alone: not a multiple of the stake.
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = 1_500 }));
        Assert.Equal(BlackjackWords.BettingClosed, (string)(await a.NextAsync(TableWire.Error))["mgs"]!);

        // The deal: the dealer first, its up card ALONE; the seats' cards and, for what the pair paid nothing here, no money told.
        await host.RunOutAsync(round);
        var dealt = await a.NextAsync(BlackjackWire.DealCards);
        await b.NextAsync(BlackjackWire.DealCards);
        var entries = dealt["ps"]!.AsArray();
        Assert.Equal(3, entries.Count);
        Assert.Equal(BlackjackWire.DealerUid, (string)entries[0]!["uid"]!);
        Assert.Equal([C(13).Code], entries[0]!["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        Assert.Equal([C(9).Code, C(7).Code], entries[1]!["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        Assert.Equal(2_000L, (long)entries[1]!["hand"]!["bH"]!);
        Assert.Equal(7_000L, (long)dealt["tfch"]!);

        // A socket that comes now sees the up card alone too, the rest of the table, and the seat on its turn later.
        await using var late = await host.LogInAsync(await host.SignUpAsync("bjround3" + codec, "bjroundshow3"), codec);
        var viewing = await late.JoinAsync(Room);
        Assert.Equal(5L, (long)viewing["gS"]!);
        var dealerRow = viewing["ps"]!.AsArray().Single(row => (bool)row!["C"]!)!;
        Assert.Equal([C(13).Code], dealerRow["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));

        // The first seat's turn. Hit: 9 + 7 + 3 = 19, its turn goes on.
        await host.RunOutAsync(round);
        var turn = await a.NextAsync(BlackjackWire.ChangeTurn);
        Assert.Null(turn["fP"]);
        Assert.Equal(Uid(first), (string)turn["tP"]!["uid"]!);
        host.Cards.Now = Stacked.After([C(9), C(10), C(13), C(7), C(8), C(8, 1)], C(3));
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Hit));
        var hit = await b.NextAsync(BlackjackWire.Hit);
        Assert.Equal((Uid(first), 2L, 3), ((string)hit["uid"]!, (long)hit["pS"]!, hit["hand"]!["cs"]!.AsArray().Count));

        // Not the second seat's turn: nothing happens, and nothing is said. A ping cannot say the socket has dealt with it: it is answered
        // as it is read, while room commands wait their turn in the socket's work loop — the first seat's Stand then went first, and
        // the Hit became a move. A bet is Ordered too: its refusal comes only once the Hit before it has been handled.
        await b.SendAsync(ClientFrames.Room(Room, BlackjackWire.Hit));
        await b.SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = 1_000 }));
        Assert.Equal(BlackjackWords.BettingClosed, (string)(await b.NextAsync(TableWire.Error))["mgs"]!);
        Assert.Equal(2, await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.blackjack_hand WHERE round_id = {round} AND player_id = {second.PlayerId}"));

        // Stand: told as what the seat before did, with the next seat's turn.
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Stand));
        var next = await b.NextAsync(BlackjackWire.ChangeTurn);
        Assert.Equal((Uid(first), 3L, Uid(second)), ((string)next["fP"]!["uid"]!, (long)next["fP"]!["pS"]!, (string)next["tP"]!["uid"]!));

        // The last move ends the play: 10 + 8 = 18 stands: its fP in the settlement. The dealer K 8 = 18: it stands too.
        await b.SendAsync(ClientFrames.Room(Room, BlackjackWire.Stand));
        var finished = await a.NextAsync(BlackjackWire.FinishGame);
        await late.NextAsync(BlackjackWire.FinishGame);
        var rows = finished["ps"]!.AsArray();
        Assert.Equal([C(13).Code, C(8, 1).Code], rows[0]!["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));

        // The first: 19 beats 18: 4,000 back, 2,000 net. The second, the last move: 18 pushes: 1,000 back; its pair bet missed.
        var firstRow = rows.Single(row => (string)row!["uid"]! == Uid(first))!;
        Assert.Equal((Grant + 2_000, 4_000L, 2_000L, 1L), ((long)firstRow["m"]!, (long)firstRow["mX"]!, (long)firstRow["dpa"]!, (long)firstRow["pr"]!));
        var last = finished["fP"]!;
        Assert.Equal((Uid(second), 3L, Grant - 1_000, 1_000L, 0L, 0L), ((string)last["uid"]!, (long)last["pS"]!, (long)last["m"]!, (long)last["mX"]!, (long)last["dpa"]!, (long)last["pr"]!));
        Assert.Equal(Grant + 2_000, await host.BalanceAsync(first.PlayerId));
        Assert.Equal(Grant - 1_000, await host.BalanceAsync(second.PlayerId));
    }

    [Theory]
    [InlineData(Codec.Json)]
    [InlineData(Codec.MessagePack)]
    public async Task Every_button_of_the_round_goes_end_to_end(Codec codec)
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("bjmoves1" + codec, "bjmovesshow1");
        await using var a = await host.LogInAsync(player, codec);
        await a.JoinAsync(Room);

        // Double, on a 5 + 6 against K 8: a 10 makes 21. The money in 1011, its bet doubled; the fP in the settlement.
        var round = await host.WaitForBettingAsync(a);
        host.Cards.Now = new Stacked(C(5), C(13), C(6), C(8));
        await a.BetAsync(2_000);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.DealCards);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.ChangeTurn);
        host.Cards.Now = Stacked.After([C(5), C(13), C(6), C(8)], C(10));
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.DoubleDown));
        var doubled = await a.NextAsync(BlackjackWire.DoubleDown);
        Assert.Equal((4_000L, Grant - 4_000, true), ((long)doubled["hand"]!["bH"]!, (long)doubled["m"]!, (bool)doubled["hand"]!["iSt"]!));
        var finished = await a.NextAsync(BlackjackWire.FinishGame);
        Assert.Equal((4L, 8_000L, 4_000L, Grant + 4_000), ((long)finished["fP"]!["pS"]!, (long)finished["fP"]!["mX"]!, (long)finished["fP"]!["dpa"]!, (long)finished["fP"]!["m"]!));

        // Split, 10 + K against 9 8: the first hand on the wire holds the K. Both stand: 1009 for the first, the fP for the last.
        var gold = await host.BalanceAsync(player.PlayerId);
        round = await host.NextRoundAsync(round, a);
        host.Cards.Now = new Stacked(C(10), C(9), C(13), C(8));
        await a.BetAsync(1_000);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.DealCards);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.ChangeTurn);
        host.Cards.Now = Stacked.After([C(10), C(9), C(13), C(8)], C(5), C(6));
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Split));
        var split = await a.NextAsync(BlackjackWire.Split);
        Assert.Equal([C(13).Code, C(6).Code], split["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        Assert.Equal([C(10).Code, C(5).Code], split["2hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        Assert.Equal(gold - 2_000, (long)split["m"]!);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Stand));
        Assert.Equal(3L, (long)(await a.NextAsync(BlackjackWire.Stand))["pS"]!);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Stand));
        var lost = await a.NextAsync(BlackjackWire.FinishGame);
        Assert.Equal((-1L, 0L), ((long)lost["fP"]!["pr"]!, (long)lost["fP"]!["mX"]!));
        Assert.Equal(gold - 2_000, await host.BalanceAsync(player.PlayerId));

        // Insurance, against A K: covered: the bet lost, the insurance paid: even.
        gold = await host.BalanceAsync(player.PlayerId);
        round = await host.NextRoundAsync(round, a);
        host.Cards.Now = new Stacked(C(9), C(1), C(9, 1), C(13));
        await a.BetAsync(2_000);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.DealCards);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Insurance));
        var insured = await a.NextAsync(BlackjackWire.Insurance);
        Assert.Equal((1_000L, gold - 3_000), ((long)insured["insrc"]!, (long)insured["m"]!));
        await host.RunOutAsync(round);
        var covered = await a.NextAsync(BlackjackWire.FinishGame);
        var row = covered["ps"]!.AsArray()[1]!;
        Assert.Equal((gold, 3_000L, 1_000L, -1L), ((long)row["m"]!, (long)row["mX"]!, (long)row["dpa"]!, (long)row["pr"]!));
        Assert.Empty(covered["fP"]!.AsObject());

        // Even money, on A K against A 8: paid at once; nobody left: the dealer shows.
        round = await host.NextRoundAsync(round, a);
        host.Cards.Now = new Stacked(C(1), C(1, 1), C(13), C(8));
        await a.BetAsync(1_000);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.DealCards);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.TakeEvenMoney));
        var even = await a.NextAsync(BlackjackWire.TakeEvenMoney);
        Assert.Equal((gold + 1_000, 1_000L), ((long)even["m"]!, (long)even["mX"]!));
        var evenEnd = await a.NextAsync(BlackjackWire.FinishGame);
        Assert.Single(evenEnd["ps"]!.AsArray());

        // Surrender, on 9 7 against 10 8: half back.
        gold = await host.BalanceAsync(player.PlayerId);
        round = await host.NextRoundAsync(round, a);
        host.Cards.Now = new Stacked(C(9), C(10), C(7), C(8));
        await a.BetAsync(2_000);
        await host.RunOutAsync(round);
        await a.NextAsync(BlackjackWire.DealCards);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Surrender));
        var gone = await a.NextAsync(BlackjackWire.Surrender);
        Assert.Equal((8L, 1_000L, -1_000L, -1L, gold - 1_000), ((long)gone["pS"]!, (long)gone["mX"]!, (long)gone["dpa"]!, (long)gone["pr"]!, (long)gone["m"]!));
        await a.NextAsync(BlackjackWire.FinishGame);

        // A dealer's blackjack under an up K: no 1003; the 1012 deals, with the player's cards in it.
        gold = await host.BalanceAsync(player.PlayerId);
        round = await host.NextRoundAsync(round, a);
        host.Cards.Now = new Stacked(C(9), C(13), C(9, 1), C(1));
        await a.BetAsync(1_000);
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.BetPair, new JsonObject { ["b"] = 1_000, ["uid"] = Uid(player) }));
        await a.NextAsync(BlackjackWire.BetPair);
        await host.RunOutAsync(round);
        var direct = await a.NextAsync(BlackjackWire.FinishGame);
        Assert.Empty(a.Of(BlackjackWire.DealCards).Skip(5));
        var entries = direct["ps"]!.AsArray();
        Assert.Equal([C(13).Code, C(1).Code], entries[0]!["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        var mine = entries[1]!;
        Assert.Equal([C(9).Code, C(9, 1).Code], mine["hand"]!["cs"]!.AsArray().Select(card => (int)(long)card!));
        Assert.Equal((11_000L, Uid(player)), ((long)mine["wbpm"]!, (string)mine["wbpe"]![0]!["uid"]!));
        Assert.Equal(gold - 1_000 + 11_000, await host.BalanceAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_leave_waits_for_the_round_its_money_is_in_and_a_new_socket_goes_back_to_its_table()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("bjleave1", "bjleaveshow1");
        await using var a = await host.LogInAsync(player, Codec.Json);
        await a.JoinAsync(Room);
        var round = await host.WaitForBettingAsync(a);
        await a.BetAsync(1_000);

        await a.SendAsync(ClientFrames.Leave(Room));
        var refused = await a.AnswerAsync(TableWire.LeaveRoomResponse);
        Assert.Equal((false, TableWire.CannotLeaveWhilePlaying), ((bool)refused[1]!, (string)refused[5]!));

        // A page that comes back during betting is shown the table and what lets it bet: re 1, the 1000 and its bet.
        await a.DisposeAsync();
        await using var back = await host.LogInAsync(player, Codec.Json);
        Assert.Equal(Room, (long)back.UserInfo!["lr"]!["rid"]!);
        var shown = await back.JoinAsync(Room);
        var joinedAt = Stopwatch.GetTimestamp();
        Assert.Equal((4L, 1L), ((long)shown["gS"]!, (long)shown["re"]!));
        Assert.Equal(1_000L, (long)shown["ps"]![0]!["hand"]!["bH"]!);
        Assert.True((long)(await back.NextAsync(BlackjackWire.PreparingToDeal))["tfb"]! > 0);

        // 🔴 Not right behind the 202: the client is changing scenes and only queues the 202 (probe B1 lost the 1000 sent with it; the gap measured there is 0,35 s). A number, not the constant: the check must not follow what it checks.
        Assert.True(Stopwatch.GetElapsedTime(joinedAt) >= TimeSpan.FromMilliseconds(400), $"the 1000 came {Stopwatch.GetElapsedTime(joinedAt).TotalMilliseconds} ms after the 202");
        Assert.Equal(1_000L, (long)(await back.NextAsync(BlackjackWire.Bet))["tb"]!);

        // The round ends: the leave goes through, and the table is told.
        host.Cards.Now = new Stacked(C(9), C(10), C(8), C(8, 1));
        await host.RunOutAsync(round);
        await back.NextAsync(BlackjackWire.DealCards);
        await host.RunOutAsync(round);
        await back.NextAsync(BlackjackWire.ChangeTurn);
        await back.SendAsync(ClientFrames.Room(Room, BlackjackWire.Stand));
        await back.NextAsync(BlackjackWire.FinishGame);
        await back.SendAsync(ClientFrames.Leave(Room));
        Assert.True((bool)(await back.AnswerAsync(TableWire.LeaveRoomResponse))[1]!);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_seat WHERE player_id = {player.PlayerId} AND left_at IS NULL"));
    }

    [Fact]
    public async Task A_card_table_game_and_blackjack_do_not_read_each_others_numbers()
    {
        // 1001 on the lobby's socket with a card table's rid is no command of this game: routed by (zone, room → game), never by cmd alone.
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("bjroute1", "bjrouteshow1");
        await using var a = await host.LogInAsync(player, Codec.Json);
        await a.SendAsync(ClientFrames.Room(123, BlackjackWire.Bet, new JsonObject { ["b"] = 1_000 }));
        await a.SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = 1_000 }));
        await a.SendAsync(ClientFrames.Ping(1));
        await a.AnswerAsync(6);
        Assert.Equal(Grant, await host.BalanceAsync(player.PlayerId));
    }

    private static string Uid(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static JsonArray Lobby(long command, JsonObject body)
    {
        body["cmd"] = command;
        return [6, TableWire.Zone, TableWire.LobbyPlugin, body];
    }

    private async Task<BlackjackHost> HostAsync(bool open, long grant = Grant)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BlackjackWire.GameId, open: true, "the tests", "open for the tests", Ct));
        }

        var host = new BlackjackHost(db, grant);
        _ = host.Server;
        if (open)
        {
            await host.OpenAsync();
        }

        return host;
    }

    public enum Codec
    {
        Json,
        MessagePack,
    }

    /// <summary>The source the driver and the moves draw from: whatever the test has stacked now.</summary>
    private sealed class CardsNow : IRandomSource
    {
        public Stacked Now { get; set; } = new();

        public int NextBelow(int exclusiveMax) => Now.NextBelow(exclusiveMax);
    }

    private sealed class BlackjackHost(TestDatabase db, long grant) : WebApplicationFactory<Program>
    {
        private static readonly ClientInfo Device = new("device-blackjack", 4, IPAddress.Loopback, "test-agent/1.0");

        public TestDatabase Db { get; } = db;

        public CardsNow Cards { get; } = new();

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task OpenAsync()
        {
            var narrator = Services.GetRequiredService<BlackjackNarrator>();
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!narrator.IsOpen)
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(20), "Blackjack never opened.");
                await Task.Delay(50, Ct);
            }
        }

        public async Task<BlackjackClient> LogInAsync(SignedIn player, Codec codec)
        {
            var path = codec == Codec.Json ? "/ws/cardgame-json?token=" : "/ws/cardgame?token=";
            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, path + Uri.EscapeDataString(player.Tokens.WsToken)), Ct);
            var client = new BlackjackClient(socket, codec);
            await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, player.Tokens.Signature));
            Assert.Equal("[1,true]", (await client.ReceiveAsync()).ToJsonString());
            client.UserInfo = await client.NextAsync(TableWire.UserInfo);
            return client;
        }

        /// <summary>The next betting window at the table, as every socket given is told it: the round's id.</summary>
        public async Task<long> WaitForBettingAsync(params BlackjackClient[] clients)
        {
            foreach (var client in clients)
            {
                await client.NextAsync(BlackjackWire.PreparingToDeal, within: TimeSpan.FromSeconds(20));
            }

            return await Db.ScalarAsync<long>($"SELECT max(id) FROM game.blackjack_round WHERE room = {Table}");
        }

        /// <summary>The results of <paramref name="round"/> over at once, and the next betting window.</summary>
        public async Task<long> NextRoundAsync(long round, BlackjackClient client)
        {
            await AdminAsync($"UPDATE game.blackjack_round SET ends_at = clock_timestamp() - interval '1 second' WHERE id = {round}");
            return await WaitForBettingAsync(client);
        }

        /// <summary>The round's phase over at once: the driver takes it from there.</summary>
        public Task RunOutAsync(long round) =>
            AdminAsync($"UPDATE game.blackjack_round SET phase_ends_at = clock_timestamp() - interval '1 second' WHERE id = {round}");

        public Task<long> BalanceAsync(long playerId) =>
            Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE owner_id = {playerId} AND kind = 1");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", grant.ToString(CultureInfo.InvariantCulture));
            builder.ConfigureServices(services => services.AddSingleton<IRandomSource>(Cards));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }

        private async Task AdminAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }
    }

    /// <summary>The client's side of the lobby's socket, as the page at a table reads it.</summary>
    private sealed class BlackjackClient(WebSocket socket, Codec codec) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
        private readonly List<JsonArray> _seen = [];
        private int _taken;

        public JsonObject? UserInfo { get; set; }

        public Task SendAsync(JsonArray frame) => codec == Codec.Json
            ? socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct)
            : socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct);

        public async Task BetAsync(long amount)
        {
            await SendAsync(ClientFrames.Room(Room, BlackjackWire.Bet, new JsonObject { ["b"] = amount }));
            await NextAsync(BlackjackWire.Bet);
        }

        public IReadOnlyList<JsonObject> Of(long cmd) => [.. _seen.Where(frame => Command(frame) == cmd).Select(frame => (JsonObject)frame[1]!)];

        public async Task<JsonObject> JoinAsync(long roomId)
        {
            await SendAsync(ClientFrames.Join(roomId));
            Assert.Equal($"[3,true,0,{roomId},\"\"]", (await AnswerAsync(TableWire.JoinRoomResponse)).ToJsonString());
            return await NextAsync(TableWire.Snapshot);
        }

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

        /// <summary>The next frame of <paramref name="cmd"/> not yet taken: frames that came before, while looking for another, are searched first.</summary>
        public async Task<JsonObject> NextAsync(long cmd, Func<JsonObject, bool>? where = null, TimeSpan? within = null)
        {
            bool Matches(JsonArray frame) => Command(frame) == cmd && (where is null || where((JsonObject)frame[1]!));
            for (var at = _taken; at < _seen.Count; at++)
            {
                if (Matches(_seen[at]))
                {
                    _taken = at + 1;
                    return (JsonObject)_seen[at][1]!;
                }
            }

            var deadline = DateTimeOffset.UtcNow + (within ?? Patience);
            while (true)
            {
                var left = deadline - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    throw new Xunit.Sdk.XunitException($"No {cmd} came; read so far: {string.Join(" ", _seen.Select(frame => frame.ToJsonString()))}");
                }

                var frame = await ReceiveAsync(left);
                if (Matches(frame))
                {
                    _taken = _seen.Count;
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
                        var node = codec == Codec.Json
                            ? WireCodec.DecodeJson(buffer.AsMemory(0, length), int.MaxValue)
                            : WireCodec.DecodeMessagePack(buffer.AsMemory(0, length), int.MaxValue);
                        var frame = Assert.IsType<JsonArray>(node);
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
