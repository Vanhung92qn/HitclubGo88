using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// B2b on the wire (docs/cong/go88/THIET-KE-BAN-CHOI.md §8; contract docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.5): the generation-B
/// JoinRoom that carries chips, <c>[3, "Simms", rid, pwd, null, {m}]</c> (GamePlayManager.ts:378-386), bought on the ledger as the
/// seat's own 699 after the join's snapshot — once a sitting, under its first number, with the 699's words when refused — and
/// nothing a client sends reaches the table as that buy-in.
/// </summary>
/// <remarks>
/// 🔴 TEST-ONLY MAPPING, REPLACED BY 2005 E2E OF THE GAME BÀI 2 LANE. Of the table stack, the generation-B wire serves Poker 6 alone
/// (<see cref="SocketDialects.SimmsJsonTables"/>), whose own end-to-end test buys through this same join
/// (GenerationBTablesOnPostgresTests.Poker.cs): these tests put Sunwin's Liêng — 5, a game of the table stack the host registers —
/// under the gid 5 of that wire, in the test's own table (<see cref="LiengOnGenerationB"/>), never the program's. When Liêng 2005 or
/// Xì Tố 2006 reach main, their own end-to-end tests buy through this same join (NHAT-KY, B2b).
/// </remarks>
public sealed partial class GenerationBTablesOnPostgresTests
{
    /// <summary>The wire's own games and Sunwin's Liêng under gid 5 — test-only mapping, replaced by 2005 e2e of the Game bài 2 lane.</summary>
    private static readonly TableWireTable LiengOnGenerationB =
        new(TableWireKind.GenerationB, [.. SocketDialects.SimmsJsonTables.Games, new(LiengWire.GameId, LiengWire.GameId)]);

    /// <summary>Every buy-in's transaction (CardTableStore.Stack.cs: <c>tx:card-buyin:{seat row}:{number}</c>).</summary>
    private const string BuyIns = "SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'tx:card-buyin:%'";

