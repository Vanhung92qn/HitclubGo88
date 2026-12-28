using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.CaoRua;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using Platform.GameHost.Tests.SamLoc;
using static Platform.GameHost.Tests.SamLoc.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The card tables on the generation-B wire, the game host as it runs for a Hitclub portal (docs/cong/go88/THIET-KE-BAN-CHOI.md, B2;
/// contract docs/cong/go88/HOP-DONG-BAN-CHOI.md) — its card socket <c>/ws/card</c> with the <c>jwt</c> subprotocol, JSON text, the
/// host of its slot, the real Sâm 2002, the store, the ledger and the identity service on PostgreSQL. Nothing is faked below the
/// sockets but the clock and the shuffle. Sâm is the client's gid 2 in every frame and 2002 in every row; a round is played from the
/// lobby (300, 311, 307, [3]) to its 701 on the ledger; a seat whose socket closed comes back to its round and sees no hand but its
/// own; and a seat or a new seat of another slot closes the socket 1012 where Sunwin's page is sent to that slot.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;
    private const int SamGid = 2;

    // Sâm, two seats: seat 0 leads a two, seat 1 chops it with four sevens and goes out (the round of SamLocOnPostgresTests).
    private const string LeaderHand = "2s 3c 5d 8h 10s Qc 4h 6s 9d Jh";
    private const string ChopperHand = "7s 7c 7d 7h 3s 5s 8s 10c Kd Ah";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_of_sam_is_played_from_the_generation_b_lobby_under_gid_2_and_settled_on_the_ledger_as_2002()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.Dealing.Plan(DealOf(firstSeat: 0, LeaderHand, ChopperHand));
        await host.ServeAsync();
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbsam01", "genbsamshow1"), await host.SignUpAsync("genbsam02", "genbsamshow2"));

        // The owner picked a face in the profile popup; the guest never did.
        Assert.Equal((short)38, await db.ScalarAsync<short>($"UPDATE identity.player SET avatar_id = 38 WHERE id = {first.PlayerId} RETURNING avatar_id"));
        var (owner, ownerInfo) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);
        Assert.Null(ownerInfo["lr"]);

        // 311: every stake of 2002 whose hold at two seats the grant covers — in the game's order.
        var sam = host.Services.GetServices<ITableGame>().Single(game => game.GameId == SamLocVariants.PairStraightsGameId);
        await owner.SendAsync(Lobby(TableFrames.GenerationBCreateTable, SamGid));
        var stakes = (await owner.NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. sam.Rules.Stakes.Where(stake => Grant >= sam.ToSit(stake, 2))], stakes);
        Assert.NotEmpty(stakes);

        // 307 without b or Mu (RC:157-180): the highest stake covered, at the first size — ri names gid 2, never 2002.
        await owner.SendAsync(Lobby(TableWire.QuickPlay, SamGid));
        var ticket = (JsonObject)(await owner.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)SamGid, stakes[^1], 2L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var pool = (long)ticket["rid"]!;
        var tableId = await JoinAsync(owner, pool);
        Assert.Equal(pool, await QuickPlayAsync(guest));
        Assert.Equal(tableId, await JoinAsync(guest, pool));

        // 300 once the seat book has both: the pool somebody sits in, its row under gid 2.
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL") == 2,
            "The seats' rows were never written.");
        await owner.SendAsync(Lobby(300, SamGid));
        var row = Assert.Single((await owner.NextAsync(300))["rs"]!.AsArray())!.AsObject();
        Assert.Equal(((long)SamGid, pool, 2L), ((long)row["gid"]!, (long)row["rid"]!, (long)row["uC"]!));

        // The rows of the generation-B 202: As, pi, and each seat's own face, a frame of the client's atlas (HOP-DONG-BAN-CHOI.md §3.3).
        var joined = Assert.Single(guest.Of(TableWire.Snapshot));
        Assert.Equal(1L, (long)joined["gS"]!);
        var rows = joined["ps"]!.AsArray().Select(seat => seat!.AsObject()).ToDictionary(seat => (string)seat["uid"]!);
        Assert.Equal("""{"As":{},"pi":false,"a":"Avatar37"}""", Picked(rows[owner.Uid], "As", "pi", "a"));
        Assert.Equal($$"""{"As":{},"pi":false,"a":"{{Face(guest.Uid)}}"}""", Picked(rows[guest.Uid], "As", "pi", "a"));
        Assert.Equal((short)SamLocVariants.PairStraightsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));

        var round = await DealAsync(host, tableId, owner, guest);
        Assert.Equal((short)SamLocVariants.PairStraightsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_round WHERE id = {round}"));
        await PlayOutAsync(host, tableId, owner, guest);

        // The chop's 703 names its payer and its loss (fP.puid, fP.lm; SamLocRemakeController.ts:616-618 at Go88): 10 stakes a two.
        var chop = guest.Of(SamLocWire.Turn).Select(turn => turn["fP"]).OfType<JsonObject>().Single(play => play.ContainsKey("mX"));
        Assert.Equal((first.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), 10 * stakes[^1], -10 * stakes[^1]), ((string)chop["puid"]!, (long)chop["mX"]!, (long)chop["lm"]!));

        // Settled on the ledger: every coin is where it was, and the 701 tells the balances the database holds.
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal(coins, await CoinsAsync(db));
        foreach (var seat in new[] { owner, guest })
        {
            var finish = Assert.Single(seat.Of(SamLocWire.Finish));
            Assert.Equal((await host.MoneyAsync(second)).Main, (long)finish["fP"]!["m"]!);
            Assert.Equal((await host.MoneyAsync(first)).Main, (long)finish["ps"]![0]!["m"]!);
        }

        // 303 at the table: nobody to invite.
        await owner.SendAsync(Lobby(303, SamGid));
        Assert.Equal("""{"cmd":303,"us":[]}""", (await owner.NextAsync(303)).ToJsonString());
        Assert.Empty(host.Logs.Errors);
    }

    [Fact]
    public async Task A_seat_whose_socket_closed_mid_round_is_sent_back_by_lr_and_resumes_seeing_its_own_hand_and_no_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.Dealing.Plan(DealOf(firstSeat: 0, LeaderHand, ChopperHand));
        await host.ServeAsync();
        var (first, second) = (await host.SignUpAsync("genbsam03", "genbsamshow3"), await host.SignUpAsync("genbsam04", "genbsamshow4"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);
        var pool = await QuickPlayAsync(owner);
        var tableId = await JoinAsync(owner, pool);
        await JoinAsync(guest, pool);
        await DealAsync(host, tableId, owner, guest);
        await owner.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play("2s")));
        await host.SettleAsync(tableId, owner, guest);

        // The guest's page loses its socket in the middle of the play; it logs in again (WHB:345-370).
        guest.Dispose();
        var (back, info) = await host.CardAsync(second);
        await ResumesAsync(back, info, tableId, second, ownHand: ChopperHand, otherHand: LeaderHand[3..]);

        // And plays on, on the new socket, to the round's end — past the quiet that follows the 202 of a join.
        await host.PastQuietAsync();
        await back.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play("7s 7c 7d 7h")));
        await host.SettleAsync(tableId, owner, back);
        await PlayTheRestAsync(host, tableId, owner, back);
        Assert.True(back.Of(SamLocWire.Finish).Count == 1, $"back: {back.Trail} | owner: {owner.Trail}");
        Assert.Empty(host.Logs.Errors);
    }

    [Fact]
    public async Task A_card_socket_with_a_seat_at_the_other_slot_is_closed_1012_and_back_on_that_slot_resumes_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var blue = new GenerationBSlice(db, slot: 1);
        await using var green = new GenerationBSlice(db, slot: 2);
        green.Dealing.Plan(DealOf(firstSeat: 0, LeaderHand, ChopperHand));
        await blue.OpenAsync();
        await green.ServeAsync();
        var (first, second, third) =
            (await green.SignUpAsync("genbslot01", "genbslotshow1"), await green.SignUpAsync("genbslot02", "genbslotshow2"), await green.SignUpAsync("genbslot03", "genbslotshow3"));
        var (owner, _) = await green.CardAsync(first);
        var (guest, _) = await green.CardAsync(second);
        var pool = await QuickPlayAsync(owner);
        var tableId = await JoinAsync(owner, pool);
        await JoinAsync(guest, pool);
        await DealAsync(green, tableId, owner, guest);
        await owner.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play("2s")));
        await green.SettleAsync(tableId, owner, guest);
        guest.Dispose();
        await BeatTogetherAsync(blue, green, second);

        // The page's socket lands on blue: its seat is green's. Closed 1012 — no "logged in", no cmd 100 without lr.
        using (var wrong = await blue.ConnectAsync(second))
        {
            await wrong.SendAsync(GenerationBSlice.LogIn(second));
            Assert.Equal(((WebSocketCloseStatus)1012, "seat elsewhere"), await wrong.ClosedAsync());
            Assert.Empty(wrong.Seen);
        }

        // It reconnects, lands on green, and is sent back to its round (§5 of the design).
        var (back, info) = await green.CardAsync(second);
        await ResumesAsync(back, info, tableId, second, ownHand: ChopperHand, otherHand: LeaderHand[3..]);

        // Blue takes no new seat: a player with none is closed 1012 at a tile and at a pool's join, and is never told a room.
        await BeatTogetherAsync(blue, green, second);
        var (stranger, strangerInfo) = await blue.CardAsync(third);
        Assert.Null(strangerInfo["lr"]);
        await stranger.SendAsync(Lobby(TableWire.QuickPlay, SamGid));
        Assert.Equal(((WebSocketCloseStatus)1012, "seat elsewhere"), await stranger.ClosedAsync());
        Assert.Empty(stranger.Of(TableWire.QuickPlay));
        var (joiner, _) = await blue.CardAsync(third);
        await joiner.SendAsync(ClientFrames.Join(pool));
        Assert.Equal(((WebSocketCloseStatus)1012, "seat elsewhere"), await joiner.ClosedAsync());
        Assert.Empty(joiner.OfType(TableWire.JoinRoomResponse));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE player_id = {third.PlayerId}"));
    }

    [Fact]
    public async Task Sunwins_table_path_with_a_seat_at_the_other_slot_is_told_where_it_is_and_never_closed_for_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var blue = new GenerationBSlice(db, slot: 1, portal: null);
        await using var green = new GenerationBSlice(db, slot: 2, portal: null);
        await blue.OpenAsync();
        await green.ServeAsync(SamLocWire.GameId);
        var (first, second) = (await green.SignUpAsync("sunslot01", "sunslotshow1"), await green.SignUpAsync("sunslot02", "sunslotshow2"));
        using var seated = await green.SunwinAsync(first, slot: 2);
        var tableId = await JoinAsync(seated, new PoolNumber(SamLocWire.GameId, StakeIndex: 0, Seats: 2, CreateNew: false).Encode());
        await BeatTogetherAsync(blue, green, first);

        // On blue's path: logged in, its cmd 100 names green's slot — the page opens that socket (docs/THIET-KE-P6.md §4.4).
        using var elsewhere = await blue.SunwinAsync(first, slot: 1);
        var lastRoom = (JsonObject)elsewhere.Of(TableWire.UserInfo).Single()["lr"]!;
        Assert.Equal((tableId, 2L, (long)SamLocWire.GameId), ((long)lastRoom["rid"]!, (long)lastRoom["sid"]!, (long)lastRoom["gid"]!));

        // A new seat asked on blue is sent to green's slot.
        using var stranger = await blue.SunwinAsync(second, slot: 1);
        await stranger.SendAsync([6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = TableWire.QuickPlay, ["gid"] = SamLocWire.GameId, ["aid"] = 1, ["Mu"] = 2 }]);
        Assert.Equal(2L, (long)(await stranger.NextAsync(TableWire.QuickPlay))["ri"]!["sid"]!);
        Assert.Equal(WebSocketState.Open, stranger.Socket.State);
    }

    // The last of Sunwin's own game ids (docs/cong/README.md §5).
    private const int LastSunwinGameId = 508;

    [Fact]
    public async Task The_wires_tables_name_the_games_a_host_registers_and_sunwins_names_every_one_of_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.OpenAsync();
        var games = host.Services.GetServices<ITableGame>().Select(game => game.GameId).ToHashSet();

        // Every game of Sunwin's own ids — 508 and below: a family Sunwin has not takes 601-999, a second version 2000 and up
        // (docs/cong/README.md §5) — is on its wire under that id; every game of a wire is one the host plays.
        Assert.Equal(games.Where(id => id <= LastSunwinGameId).Order(), SocketDialects.SunwinTables.Games.Select(game => game.GameId).Order());
        Assert.All(SocketDialects.SimmsJsonTables.Games, game => Assert.Contains(game.GameId, games));
        Assert.Same(SocketDialects.SimmsJsonTables, host.Services.GetRequiredService<TableWireTable>());
        Assert.Equal(TableWireKind.GenerationB, host.Services.GetRequiredService<TableServices>().Wire);
    }

    /// <summary>
    /// What a card game's C# rules say of its money is what its row of game.card_game says, for every card game a host registers and
    /// every row the migrations bring: its money model (a game of the table stack has its buy-in) and the most the house may pay into
    /// one of its rounds — Cào Rùa's three stakes (V763), none for any other game. The frame holds a round to the rules, the store and
    /// the database to the row (GAM20): apart, one refuses what the other settles.
    /// </summary>
    [Fact]
    public async Task Every_card_game_a_host_registers_has_the_money_of_its_rules_in_its_row_of_card_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.OpenAsync();
        var games = host.Services.GetServices<ITableGame>().OrderBy(game => game.GameId).ToList();

        // Cào Rùa's rules are among them, with the bound its row must carry.
        Assert.Equal(3, Assert.Single(games, game => game.GameId == CaoRuaWire.CanonicalGameId).Rules.HouseBonusStakes);
        Assert.Equal(
            string.Join(",", games.Select(game => $"{game.GameId}:{(game.Rules.BuyIn is null ? 1 : 2)}:{game.Rules.HouseBonusStakes}")),
            await db.ScalarAsync<string>(
                "SELECT string_agg(game_id || ':' || money_model || ':' || house_bonus_stakes, ',' ORDER BY game_id) FROM game.card_game"));
    }

    /// <summary>
    /// Both hosts beat until blue knows green's slot for ready — held, swept, beating within <see cref="TableHost.LiveWithin"/> — and
    /// sends <paramref name="seated"/>'s seat there: the clocks of the tests stand still between their steps, the database's does not.
    /// </summary>
    private static async Task BeatTogetherAsync(GenerationBSlice blue, GenerationBSlice green, SignedIn seated)
    {
        var rooms = blue.Services.GetRequiredService<RoomServices>().Rooms;
        var registry = blue.Services.GetRequiredService<ISeatRegistry>();
        for (var step = 0; step < 4 * (int)(TableHost.BeatEvery / TimeSpan.FromMilliseconds(250)); step++)
        {
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await registry.ReadStandingAsync(seated.PlayerId, Ct)).Value;
            if (step > 0 && await rooms.LastRoomAsync(standing, Ct) is { ServerId: 2 })
            {
                return;
            }

            await blue.StepAsync(TimeSpan.FromMilliseconds(250));
            await green.StepAsync(TimeSpan.FromMilliseconds(250));
            await Task.Delay(25, Ct);
        }

        Assert.Fail("Blue never knew green's slot for ready.");
    }

    /// <summary>
    /// The page back at its table: cmd 100's <c>lr</c> under gid 2 — no <c>sid</c> —, the join the scene sends with <c>true</c>
    /// (BS:69-74), and the 202 of a resume, <c>re:true</c> and <c>gS</c> 4 (GameBaseController.ts:63-79). Every frame it is told
    /// carries cards of its own seat and of no other: the ones the other seat holds are never in a <c>cs</c>.
    /// </summary>
    private static async Task ResumesAsync(RoomClient back, JsonObject info, long tableId, SignedIn player, string ownHand, string otherHand)
    {
        Assert.Equal($$"""{"gid":{{SamGid}},"rid":{{tableId}},"pwd":""}""", info["lr"]!.ToJsonString());
        await back.SendAsync([3, TableWire.Zone, tableId, "", true]);
        var answer = await back.NextAsync();
        Assert.Equal($"[3,true,0,{tableId},\"\"]", answer.ToJsonString());
        var resume = await back.NextAsync(TableWire.Snapshot);
        Assert.Equal(("true", 4L), (resume["re"]!.ToJsonString(), (long)resume["gS"]!));
        await back.FlushAsync();

        var uid = TableWire.Uid(player.PlayerId);
        var hidden = Codes(otherHand).ToHashSet();
        var told = 0;
        foreach (var frame in back.Seen)
        {
            foreach (var holder in Holders(frame))
            {
                told++;
                Assert.Equal(uid, (string?)holder["uid"]);
                Assert.DoesNotContain(holder["cs"]!.AsArray(), code => hidden.Contains((int)(long)code!));
            }
        }

        // It saw data: its own hand, on its own row of the resume.
        Assert.True(told > 0, "No frame carried a hand.");
        var own = resume["ps"]!.AsArray().Select(row => row!.AsObject()).Single(row => (string)row["uid"]! == uid);
        Assert.Equal(Codes(ownHand).Order(), own["cs"]!.AsArray().Select(code => (int)(long)code!).Order());
        Assert.All(resume["ps"]!.AsArray().Select(row => row!.AsObject()).Where(row => (string)row["uid"]! != uid), row => Assert.False(row.ContainsKey("cs")));
    }

    /// <summary>Every object of <paramref name="node"/>, at any depth, that carries cards in a <c>cs</c>.</summary>
    private static IEnumerable<JsonObject> Holders(JsonNode? node) => node switch
    {
        JsonObject body => (body["cs"] is JsonArray ? [body] : Array.Empty<JsonObject>()).Concat(body.SelectMany(pair => Holders(pair.Value))),
        JsonArray array => array.SelectMany(Holders),
        _ => [],
    };

    /// <summary>Both ready, the owner last: the round is dealt and held. Both answer "Không Sâm"; the deal animation runs out.</summary>
    private static async Task<long> DealAsync(GenerationBSlice host, long tableId, RoomClient owner, RoomClient guest)
    {
        await host.PastQuietAsync();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, owner, guest);
        Assert.Single(owner.Of(SamLocWire.Deal));
        Assert.Single(guest.Of(SamLocWire.Deal));
        foreach (var seat in new[] { guest, owner })
        {
            await seat.SendAsync(ClientFrames.Room(tableId, SamLocWire.Declare, Answer(declare: false)));
            await host.SettleAsync(tableId, owner, guest);
        }

        await host.StepAsync(SamLocClock.DealAnimation);
        await host.SettleAsync(tableId, owner, guest);
        return await host.Db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");
    }

    private static async Task PlayOutAsync(GenerationBSlice host, long tableId, RoomClient owner, RoomClient guest)
    {
        await owner.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play("2s")));
        await host.SettleAsync(tableId, owner, guest);
        await guest.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play("7s 7c 7d 7h")));
        await host.SettleAsync(tableId, owner, guest);
        await PlayTheRestAsync(host, tableId, owner, guest);
    }

    /// <summary>After the chop: the owner passes each time, the guest plays its singles out.</summary>
    private static async Task PlayTheRestAsync(GenerationBSlice host, long tableId, RoomClient owner, RoomClient guest)
    {
        foreach (var card in new[] { "3s", "5s", "8s", "10c", "Kd", "Ah" })
        {
            await owner.SendAsync(ClientFrames.Room(tableId, SamLocWire.Pass, Pass()));
            await host.SettleAsync(tableId, owner, guest);
            await guest.SendAsync(ClientFrames.Room(tableId, SamLocWire.Play, Play(card)));
            await host.SettleAsync(tableId, owner, guest);
        }
    }

    private static async Task<long> QuickPlayAsync(RoomClient client)
    {
        await client.SendAsync(Lobby(TableWire.QuickPlay, SamGid));
        return (long)(await client.NextAsync(TableWire.QuickPlay))["ri"]!["rid"]!;
    }

    /// <summary>[3,"Simms",rid,""] (TCF:58-86): accepted, then the table's 202. The table's id.</summary>
    private static Task<long> JoinAsync(RoomClient client, long roomId) => RoomHost.JoinAsync(client, roomId);

    /// <summary>A lobby request as the generation-B client writes it: <c>aid</c> the text "1" (MGVM:46-50), the client's gid.</summary>
    private static JsonArray Lobby(long command, int gid) =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = command, ["aid"] = "1", ["gid"] = gid }];

    /// <summary>The face of a player who never picked one: a frame of the client's atlas, given by its id.</summary>
    private static string Face(string uid) => AvatarNames.Of(AvatarNames.IdFor(long.Parse(uid, CultureInfo.InvariantCulture), null));

    private static string Picked(JsonObject row, params string[] keys) =>
        new JsonObject(keys.Select(key => KeyValuePair.Create(key, row[key]?.DeepClone()))).ToJsonString();

    /// <summary>Every coin of the ledger: what a round moves between accounts, it neither makes nor destroys.</summary>
    private static Task<long> CoinsAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT sum(balance)::bigint FROM ledger.account");

    /// <summary>
    /// The real game host of a portal — Hitclub's, the generation-B wire; Sunwin's without one — on an in-memory server over the test's
    /// database, holding <paramref name="slot"/>: everything the program registers; the clock is the test's, the deals the ones it plans.
    /// <paramref name="wires"/>, when given, stands in for the wire's table of games: a test's own mapping, never the program's.
    /// </summary>
    /// <param name="levers">The admin's levers over the deals read (<see cref="DealLevers"/>): public sign-up closed, the lab gate.</param>
    private sealed class GenerationBSlice(TestDatabase db, int slot, string? portal = "hitclub", TableWireTable? wires = null, bool levers = false) : GameHostFactory
    {
        private static readonly ClientInfo Device = new("device-0001", 4, IPAddress.Loopback, "test-agent/1.0");

        public TestDatabase Db => db;

        public StagedClock Clock { get; } = new(DateTimeOffset.UtcNow);

        public DealingSource Dealing { get; } = new();

        /// <summary>The deals of Tiến Lên the test plans: drawn before any of <see cref="Dealing"/>'s.</summary>
        public Platform.GameHost.Tests.TienLen.DealingSource TienLenDealing { get; } = new();

        /// <summary>The deals of Poker the test plans: drawn before any other.</summary>
        public Platform.GameHost.Tests.Poker.PlannedPokerDeals PokerDealing { get; } = new();

        /// <summary>The deals of Liêng the test plans: drawn after Poker's, before any other.</summary>
        public Platform.GameHost.Tests.Lieng.PlannedLiengDeals LiengDealing { get; } = new();

        /// <summary>The deals of Xì Tố the test plans: drawn after Liêng's, before any other.</summary>
        public Platform.GameHost.Tests.XiTo.PlannedXiToDeals XiToDealing { get; } = new();

        /// <summary>The deals of Mậu Binh the test plans: drawn after Xì Tố's, before Phỏm's.</summary>
        public Platform.GameHost.Tests.MauBinh.PlannedShuffle MauBinhDealing { get; } = new();

        /// <summary>The deals of Phỏm the test plans: drawn after Mậu Binh's, before any other.</summary>
        public Platform.GameHost.Tests.Phom.PlannedPhomDeals PhomDealing { get; } = new();

        /// <summary>The deals of Catte the test plans: drawn after Phỏm's, before any other.</summary>
        public Platform.GameHost.Tests.Catte.PlannedCatteDeals CatteDealing { get; } = new();

        /// <summary>The deals of Cào Rùa the test plans: drawn after Catte's, before any other.</summary>
        public Platform.GameHost.Tests.CaoRua.PlannedCaoRuaDeals CaoRuaDealing { get; } = new();

        public RoomLogs Logs { get; } = new();

        /// <summary>The database budgets of the host, counted: the clock moves on only once none is alive (<see cref="StepAsync"/>).</summary>
        public SliceBudgets Budgets => _budgets ??= new SliceBudgets(Clock);

        /// <summary>The calls of the tables' store, counted while they are under way: the clock waits for them too.</summary>
        public SliceCalls Calls => _calls ??= new SliceCalls(Clock);

        private SliceBudgets? _budgets;
        private SliceCalls? _calls;

        /// <summary>The LogIn of the card socket (LS:615-620): the access token is the credential.</summary>
        public static JsonArray LogIn(SignedIn player) =>
            [1, TableWire.Zone, "", "", new JsonObject { ["agentId"] = "1", ["accessToken"] = player.Tokens.Signature, ["reconnect"] = false }];

        /// <summary>The host up, its slot claimed and swept, round ids drawn.</summary>
        public async Task OpenAsync()
        {
            var tables = Services.GetRequiredService<TableHost>();
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (tables.Serving is null && tables.ExecuteTask is not { IsCompleted: true } && patience.Elapsed < TimeSpan.FromSeconds(20))
            {
                await StepAsync(TimeSpan.FromMilliseconds(250));
                await Task.Delay(25, Ct);
            }

            Assert.True(tables.Serving is not null, $"The host of the tables stopped before it served: {tables.ExecuteTask?.Exception?.GetBaseException()}");
            await StagedClock.InRealTimeAsync(() => Services.GetRequiredService<TableServices>().RoundIds.Left > 0, () => "The pool of round ids was never filled.");
        }

        /// <summary>
        /// Opened, the game's switch opened as an operator opens it (2002 unless named) — or left as it came in, closed, when
        /// <paramref name="open"/> is false — its slot made to serve, and the switch read so by the host itself (its
        /// <see cref="GameSwitchCache"/>, every 2 s): what a booking and a new seat are let in on.
        /// </summary>
        public async Task ServeAsync(int gameId = SamLocVariants.PairStraightsGameId, bool open = true)
        {
            await OpenAsync();
            if (open)
            {
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)gameId, open: true, "the operator", null, Ct));
            }

            var store = new CardTableStore(db.App, db.Ledger, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<CardTableStore>.Instance);
            var switched = await store.SwitchServingAsync(slot, TimeSpan.FromMinutes(10), "test", Ct);
            Assert.True(switched is ServingSwitch.Switched or ServingSwitch.AlreadyServing, $"The switch to slot {slot} answered {switched}.");
            var host = Services.GetRequiredService<TableHost>();
            await AdvanceUntilAsync(() => Task.FromResult(host.TakesNewSeats), TableHost.BeatEvery * 2, $"Slot {slot} never served.");
            await ReadSwitchAsync(gameId, open);

            // The clock's pacing sees the tables' passes: the switch just read was read in one (SwitchesAtRestAsync). And it sees
            // the host's database work: budgets of DatabaseWork were counted, calls of the tables' store were watched.
            Assert.True(((PacedSwitches)Services.GetRequiredService<IGameSwitches>()).Passes > 0, "No pass of the tables' switch reads was seen: the clock's pacing would wait on nothing.");
            Assert.True(Budgets.Armed.GetValueOrDefault("DatabaseWork") > 0, "No budget of DatabaseWork was counted: the clock's wait would wait on nothing.");
            Assert.True(Calls.Seen > 0, "No call of the tables' store was watched: the clock's wait would wait on nothing.");
        }

        /// <summary>Until the host's own read of <paramref name="gameId"/>'s switch (<see cref="GameSwitchCache"/>, every 2 s) says <paramref name="open"/>.</summary>
        public Task ReadSwitchAsync(int gameId, bool open)
        {
            var switches = Services.GetRequiredService<GameSwitchCache>();
            return AdvanceUntilAsync(
                () => Task.FromResult(open ? switches.IsOpen(gameId) : switches.ReadClosed(gameId)),
                GameSwitchCache.Period * 3,
                $"The host never read game {gameId}'s switch {(open ? "open" : "closed")}.");
        }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>The card socket, admitted by its <c>jwt</c> subprotocol (WSC:29-38), not logged in yet.</summary>
        public async Task<RoomClient> ConnectAsync(SignedIn player)
        {
            var client = Server.CreateWebSocketClient();
            client.SubProtocols.Add(SimmsJsonSocketDialect.JwtSubProtocol);
            client.SubProtocols.Add(player.Tokens.WsToken);
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, "/ws/card"), Ct);
            return new RoomClient(socket, json: true, player.PlayerId);
        }

        /// <summary>The card socket logged in: [1,true], cmd 100 (its body), 104 and 317 read.</summary>
        public async Task<(RoomClient Client, JsonObject UserInfo)> CardAsync(SignedIn player)
        {
            var client = await ConnectAsync(player);
            await client.SendAsync(LogIn(player));
            Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
            var info = await client.NextAsync(TableWire.UserInfo);
            await client.NextAsync(104);
            await client.NextAsync(317);
            return (client, info);
        }

        /// <summary>Sunwin's table path of <paramref name="slot"/>, JSON or MessagePack, its card-game zone logged in: [1,true], cmd 100 and 104 read.</summary>
        public async Task<RoomClient> SunwinAsync(SignedIn player, int slot, bool json = true)
        {
            var socket = await Server.CreateWebSocketClient().ConnectAsync(
                new Uri(Server.BaseAddress, $"/ws/cardgame-s{slot}{(json ? "-json" : "")}?token={player.Tokens.WsToken}"), Ct);
            var client = new RoomClient(socket, json, player.PlayerId);
            await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, player.Tokens.Signature));
            Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
            await client.NextAsync(TableWire.UserInfo);
            await client.NextAsync(104);
            return client;
        }

        public async Task AdvanceUntilAsync(Func<Task<bool>> there, TimeSpan limit, string never)
        {
            var step = TimeSpan.FromMilliseconds(250);
            for (var moved = TimeSpan.Zero; !await there() && moved < limit; moved += step)
            {
                await StepAsync(step);
                await Task.Delay(10, Ct);
            }

            await UntilAsync(there, never);
        }

        /// <summary>Until the database says so: a wait in real time, with patience and no meaning.</summary>
        public static async Task UntilAsync(Func<Task<bool>> there, string never)
        {
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!await there())
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(15), never);
                await Task.Delay(20, Ct);
            }
        }

        public async Task<(long Main, long Stack)> MoneyAsync(SignedIn player)
        {
            var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await Services.GetRequiredService<ISeatRegistry>().ReadStandingAsync(player.PlayerId, Ct)).Value;
            return (standing.Balances.Gold, standing.TableStack);
        }

        public Task PastQuietAsync() => StepAsync(TablePolicy.Default.SnapshotQuiet + TimeSpan.FromMilliseconds(2));

        /// <summary>
        /// The clock moved on by <paramref name="by"/> — the only way a test moves it — once the tables' read of the switches is over
        /// and nothing the host asked the database is under way (<see cref="QuietAsync"/>). Every step of these tests is shorter
        /// than a budget (5 s; the longest step is a deal's animation, 2.5 s): a query begun after the wait ends — or within the
        /// step itself, by a loop the step woke — is older than the step by less than its budget, and the next step waits for it.
        /// And once no callback of the clock is being fired (<see cref="StagedClock.AdvanceAsync"/>): an Advance that meets one fires
        /// nothing itself, and the tables' deadlines it made due could stay overdue.
        /// </summary>
        public async Task StepAsync(TimeSpan by)
        {
            await SwitchesAtRestAsync();
            await QuietAsync();
            await Clock.AdvanceAsync(by);
        }

        /// <summary>
        /// Until no budget of the host is alive but those asleep on the clock themselves (<see cref="SliceBudgets"/>), and no call of
        /// the tables' store is under way (<see cref="SliceCalls"/>): in real time, <see cref="SliceBudgets.QuietWithin"/> at the
        /// most — past it, a failure that names what never ended, never a test that hangs or moves on.
        /// </summary>
        public Task QuietAsync() =>
            SliceBudgets.QuietAsync(
                () => Budgets.Awake == 0 && Calls.InFlight == 0,
                () => $"The host's database work never came to rest within {SliceBudgets.QuietWithin.TotalSeconds:0} s of real time — the clock would cut it short. "
                    + $"Budgets alive: {string.Join("; ", Budgets.Alive)} | calls of the tables' store under way: {string.Join("; ", Calls.Flying)}",
                SliceBudgets.QuietWithin);

        /// <summary>The host's work as the clock's wait sees it: for a test that waited in vain.</summary>
        public string Describe() =>
            $"budgets alive: {string.Join("; ", Budgets.Alive)} | calls of the tables' store under way: {string.Join("; ", Calls.Flying)}"
            + $" | the tables' deadlines {Services.GetRequiredService<TableServices>().Clock.Pending}";

        /// <summary>
        /// Until the tables' read of the switches is over (<see cref="PacedSwitches"/>): then the clock may move on.
        /// <see cref="GameSwitchCache"/> dates a read's doubt on the host's clock, this test's, and takes a game read open for closed
        /// once no read has answered for <see cref="GameSwitchCache.StaleAfter"/> of it (CLAUDE.md rule 16). A read waits on the
        /// database in real time while the test moves its clock a second a beat: a few beats behind a slow read, and a game the
        /// operator never closed reads closed when a countdown runs out. Moved between passes, the clock ages no read the database
        /// has not kept waiting.
        /// </summary>
        public Task SwitchesAtRestAsync()
        {
            var switches = (PacedSwitches)Services.GetRequiredService<IGameSwitches>();
            return StagedClock.InRealTimeAsync(() => !switches.Reading, () => "The host's read of the tables' switches never ended.");
        }

        /// <summary>
        /// Everything sent has had its effect: the sockets' work loops and the table have come to rest. Each flush is a frame of
        /// the socket's budget (<see cref="SocketConnection.FrameBurst"/>), which refills on the host's clock — the test's, which
        /// stands still: the clock moves on by what each flush spends, or a round of flushes closes the socket for too many frames.
        /// </summary>
        public async Task SettleAsync(long tableId, params RoomClient[] clients)
        {
            await SwitchesAtRestAsync();
            foreach (var client in clients)
            {
                await StepAsync(SocketConnection.FrameInterval);
                await client.FlushAsync();
            }

            var directory = Services.GetRequiredService<TableHost>().Serving!.Directory;
            await StagedClock.InRealTimeAsync(() => directory.Find(tableId) is null or { Idle: true }, () => "The table never came to rest.");
            foreach (var client in clients)
            {
                await StepAsync(SocketConnection.FrameInterval);
                await client.FlushAsync();
            }
        }

        protected override FakeTimeProvider StoppingClock => Clock;

        public override async ValueTask DisposeAsync()
        {
            // Who made budgets on this clock, counted or not — a maker nobody counts shows up here —, before the stop moves the clock.
            if (Clock.BudgetMakers is { } makers)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"Budgets counted, by service: {string.Join(", ", Budgets.Armed.Select(pair => $"{pair.Key} {pair.Value}"))}; asleep on the clock within: {Budgets.Slept}; calls of the tables' store watched: {Calls.Seen}."
                    + Environment.NewLine + "Budgets made on the slice's clock, by maker:" + Environment.NewLine
                    + string.Join(Environment.NewLine, makers.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"  {pair.Value,6} {pair.Key}")));
            }

            await base.DisposeAsync();
        }

        /// <summary>
        /// The switches as the host reads them, the real store's, and whether the tables' pass of them is under way: from the read of
        /// the first table game until the last one's has answered — <see cref="GameSwitchCache"/> reads them one after the other, in the
        /// order the host lists its games (CardTableHosting). Reads of other games (a narrator's, of its own) leave it be.
        /// </summary>
        private sealed class PacedSwitches(IGameSwitches store, int first, int last) : IGameSwitches
        {
            private int _reading;
            private int _passes;

            public bool Reading => Volatile.Read(ref _reading) != 0;

            /// <summary>Passes seen from their first game to their last: a watch that saw none would let the clock move on anything.</summary>
            public int Passes => Volatile.Read(ref _passes);

            public async Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken)
            {
                if (gameId == first)
                {
                    Volatile.Write(ref _reading, 1);
                }

                try
                {
                    return await store.ReadAsync(gameId, cancellationToken);
                }
                finally
                {
                    if (gameId == last && Interlocked.Exchange(ref _reading, 0) == 1)
                    {
                        Interlocked.Increment(ref _passes);
                    }
                }
            }
        }

        /// <summary>
        /// The host's one source of chance: the Poker deals planned first, then Liêng's, then Xì Tố's, then Mậu Binh's, then Phỏm's,
        /// then Catte's, then Cào Rùa's, then Tiến Lên's, then Sâm's — a number nobody planned throws.
        /// </summary>
        private sealed class PlannedDeals(
            Platform.GameHost.Tests.Poker.PlannedPokerDeals poker,
            Platform.GameHost.Tests.Lieng.PlannedLiengDeals lieng,
            Platform.GameHost.Tests.XiTo.PlannedXiToDeals xiTo,
            Platform.GameHost.Tests.MauBinh.PlannedShuffle mauBinh,
            Platform.GameHost.Tests.Phom.PlannedPhomDeals phom,
            Platform.GameHost.Tests.Catte.PlannedCatteDeals catte,
            Platform.GameHost.Tests.CaoRua.PlannedCaoRuaDeals caoRua,
            Platform.GameHost.Tests.TienLen.DealingSource tienLen,
            DealingSource sam) : IRandomSource
        {
            public int NextBelow(int exclusiveUpperBound) =>
                poker.Left > 0 ? poker.NextBelow(exclusiveUpperBound)
                : lieng.Left > 0 ? lieng.NextBelow(exclusiveUpperBound)
                : xiTo.Left > 0 ? xiTo.NextBelow(exclusiveUpperBound)
                : mauBinh.Left > 0 ? mauBinh.NextBelow(exclusiveUpperBound)
                : phom.Left > 0 ? phom.NextBelow(exclusiveUpperBound)
                : catte.Left > 0 ? catte.NextBelow(exclusiveUpperBound)
                : caoRua.Left > 0 ? caoRua.NextBelow(exclusiveUpperBound)
                : tienLen.Left > 0 ? tienLen.NextBelow(exclusiveUpperBound)
                : sam.NextBelow(exclusiveUpperBound);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting(TableHostOptions.SlotKey, slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (portal is not null)
            {
                builder.UseSetting(Portal.ConfigurationKey, portal);
            }

            if (levers)
            {
                builder.UseSetting(Platform.Infrastructure.Identity.IdentityOptions.RegistrationOpenKey, "false");
            }

            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(Logs);
                logging.AddFilter<RoomLogs>(null, LogLevel.Error);
            });
            Clock.SleepWithin = Budgets.SleepWithin;
            Clock.BudgetMakers = new(StringComparer.Ordinal);
            builder.ConfigureTestServices(services =>
            {
                // The services that bound a query on the clock, each read for (a) its budget disposed with the query and (b) no wait on
                // the clock within it: DatabaseWork.cs:32/44/55, CardTableStore.Money.cs:1103, LobbyTables.cs:213. The keyed slot beats
                // and standing reads are stores of their own (CardTableHosting.cs:94-97). Not counted, and shown as such when the slice
                // is disposed: the leases of the round games' drivers, and a socket's admission, over before its upgrade answers.
                Budgets.Count<DatabaseWork>(services, "DatabaseWork");
                Budgets.Count<CardTableStore>(services, "CardTableStore");
                Budgets.Count<ITableSlots>(services, "CardTableStore");
                Budgets.Count<ISeatRegistry>(services, "CardTableStore");
                Budgets.Count<LobbyTables>(services, "LobbyTables");
                Calls.WatchAll<ITableMoney>(services, "money");
                Calls.WatchAll<ITableSlots>(services, "slots");
                Calls.WatchAll<ISeatRegistry>(services, "seats");
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(RetryJitter.None);
                services.AddSingleton<IRandomSource>(new PlannedDeals(PokerDealing, LiengDealing, XiToDealing, MauBinhDealing, PhomDealing, CatteDealing, CaoRuaDealing, TienLenDealing, Dealing));

                // The switches through the real store, the tables' pass of them watched: the clock waits for it (SwitchesAtRestAsync).
                services.RemoveAll<IGameSwitches>();
                services.AddSingleton<IGameSwitches>(provider =>
                {
                    var games = provider.GetServices<ITableGame>().Select(game => game.GameId).ToArray();
                    return new PacedSwitches(ActivatorUtilities.CreateInstance<GameSwitchStore>(provider), games[0], games[^1]);
                });
                if (portal is not null)
                {
                    services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(portal));
                }

                if (wires is not null)
                {
                    services.RemoveAll<TableWireTable>();
                    services.AddSingleton(wires);
                }
            });
        }
    }
}