    /// <summary>Test-only mapping, replaced by 2005 e2e of the Game bài 2 lane: a join with chips buys them once, after its 202.</summary>
    [Fact]
    public async Task Test_only_mapping_a_join_with_chips_buys_them_after_its_snapshot_under_the_sittings_first_number_and_again_buys_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, wires: LiengOnGenerationB);
        await host.ServeAsync(LiengWire.GameId);
        var coins = await CoinsAsync(db);
        var player = await host.SignUpAsync("genbbuy01", "genbbuyshow1");
        var (client, _) = await host.CardAsync(player);

        // 307 under gid 5: the highest stake whose ten stakes (LiengGame.BuyIn) the grant covers.
        var (pool, stake) = await LiengTicketAsync(client);
        Assert.Equal(Grant, 10 * stake);

        // The page's join after its booking: accepted, its 202 with no chips, THEN the 699 of the commit (GameController.ts:291-294).
        var tableId = await JoinBuyingAsync(host, client, pool, 10 * stake);
        var row = await SeatRowAsync(db, tableId, player);
        Assert.Equal([(client.Uid, 10 * stake)], BoughtIn(client));
        Assert.True(Index(client, TableWire.Snapshot) < Index(client, TableWire.BuyIn), client.Trail);
        Assert.Equal(1, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{row}:0'"));
        Assert.Equal((0L, 10 * stake), await host.MoneyAsync(player));

        // The same join again — by the table's own id, as a page that sends its join twice: answered with the chips, nothing bought.
        Assert.Equal(tableId, await JoinBuyingAsync(host, client, tableId, 10 * stake));
        Assert.Equal([(client.Uid, 10 * stake), (client.Uid, 10 * stake)], BoughtIn(client));
        Assert.Empty(client.Of(TableWire.Error));
        Assert.Equal(1, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((0L, 10 * stake), await host.MoneyAsync(player));

        // The very frame of the first join — the pool's — again: a player seated is seated nowhere else, so the pool refuses it,
        // as it refuses any join of a seated player (TableRooms.ReadToSitAsync), and nothing is bought.
        await client.SendAsync([3, TableWire.Zone, pool, "", null, new JsonObject { ["m"] = 10 * stake }]);
        Assert.Equal(TableFrames.JoinRefused(TableWords.SeatedElsewhere).ToJsonString(), (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(tableId, client);
        Assert.Equal(2, BoughtIn(client).Length);
        Assert.Equal(1, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((0L, 10 * stake), await host.MoneyAsync(player));

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Test-only mapping, replaced by 2005 e2e of the Game bài 2 lane: below the least, above the most, more than the wallet — the
    /// 699's words, the seat sat with no chips, nothing on the ledger; the number spent, never bought again under another by the
    /// same join; the seat's own 699 buys under the next.
    /// </summary>
    [Fact]
    public async Task Test_only_mapping_a_join_whose_chips_are_refused_sits_with_none_told_the_699s_words_and_its_own_699_buys_under_the_next_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, wires: LiengOnGenerationB);
        await host.ServeAsync(LiengWire.GameId);
        var coins = await CoinsAsync(db);
        var players = new[] { await host.SignUpAsync("genbbuy11", "genbbuyshow11"), await host.SignUpAsync("genbbuy12", "genbbuyshow12"), await host.SignUpAsync("genbbuy13", "genbbuyshow13") };
        var clients = new List<RoomClient>();
        foreach (var player in players)
        {
            clients.Add((await host.CardAsync(player)).Client);
        }

        var (pool, stake) = await LiengTicketAsync(clients[0]);
        var asked = new[] { 10 * stake - 1, 100 * stake + 1, Grant + 1 };
        var words = new[] { TableWords.BuyInBelowLeast(10 * stake), TableWords.BuyInAboveMost(100 * stake), TableWords.BuyInCannotCover };
        Assert.True(Grant + 1 <= 100 * stake, "The wallet's refusal needs an amount the table would take.");
        var tableId = 0L;
        for (var index = 0; index < players.Length; index++)
        {
            tableId = await JoinBuyingAsync(host, clients[index], pool, asked[index]);
            Assert.Equal([words[index]], Told(clients[index]));
            Assert.Empty(BoughtIn(clients[index]));
            Assert.Equal((Grant, 0L), await host.MoneyAsync(players[index]));
        }

        Assert.Equal(players.Length, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL"));
        Assert.Equal(0, await db.ScalarAsync<long>(BuyIns));

        // The same join again with an amount the table takes: the sitting's first was asked — it reads its chips, none.
        var (first, firstClient) = (players[0], clients[0]);
        await host.SettleAsync(tableId, [.. clients]);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await JoinBuyingAsync(host, firstClient, tableId, 10 * stake);
        Assert.Equal([(firstClient.Uid, 0L)], BoughtIn(firstClient));
        Assert.Equal(0, await db.ScalarAsync<long>(BuyIns));

        // Its own 699 buys, under the sitting's NEXT number.
        await firstClient.SendAsync(ClientFrames.Room(tableId, TableWire.BuyIn, new JsonObject { ["m"] = 10 * stake }));
        await host.SettleAsync(tableId, firstClient);
        var row = await SeatRowAsync(db, tableId, first);
        Assert.Equal(1, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{row}:1'"));
        Assert.Equal((0L, 10 * stake), await host.MoneyAsync(first));

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Test-only mapping, replaced by 2005 e2e of the Game bài 2 lane: an <c>m</c> that is no whole amount above 0 is the 699's own
    /// "busy" — the seat sat, the store never asked, the number NOT spent: a later join of the sitting still buys under 0. A sixth
    /// element that is no object is no buy-in at all.
    /// </summary>
    [Fact]
    public async Task Test_only_mapping_a_join_whose_chips_are_no_whole_amount_is_told_busy_and_spends_no_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, wires: LiengOnGenerationB);
        await host.ServeAsync(LiengWire.GameId);
        var player = await host.SignUpAsync("genbbuy21", "genbbuyshow21");
        var (client, _) = await host.CardAsync(player);
        var (pool, stake) = await LiengTicketAsync(client);

        JsonNode?[] bad = [-1, 0, 1.5, "x", null];
        var tableId = await JoinBuyingAsync(host, client, pool, bad[0]);
        foreach (var amount in bad[1..])
        {
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(tableId, await JoinBuyingAsync(host, client, tableId, amount));
        }

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await client.SendAsync([3, TableWire.Zone, tableId, "", null, 10 * stake]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(TableWire.Snapshot);
        host.PastQuiet();
        await host.SettleAsync(tableId, client);

        Assert.Equal(Enumerable.Repeat(TableWords.Busy, bad.Length), Told(client));
        Assert.Empty(BoughtIn(client));
        Assert.Equal(0, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(player));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await JoinBuyingAsync(host, client, tableId, 10 * stake);
        var row = await SeatRowAsync(db, tableId, player);
        Assert.Equal([(client.Uid, 10 * stake)], BoughtIn(client));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{row}:0'"));
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>
    /// Test-only mapping, replaced by 2005 e2e of the Game bài 2 lane. The lead's condition 1 (B2b): the socket's buy-in at a join
    /// (<see cref="TableCommands.BuyInAtJoin"/>, −699) cannot come from a client. A room frame naming it — a number, or its digits in
    /// a string — is in no game's command table: dropped at the socket, nothing on the ledger, the socket open; the seat's 699 then
    /// buys under the sitting's FIRST number.
    /// </summary>
    [Fact]
    public async Task Test_only_mapping_a_room_frame_naming_the_sockets_buy_in_at_a_join_never_reaches_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, wires: LiengOnGenerationB);
        await host.ServeAsync(LiengWire.GameId);
        var player = await host.SignUpAsync("genbbuy31", "genbbuyshow31");
        var (client, _) = await host.CardAsync(player);
        var (pool, stake) = await LiengTicketAsync(client);
        var tableId = await JoinAsync(client, pool);
        host.PastQuiet();

        await client.SendAsync(ClientFrames.Room(tableId, TableCommands.BuyInAtJoin, new JsonObject { ["m"] = 10 * stake }));
        await client.SendAsync([5, TableWire.Zone, tableId, new JsonObject { ["cmd"] = $"{TableCommands.BuyInAtJoin}", ["m"] = 10 * stake }]);
        await host.SettleAsync(tableId, client);

        Assert.Empty(BoughtIn(client));
        Assert.Equal(0, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(player));
        Assert.Equal(WebSocketState.Open, client.Socket.State);

        await client.SendAsync(ClientFrames.Room(tableId, TableWire.BuyIn, new JsonObject { ["m"] = 10 * stake }));
        await host.SettleAsync(tableId, client);
        var row = await SeatRowAsync(db, tableId, player);
        Assert.Equal([(client.Uid, 10 * stake)], BoughtIn(client));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{row}:0'"));
        Assert.Equal(WebSocketState.Open, client.Socket.State);
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>
    /// Sunwin's wire reads nothing past a join's password (<see cref="SunwinSocketDialect.BuysInAtJoin"/>): a join of Liêng with a
    /// sixth element, in either codec, is answered as the join of four, and buys nothing — Sunwin's page buys with its 699.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sunwins_join_with_a_sixth_element_is_answered_as_the_join_of_four_and_buys_nothing(bool json)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, portal: null);
        await host.ServeAsync(LiengWire.GameId);
        var (first, second) = (await host.SignUpAsync("sunbuy01", "sunbuyshow1"), await host.SignUpAsync("sunbuy02", "sunbuyshow2"));
        using var carrying = await host.SunwinAsync(first, slot: 1, json);
        using var plain = await host.SunwinAsync(second, slot: 1, json);
        var pool = new PoolNumber(LiengWire.GameId, StakeIndex: 0, Seats: 5, CreateNew: false).Encode();

        await carrying.SendAsync([3, TableWire.Zone, pool, "", null, new JsonObject { ["m"] = 1_000 }]);
        var answer = await carrying.NextAsync();
        await carrying.NextAsync(TableWire.Snapshot);
        await plain.SendAsync(ClientFrames.Join(pool));
        Assert.Equal(answer.ToJsonString(), (await plain.NextAsync()).ToJsonString());
        var tableId = (long)answer[3]!;
        host.PastQuiet();
        await host.SettleAsync(tableId, carrying, plain);

        Assert.Empty(carrying.Of(TableWire.BuyIn));
        Assert.Empty(carrying.Of(TableWire.Error));
        Assert.Equal(0, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(first));
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>307 for Liêng under gid 5: the pool its ticket names, and the stake.</summary>
    private static async Task<(long Pool, long Stake)> LiengTicketAsync(RoomClient client)
    {
        await client.SendAsync(Lobby(TableWire.QuickPlay, LiengWire.GameId));
        var ticket = (JsonObject)(await client.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(LiengWire.GameId, (long)ticket["gid"]!);
        return ((long)ticket["rid"]!, (long)ticket["b"]!);
    }

    /// <summary>
    /// <c>[3, "Simms", rid, "", null, {m}]</c> (GamePlayManager.ts:378-386): accepted, the 202 right behind the answer, then the quiet
    /// after it and whatever the table told: the table's id.
    /// </summary>
    private static async Task<long> JoinBuyingAsync(GenerationBSlice host, RoomClient client, long roomId, JsonNode? amount)
    {
        await client.SendAsync([3, TableWire.Zone, roomId, "", null, new JsonObject { ["m"] = amount }]);
        var answer = await client.NextAsync();
        Assert.True(answer.Count == 5 && (long)answer[0]! == 3 && (bool)answer[1]!, $"Expected a join accepted, got {answer.ToJsonString()}.");
        var tableId = (long)answer[3]!;
        await client.NextAsync(TableWire.Snapshot);
        var behind = client.Seen.Count;
        host.PastQuiet();
        await host.SettleAsync(tableId, client);

        // The table's answer to the chips — its 699, or its words — may be told within the quiet of the 202, and then waits for a
        // wake of the seat's watch, which runs on its own after the clock moves (SeatWatch.WakeAfterAsync): flushed until it is read.
        await GenerationBSlice.UntilAsync(
            async () =>
            {
                host.Clock.Advance(SocketConnection.FrameInterval);
                await client.FlushAsync();
                return client.Seen.Skip(behind).Any(frame => RoomClient.CommandOf(frame) is TableWire.BuyIn or TableWire.Error);
            },
            $"The join's chips were never answered: {client.Trail}");
        return tableId;
    }

    /// <summary>Every 699 the client read: whose chips, and how many.</summary>
    private static (string Uid, long Chips)[] BoughtIn(RoomClient client) =>
        [.. client.Of(TableWire.BuyIn).Select(frame => ((string)frame["uid"]!, (long)frame["m"]!))];

    /// <summary>The words of every cmd 1 the client read.</summary>
    private static string[] Told(RoomClient client) => [.. client.Of(TableWire.Error).Select(frame => (string)frame["mgs"]!)];

    /// <summary>Where the first extension frame of <paramref name="command"/> stands among everything the client read.</summary>
    private static int Index(RoomClient client, long command) =>
        client.Seen.Select((frame, index) => (frame, index)).First(read => RoomClient.CommandOf(read.frame) == command).index;

    private static Task<long> SeatRowAsync(TestDatabase db, long tableId, SignedIn player) =>
        db.ScalarAsync<long>($"SELECT id FROM game.card_seat WHERE table_id = {tableId} AND player_id = {player.PlayerId} AND left_at IS NULL");
}
