using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.GameHost.Tests.TienLen;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The lobby of a host that holds card tables (docs/THIET-KE-P6.md §5.8; docs/HOP-DONG-TIEN-LEN.md §2): a stake's tile
/// (313) and a new table (308) in the design's order and always answered, the table list (300) with the pools' counts,
/// the invitation list (303) — and, on a host WITHOUT the tables' switch, every one of them byte for byte as before the
/// tables came. And the path real pages then take, through the real endpoint and loops of the program as it registers
/// itself: the lobby's socket → 313 → the table server's path → LogIn → JoinRoom with the pool's number → one table.
/// </summary>
public sealed class RoomTileTests
{
    private const string NoTableWords = "Chưa có bàn chơi cho game này.";
    private const string Busy = "Hệ thống đang bận, vui lòng thử lại.";
    private const string StakeNotOpen = "Mức cược này chưa mở.";
    private const string GameClosed = "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.";
    private const string VoidedWords = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    public static TheoryData<bool> Codecs => [false, true];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Without the switch: nothing moves.

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Without_the_tables_switch_the_lobby_answers_byte_for_byte_as_before_the_tables_came(bool rooms, bool json)
    {
        // A host that holds nothing of the tables — and one whose sockets reach tables a test registered by hand, without
        // the program's switch: neither has the lobby's side.
        await using var host = await RoomHost.StartAsync(tables: rooms);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        await lobby.SendAsync(Tile(LowCardPays.Id, stake: 100, seats: 2));
        await lobby.NextAsync();
        Assert.Equal(Encoded(ServerFrames.NoTable(313, ZoneCommands.NoTableYetMessage), json), lobby.SeenBytes[^1]);
        await lobby.SendAsync(NewTable(LowCardPays.Id, stake: 100, seats: 2));
        await lobby.NextAsync();
        Assert.Equal(Encoded(ServerFrames.NoTable(308, ZoneCommands.NoTableYetMessage), json), lobby.SeenBytes[^1]);
        await lobby.SendAsync(TableList(LowCardPays.Id));
        await lobby.NextAsync();
        Assert.Equal(Encoded(ServerFrames.TableList([]), json), lobby.SeenBytes[^1]);

        // 303 is not served there: ignored, as it was.
        await lobby.SendAsync(Invitations());
        Assert.Empty(await lobby.FlushAsync());
        Assert.Null(host.Services.GetService<LobbyTables>());
    }

    // ---- With it: the design's order.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_stake_of_the_games_list_is_answered_with_its_pool_at_a_table_of_two_and_at_a_table_of_four(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        // The stake by its PLACE in the game's own list; the size as the tile names it.
        await lobby.SendAsync(Tile(LowCardPays.Id, stake: 500, seats: 2));
        await lobby.NextAsync();
        var two = new PoolNumber(LowCardPays.Id, StakeIndex: 1, Seats: 2, CreateNew: false).Encode();
        Assert.Equal(Encoded(TableFrames.TableFound(313, new TableTicket(two, 1, LowCardPays.Id, 500, 2)), json), lobby.SeenBytes[^1]);
        Assert.Equal($$$"""[5,{"cmd":313,"ri":{"rid":{{{two}}},"sid":1,"gid":98,"b":500,"Mu":2}}]""", lobby.Seen[^1].ToJsonString());

        await lobby.SendAsync(Tile(LowCardPays.Id, stake: 100, seats: 4));
        var ri = (await lobby.NextAsync(313))["ri"]!;
        Assert.Equal(new PoolNumber(LowCardPays.Id, StakeIndex: 0, Seats: 4, CreateNew: false).Encode(), (long)ri["rid"]!);
        Assert.Equal((4L, 1L), ((long)ri["Mu"]!, (long)ri["sid"]!));

        // gid a NUMBER (the client tests it with ===), and the room a pool's number, never a table's own.
        Assert.Equal(JsonValueKind.Number, ri["gid"]!.GetValueKind());
        Assert.True((long)ri["rid"]! >= TableWire.FirstPoolNumber);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_new_table_is_its_pool_marked_new_and_one_with_a_password_reads_its_sentence(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        await lobby.SendAsync(NewTable(LowCardPays.Id, stake: 500, seats: 4));
        var ri = (await lobby.NextAsync(308))["ri"]!;
        Assert.Equal(new PoolNumber(LowCardPays.Id, StakeIndex: 1, Seats: 4, CreateNew: true).Encode(), (long)ri["rid"]!);

        await lobby.SendAsync(NewTable(LowCardPays.Id, stake: 500, seats: 4, password: "1234"));
        Assert.Equal("Bàn có mật khẩu chưa được hỗ trợ.", (string)(await lobby.NextAsync(308))["mgs"]!);
    }

    public static TheoryData<string, string, string> NotServed => new()
    {
        { "three seats", """{"cmd":313,"gid":98,"aid":1,"b":100,"Mu":3}""", StakeNotOpen },
        { "no size", """{"cmd":313,"gid":98,"aid":1,"b":100}""", StakeNotOpen },
        { "a size that is no number", """{"cmd":313,"gid":98,"aid":1,"b":100,"Mu":"2"}""", StakeNotOpen },
        { "a stake outside the list", """{"cmd":313,"gid":98,"aid":1,"b":1000,"Mu":2}""", StakeNotOpen },
        { "a stake of another game's list", """{"cmd":313,"gid":97,"aid":1,"b":500,"Mu":2}""", StakeNotOpen },
        { "no stake", """{"cmd":313,"gid":98,"aid":1,"Mu":2}""", StakeNotOpen },
        { "a stake that is no number", """{"cmd":313,"gid":98,"aid":1,"b":"100","Mu":2}""", StakeNotOpen },
        { "a stake of nothing", """{"cmd":313,"gid":98,"aid":1,"b":0,"Mu":2}""", StakeNotOpen },
        { "a game the host's tables do not serve", """{"cmd":313,"gid":1,"aid":1,"b":100,"Mu":2}""", NoTableWords },
        { "a game that is no number", """{"cmd":313,"gid":"98","aid":1,"b":100,"Mu":2}""", NoTableWords },
        { "no game", """{"cmd":313,"aid":1,"b":100,"Mu":2}""", NoTableWords },
    };

    [Theory]
    [MemberData(nameof(NotServed))]
    public async Task What_a_game_does_not_serve_reads_sentence_c_and_a_game_without_tables_reads_what_it_read_before(string what, string body, string words)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, lobby: true);

        await lobby.SendAsync([6, TableWire.Zone, "channelPlugin", JsonNode.Parse(body)]);

        Assert.True(words == (string?)(await lobby.NextAsync(313))["mgs"], what);

        // The overlay is down, and the very next tile, one the game serves, has its room.
        await lobby.SendAsync(Tile(LowCardPays.Id, stake: 100, seats: 2));
        Assert.Equal(1L, (long)(await lobby.NextAsync(313))["ri"]!["sid"]!);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_closed_game_reads_sentence_b_and_no_table_server_that_takes_new_seats_reads_d_the_slot_marked_serving_takes_them(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        // The game's switch, as the lobby read it last.
        host.Serving.Games = [new GameSwitch(LowCardPays.Id, Open: false), new GameSwitch(TakeTurns.Id, Open: true)];
        Assert.Equal(GameClosed, await WordsAsync(lobby, LowCardPays.Id));
        Assert.Equal(1L, (long)(await RoomAsync(lobby, TakeTurns.Id))["sid"]!);

        // A game with no switch row at all is closed.
        await AgainAsync(host, () => host.Serving.Games = [new GameSwitch(TakeTurns.Id, Open: true)]);
        Assert.Equal(GameClosed, await WordsAsync(lobby, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Games = [new GameSwitch(LowCardPays.Id, Open: true)]);

        // No slot marked serving: nobody takes new seats — not this host's own, whose door serves and whose slot is held,
        // swept and beating (the first tables-switch of a deployment runs before anybody plays; a host whose slot is not
        // serving refuses the join). A retiring slot neither.
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(1, SlotState.Stopped, 1, held: true, swept: true)]);
        Assert.Equal(SlotPathAnswer.Serve, host.Door.Answer);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(1, SlotState.Retiring, 1, held: true, swept: true)]);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));

        // The slot the deployment marks serving takes the new seats — the other colour's here.
        await AgainAsync(host, () => host.Serving.Slots =
            [ScriptedServing.Slot(1, SlotState.Retiring, 1, held: true, swept: true), ScriptedServing.Slot(2, SlotState.Serving, 7, held: true, swept: true)]);
        Assert.Equal(2L, (long)(await RoomAsync(lobby, LowCardPays.Id))["sid"]!);

        // ...once it is swept, while its host beats — a heartbeat no older than the store's own rule of a ready slot —,
        // and below its most open tables.
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(2, SlotState.Serving, 7, held: true, swept: false)]);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Slots =
            [ScriptedServing.Slot(2, SlotState.Serving, 7, held: true, swept: true, heartbeat: CardTableStore.HeartbeatFreshFor + TimeSpan.FromMilliseconds(1))]);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(2, SlotState.Serving, 7, held: true, swept: true, heartbeat: CardTableStore.HeartbeatFreshFor)]);
        Assert.Equal(2L, (long)(await RoomAsync(lobby, LowCardPays.Id))["sid"]!);
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(2, SlotState.Serving, 7, held: true, swept: true, openTables: LobbyTables.MostOpenTables)]);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));

        // A lobby that cannot read the slots answers busy, never a room it is not sure of.
        await AgainAsync(host, () => host.Serving.Unavailable = true);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_notice_the_player_has_not_read_comes_first_and_is_marked_shown_the_next_tap_goes_on(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        var id = host.Bench.Book.Notify(1001, VoidedWords);

        Assert.Equal(VoidedWords, await WordsAsync(lobby, LowCardPays.Id));
        await host.SettleAsync(lobby);
        Assert.Equal([id], Assert.Single(host.Bench.Book.Marked));

        Assert.Equal(1L, (long)(await RoomAsync(lobby, LowCardPays.Id))["sid"]!);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_player_with_a_seat_is_sent_back_to_it_whichever_tile_and_to_a_table_of_another_slot_only_while_it_lives(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        var (seated, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        // Another game's tile: back to the seat — its table's own id, its game, its stake and size.
        var ri = await RoomAsync(lobby, TakeTurns.Id, stake: 1_000);
        Assert.Equal($$"""{"rid":{{tableId}},"sid":1,"gid":98,"b":100,"Mu":2}""", ri.ToJsonString());
        seated.Dispose();

        // A seat at a table of slot 2: sent there while that slot is held and swept under the table's epoch.
        var other = host.Bench.Store.OpenTable(new SlotClaim(2, 4, Guid.NewGuid()), LowCardPays.Id, 500, 4);
        host.Bench.Store.LeaveRow(new SeatKey(other, 2, 1002));
        using var elsewhere = await host.LogInAsync(1002, json, lobby: true);
        await AgainAsync(host, () => host.Serving.Slots =
            [ScriptedServing.Slot(1, SlotState.Stopped, 1, held: true, swept: true), ScriptedServing.Slot(2, SlotState.Retiring, 4, held: true, swept: true)]);
        Assert.Equal($$"""{"rid":{{other}},"sid":2,"gid":98,"b":500,"Mu":4}""", (await RoomAsync(elsewhere, LowCardPays.Id)).ToJsonString());

        // Not under another epoch, not while its host has stopped beating, and not while nobody holds the slot: busy —
        // never a room at a dead table.
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(2, SlotState.Serving, 5, held: true, swept: true)]);
        Assert.Equal(Busy, await WordsAsync(elsewhere, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Slots =
            [ScriptedServing.Slot(2, SlotState.Retiring, 4, held: true, swept: true, heartbeat: CardTableStore.HeartbeatFreshFor + TimeSpan.FromMilliseconds(1))]);
        Assert.Equal(Busy, await WordsAsync(elsewhere, LowCardPays.Id));
        await AgainAsync(host, () => host.Serving.Slots = [ScriptedServing.Slot(2, SlotState.Serving, 4, held: false, swept: true)]);
        Assert.Equal(Busy, await WordsAsync(elsewhere, LowCardPays.Id));
        Assert.True(host.Bench.Store.HasOpenSeat(1002));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Table_money_without_a_seat_reads_sentence_v_and_a_balance_below_the_hold_reads_sentence_a(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        host.Bench.Store.SetStack(1001, 300);
        Assert.Equal(TableWords.StrandedStack, await WordsAsync(lobby, LowCardPays.Id));
        Assert.Contains(host.Logs.Errors, line => line.StartsWith("A stake's tile of player 1001 found a table stack of 300 and no seat", StringComparison.Ordinal));

        // LowCardPays holds the stake once a seat dealt beside another: 100 at a table of two.
        host.Bench.Store.SetStack(1001, 0);
        host.Bench.Store.SetMain(1001, 99);
        Assert.Equal("Bạn cần tối thiểu 100 để vào bàn mức cược 100.", await WordsAsync(lobby, LowCardPays.Id));
        host.Bench.Store.SetMain(1001, 100);
        Assert.Equal(1L, (long)(await RoomAsync(lobby, LowCardPays.Id))["sid"]!);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_game_with_a_single_table_size_takes_that_size_whatever_Mu_says(bool json)
    {
        // Phỏm and Mậu Binh have one table size and their client sends Mu:0 (GamePlayManager.ts:161-173): the tile joins
        // at the sole size. A game with a CHOICE (the toy games' 2 or 4) still needs a size it serves — the NotServed cases.
        var oneSize = new LowCardPays(new ToyFaults { RulesAs = rules => rules with { TableSizes = [4] } });
        await using var host = await RoomHost.StartAsync(tiles: true, games: [oneSize]);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        await lobby.SendAsync(Tile(LowCardPays.Id, stake: 100, seats: 0));
        var ri = (await lobby.NextAsync(313))["ri"]!;
        Assert.Equal(4L, (long)ri["Mu"]!);
        Assert.Equal(new PoolNumber(LowCardPays.Id, StakeIndex: 0, Seats: 4, CreateNew: false).Encode(), (long)ri["rid"]!);

        // Mu left out of the body entirely: the sole size still.
        await lobby.SendAsync([6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 313, ["gid"] = LowCardPays.Id, ["aid"] = 1, ["b"] = 100 }]);
        Assert.Equal(4L, (long)(await lobby.NextAsync(313))["ri"]!["Mu"]!);
    }

    [Fact]
    public async Task A_tile_is_always_answered_a_read_that_failed_over_its_players_budget_and_from_a_zone_not_logged_in()
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, lobby: true);

        // The player's standing could not be read: busy.
        host.Bench.Book.FailStandings(1);
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id));

        // Five at once, then one a second — the player's, over every socket it holds: the sixth is answered, busy.
        using var second = await host.LogInAsync(1001, json: true, lobby: true);
        for (var tap = 2; tap <= 5; tap++)
        {
            Assert.Equal(1L, (long)(await RoomAsync(tap % 2 == 0 ? lobby : second, LowCardPays.Id))["sid"]!);
        }

        Assert.Equal(Busy, await WordsAsync(second, LowCardPays.Id));
        Assert.Equal(Busy, await WordsAsync(lobby, LowCardPays.Id, create: true));
        host.Clock.Advance(TableTileCommand.Budget.Interval);
        Assert.Equal(1L, (long)(await RoomAsync(lobby, LowCardPays.Id))["sid"]!);

        // A socket whose zone is not logged in: answered too — the words of an ended session.
        using var stranger = await host.ConnectAsync(1002, lobby: true);
        Assert.Equal(IdentityMessages.SessionEnded, await WordsAsync(stranger, LowCardPays.Id));
    }

    // ---- The table list.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_table_list_is_a_row_a_pool_with_players_of_a_stake_and_size_the_game_serves_read_once_every_two_seconds(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        host.Bench.Book.Pools = game => game == LowCardPays.Id
            ? [new PoolCount(500, 4, 3), new PoolCount(100, 2, 1), new PoolCount(1_000, 2, 2), new PoolCount(100, 3, 1), new PoolCount(500, 2, 0)]
            : [];

        await lobby.SendAsync(TableList(LowCardPays.Id));
        var list = await lobby.NextAsync(300);

        var two = new PoolNumber(LowCardPays.Id, 0, 2, CreateNew: false).Encode();
        var four = new PoolNumber(LowCardPays.Id, 1, 4, CreateNew: false).Encode();
        Assert.Equal(
            $$$"""{"cmd":300,"rs":[{"inc":0,"gid":98,"rid":{{{two}}},"b":100,"sid":1,"Mu":2,"uC":1,"mM":100,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false},{"inc":0,"gid":98,"rid":{{{four}}},"b":500,"sid":1,"Mu":4,"uC":3,"mM":1500,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}""",
            list.ToJsonString());

        // Every lobby within two seconds reads what one read said.
        using var other = await host.LogInAsync(1002, json, lobby: true);
        await other.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(list.ToJsonString(), (await other.NextAsync(300)).ToJsonString());
        Assert.Equal(1, host.Bench.Book.PoolReads);

        // Then it is read again — and a read that fails leaves the counts read last.
        host.Clock.Advance(LobbyTables.PoolsFor);
        host.Bench.Book.Pools = _ => null;
        await lobby.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(list.ToJsonString(), (await lobby.NextAsync(300)).ToJsonString());
        Assert.Equal(2, host.Bench.Book.PoolReads);

        // A game the host's tables do not serve: the empty list, as before.
        await lobby.SendAsync(TableList(1));
        Assert.Equal("""{"cmd":300,"rs":[]}""", (await lobby.NextAsync(300)).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_table_list_of_a_game_whose_client_draws_only_the_stakes_it_is_sent_has_a_row_for_every_stake_it_serves(bool json)
    {
        // Mậu Binh and Phỏm: the client draws a tile for a stake a row names and for no other (TableListView.ts:390-412) —
        // a stake nobody sits at is a row with uC 0, or no tile at all.
        var everyStake = new LowCardPays(new ToyFaults { RulesAs = rules => rules with { TableSizes = [4], Listing = TableListing.EveryStake } });
        await using var host = await RoomHost.StartAsync(tiles: true, games: [everyStake]);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        host.Bench.Book.Pools = game => game == LowCardPays.Id
            ? [new PoolCount(500, 4, 3), new PoolCount(100, 2, 1), new PoolCount(1_000, 4, 2)]
            : [];

        var hundred = new PoolNumber(LowCardPays.Id, StakeIndex: 0, Seats: 4, CreateNew: false).Encode();
        var fiveHundred = new PoolNumber(LowCardPays.Id, StakeIndex: 1, Seats: 4, CreateNew: false).Encode();
        string Rows(int atHundred, int atFiveHundred) =>
            $$$"""{"cmd":300,"rs":[{"inc":0,"gid":98,"rid":{{{hundred}}},"b":100,"sid":1,"Mu":4,"uC":{{{atHundred}}},"mM":300,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false},{"inc":0,"gid":98,"rid":{{{fiveHundred}}},"b":500,"sid":1,"Mu":4,"uC":{{{atFiveHundred}}},"mM":1500,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}""";

        // Every stake of the size served, in order; what is counted at a size or a stake the game does not serve is not.
        await lobby.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(Rows(0, 3), (await lobby.NextAsync(300)).ToJsonString());

        // Nobody seated anywhere: a row a stake all the same.
        host.Clock.Advance(LobbyTables.PoolsFor);
        host.Bench.Book.Pools = _ => [];
        await lobby.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(Rows(0, 0), (await lobby.NextAsync(300)).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_table_list_of_a_game_that_buys_in_is_a_row_a_table_and_a_row_its_pool_for_a_stake_and_size_no_table_has(bool json)
    {
        // Liêng (docs/HOP-DONG-LIENG.md §2.2): the client lists TABLES, and adds its own "create a table" row for each stake
        // a row names (TableListView.ts:321-345) — so a stake with no table is a row all the same: its pool's.
        await using var host = await RoomHost.StartAsync(tiles: true, games: [BuysIn()]);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        await lobby.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(BuyInRows((BuyInPool(0), 100, 0), (BuyInPool(1), 500, 0)), (await lobby.NextAsync(300)).ToJsonString());

        // Two tables at the first stake — the second a new one — are a row each, in the place of their pool's.
        var (first, firstTable) = await host.SitAsync(1002, LowCardPays.Id, json, seats: 4);
        using var second = await host.LogInAsync(1003, json);
        var secondTable = await RoomHost.JoinAsync(second, TableBench.Pool(LowCardPays.Id, seats: 4, createNew: true));
        host.Clock.Advance(LobbyTables.PoolsFor);

        await lobby.SendAsync(TableList(LowCardPays.Id));
        Assert.Equal(BuyInRows((firstTable, 100, 1), (secondTable, 100, 1), (BuyInPool(1), 500, 0)), (await lobby.NextAsync(300)).ToJsonString());
        first.Dispose();
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_table_list_shows_the_seats_taken_and_nothing_more_and_a_pool_nobody_sits_in_is_no_row(bool json)
    {
        // docs/THIET-KE-BOT-GAME-BAI.md §4.6: what a pool shows is who sits there — the bots that sit there among them, as
        // anybody: nothing is added (the owner 2026-10-29: "hiển thị bao nhiêu thì bot ngồi chờ sẵn bấy nhiêu").
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        host.Bench.Book.Pools = game => game == LowCardPays.Id ? [new PoolCount(500, 4, 3)] : [];

        await lobby.SendAsync(TableList(LowCardPays.Id));

        var fiveHundred = new PoolNumber(LowCardPays.Id, 1, 4, CreateNew: false).Encode();
        Assert.Equal(
            $$$"""{"cmd":300,"rs":[{"inc":0,"gid":98,"rid":{{{fiveHundred}}},"b":500,"sid":1,"Mu":4,"uC":3,"mM":1500,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}""",
            (await lobby.NextAsync(300)).ToJsonString());
        Assert.Empty(host.Bench.Directory.Look());
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_game_that_lists_every_stake_sends_a_row_a_stake_each_with_its_seats_taken(bool json)
    {
        var everyStake = new LowCardPays(new ToyFaults { RulesAs = rules => rules with { TableSizes = [4], Listing = TableListing.EveryStake } });
        await using var host = await RoomHost.StartAsync(tiles: true, games: [everyStake]);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        host.Bench.Book.Pools = game => game == LowCardPays.Id ? [new PoolCount(500, 4, 3)] : [];

        await lobby.SendAsync(TableList(LowCardPays.Id));

        var hundred = new PoolNumber(LowCardPays.Id, StakeIndex: 0, Seats: 4, CreateNew: false).Encode();
        var fiveHundred = new PoolNumber(LowCardPays.Id, StakeIndex: 1, Seats: 4, CreateNew: false).Encode();
        Assert.Equal(
            $$$"""{"cmd":300,"rs":[{"inc":0,"gid":98,"rid":{{{hundred}}},"b":100,"sid":1,"Mu":4,"uC":0,"mM":300,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false},{"inc":0,"gid":98,"rid":{{{fiveHundred}}},"b":500,"sid":1,"Mu":4,"uC":3,"mM":1500,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}""",
            (await lobby.NextAsync(300)).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_page_of_a_game_that_buys_in_books_on_the_table_servers_socket_joins_the_id_it_was_booked_buys_its_chips_and_gives_a_booking_back(bool json)
    {
        // Liêng's path (docs/HOP-DONG-LIENG.md §2.3, §4.3, §6): a row tapped — 315 on the table server's socket; the slider
        // for tfb; "VÀO BÀN" joins the id the booking answered; the snapshot; 699 with the slider's amount.
        await using var host = await RoomHost.StartAsync(tiles: true, games: [BuysIn()]);
        host.Bench.Store.StackGames.Add(LowCardPays.Id);
        using var page = await host.LogInAsync(1001, json);

        await page.SendAsync(Book(BuyInPool(0)));
        var tableId = (long)(await page.NextAsync(TableWire.BookRoom))["rid"]!;
        Assert.InRange(tableId, 1, TableWire.FirstPoolNumber - 1);
        Assert.Equal(
            Encoded(TableFrames.Booked(new TableTicket(tableId, 1, LowCardPays.Id, 100, 4, LeastBuyIn: 1_000, MostBuyIn: 10_000), TablePolicy.Default.Booking), json),
            page.SeenBytes[^1]);

        await page.SendAsync(ClientFrames.Join(tableId));
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await page.NextAsync()).ToJsonString());
        await page.NextAsync(TableWire.Snapshot);
        host.PastQuiet();
        await page.SendAsync(ClientFrames.Room(tableId, TableWire.BuyIn, new JsonObject { ["m"] = 5_000 }));
        Assert.Equal("""{"cmd":699,"uid":"1001","m":5000}""", (await page.NextAsync(TableWire.BuyIn)).ToJsonString());
        Assert.Equal((RoomHost.Funds - 5_000, 5_000L), (host.Bench.Store.MainOf(1001), host.Bench.Store.StackOf(1001)));

        // Another page books a row of that table and closes its slider: 316 — nothing answers it — and the place is free.
        using var other = await host.LogInAsync(1002, json);
        await other.SendAsync(Book(tableId));
        Assert.Equal(tableId, (long)(await other.NextAsync(TableWire.BookRoom))["rid"]!);
        await host.Bench.QuietAsync();
        Assert.Equal([1002L], host.Bench.Directory.Find(tableId)!.Glance.Reserved);
        await other.SendAsync(Unbook(tableId));
        Assert.Empty(await other.FlushAsync());
        await host.Bench.QuietAsync();
        Assert.Empty(host.Bench.Directory.Find(tableId)!.Glance.Reserved);

        // A row of a table that is gone reads its words, as cmd 1 at the table list (TableViewController.ts:445).
        await other.SendAsync(Book(47_000));
        await other.NextAsync(TableWire.Error);
        Assert.Equal(Encoded(TableFrames.Error(TableWords.TableGone), json), other.SeenBytes[^1]);
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Quick_play_of_a_game_that_buys_in_is_the_pool_of_the_highest_stake_whose_least_buy_in_the_balance_covers(bool json)
    {
        // Liêng's "chơi ngay" (docs/HOP-DONG-LIENG.md §2.3): {cmd:307, gid, aid:1} — no stake, no size. The answer is the ri
        // of a pool with its mMBI and MMBI, which the page books (315) as a row tapped (TableViewController.ts:418-433).
        await using var host = await RoomHost.StartAsync(tiles: true, games: [BuysIn()]);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        // A balance that covers the least buy-in of both stakes (1.000 and 5.000): the higher.
        await lobby.SendAsync(QuickPlay(LowCardPays.Id));
        await lobby.NextAsync(TableWire.QuickPlay);
        Assert.Equal(
            Encoded(TableFrames.TableFound(TableWire.QuickPlay, new TableTicket(BuyInPool(1), 1, LowCardPays.Id, 500, 4, LeastBuyIn: 5_000, MostBuyIn: 50_000)), json),
            lobby.SeenBytes[^1]);

        // One short of the higher's least: the lower; short of every least: sentence a, with the lowest stake's.
        host.Bench.Store.Fund(1001, 4_999);
        await lobby.SendAsync(QuickPlay(LowCardPays.Id));
        Assert.Equal(BuyInPool(0), (long)(await lobby.NextAsync(TableWire.QuickPlay))["ri"]!["rid"]!);
        host.Bench.Store.Fund(1001, 999);
        await lobby.SendAsync(QuickPlay(LowCardPays.Id));
        Assert.Equal(TableWords.NeedsAtLeast(1_000, 100), (string)(await lobby.NextAsync(TableWire.QuickPlay))["mgs"]!);
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Quick_play_takes_the_size_Mu_names_or_the_games_first_and_the_highest_stake_whose_hold_the_balance_covers(bool json)
    {
        // Sâm and Tiến Lên send Mu with 307 (GamePlayManager.ts:182-184); the others do not. The hold of the toy game is
        // the stake for each other seat: 100 and 500 at a table of two, 300 and 1.500 at a table of four.
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        host.Bench.Store.Fund(1001, 1_499);

        await lobby.SendAsync(QuickPlay(LowCardPays.Id, seats: 4));
        await lobby.NextAsync(TableWire.QuickPlay);
        var four = new PoolNumber(LowCardPays.Id, StakeIndex: 0, Seats: 4, CreateNew: false).Encode();
        Assert.Equal(Encoded(TableFrames.TableFound(TableWire.QuickPlay, new TableTicket(four, 1, LowCardPays.Id, 100, 4)), json), lobby.SeenBytes[^1]);

        await lobby.SendAsync(QuickPlay(LowCardPays.Id));
        var two = new PoolNumber(LowCardPays.Id, StakeIndex: 1, Seats: 2, CreateNew: false).Encode();
        Assert.Equal(two, (long)(await lobby.NextAsync(TableWire.QuickPlay))["ri"]!["rid"]!);

        // A size the game does not serve is sentence c, as on a tile.
        await lobby.SendAsync(QuickPlay(LowCardPays.Id, seats: 3));
        Assert.Equal(TableWords.StakeNotOpen, (string)(await lobby.NextAsync(TableWire.QuickPlay))["mgs"]!);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_invitation_list_is_always_answered_empty_logged_in_or_not(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        using var stranger = await host.ConnectAsync(1002, json, lobby: true);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        foreach (var client in new[] { stranger, lobby })
        {
            await client.SendAsync(Invitations());
            await client.NextAsync();
            Assert.Equal(Encoded(TableFrames.NobodyToInvite(), json), client.SeenBytes[^1]);
        }
    }

    // ---- The path of real pages, on the program as it registers itself with the switch on.

    public static TheoryData<int, bool> Tables => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task With_the_switch_pages_go_from_the_lobbys_tile_to_one_table_of_two_or_of_four_on_the_table_servers_path(int seats, bool json)
    {
        await using var host = new LobbySliceHost();
        await host.OpenAsync();
        using var realtime = new MeterRecorder(host.Services.GetRequiredService<RealtimeMetrics>().Meter);
        var path = json ? "cardgame-s1-json" : "cardgame-s1";
        var seated = new List<(RoomClient Client, long TableId, JsonObject Snapshot)>();
        foreach (var player in Enumerable.Range(1001, seats).Select(id => (long)id))
        {
            // The lobby: logged in on the lobby's path, no room to go back to. The tile of 1.000.
            using var lobby = await host.OpenAsync(json ? "cardgame-json" : "cardgame", player, json);
            Assert.False((await RoomHost.LogInAsync(lobby)).ContainsKey("lr"));
            await lobby.SendAsync(Tile(TienLenWire.GameId, stake: 1_000, seats: seats));
            var found = await lobby.NextAsync(TableWire.QuickPlayWithBet);
            Assert.True(found["ri"] is JsonObject, $"Expected a room, got {found.ToJsonString(Unescaped)}.");
            var ri = found["ri"]!.AsObject();

            // ri as the page reads it: Tiến Lên's pool of the third stake at that size, on table server 1.
            var pool = new PoolNumber(TienLenWire.GameId, StakeIndex: 2, Seats: seats, CreateNew: false).Encode();
            Assert.Equal($$"""{"rid":{{pool}},"sid":1,"gid":1,"b":1000,"Mu":{{seats}}}""", ri.ToJsonString());

            // The page closes the lobby's socket and opens the table server's of ri.sid — the path get-bid's servers[]
            // names for that id — logs in there, and sends JoinRoom with the pool's number.
            lobby.Dispose();
            var table = await host.OpenAsync(path, player, json);
            Assert.False((await RoomHost.LogInAsync(table)).ContainsKey("lr"));
            await table.SendAsync(ClientFrames.Join((long)ri["rid"]!));
            var answer = await table.NextAsync();
            Assert.True(answer.Count == 5 && (long)answer[0]! == 3 && (bool)answer[1]!, $"Expected a join accepted, got {answer.ToJsonString()}.");
            var tableId = (long)answer[3]!;
            Assert.InRange(tableId, 1, TableWire.FirstPoolNumber - 1);
            seated.Add((table, tableId, await table.NextAsync(TableWire.Snapshot)));
        }

        // One table for all of them: the last page's snapshot shows every seat, at the stake of the tile.
        Assert.All(seated, seat => Assert.Equal(seated[0].TableId, seat.TableId));
        Assert.Equal(Enumerable.Range(1001, seats).Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)), seated[^1].Snapshot["ps"]!.AsArray().Select(seat => (string)seat!["uid"]!).Order());
        Assert.Equal(1_000L, (long)seated[^1].Snapshot["b"]!);
        Assert.Equal(seats, host.Store.OpenSeats);

        // Every login and every tile read where its player stands from the store below seam 1 — none gave the read up.
        Assert.Equal((3.0 * seats, 0.0), (realtime.Sum("realtime.standing.reads", "read"), realtime.Sum("realtime.standing.reads", "unread")));
        Assert.Empty(host.Logs.Errors);
        foreach (var (client, _, _) in seated)
        {
            client.Dispose();
        }
    }

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The tile's frame as the client writes it (GamePlayManager.ts:161-173): gid, aid 1, the stake as a number, Mu.</summary>
    private static JsonArray Tile(int gameId, long stake, int seats) =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 313, ["gid"] = gameId, ["aid"] = 1, ["b"] = stake, ["Mu"] = seats }];

    /// <summary>The "create a table" popup's frame (GamePlayManager.ts:189-203).</summary>
    private static JsonArray NewTable(int gameId, long stake, int seats, string password = "") =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 308, ["gid"] = gameId, ["aid"] = 1, ["b"] = stake, ["Mu"] = seats, ["pwd"] = password, ["iJ"] = false }];

    /// <summary>Quick play's frame (GamePlayManager.ts:175-187): gid, aid 1 — and Mu from Sâm and Tiến Lên only.</summary>
    private static JsonArray QuickPlay(int gameId, int? seats = null) =>
        [6, TableWire.Zone, "channelPlugin", seats is { } mu
            ? new JsonObject { ["cmd"] = 307, ["gid"] = gameId, ["aid"] = 1, ["Mu"] = mu }
            : new JsonObject { ["cmd"] = 307, ["gid"] = gameId, ["aid"] = 1 }];

    /// <summary>The table list's frame (GamePlayManager.ts:513-523).</summary>
    private static JsonArray TableList(int gameId) => [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 300, ["gid"] = gameId, ["aid"] = 1 }];

    /// <summary>BOOK_ROOM as the client writes it (GamePlayManager.ts:44-52): rid a number.</summary>
    private static JsonArray Book(long roomId) => [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 315, ["rid"] = roomId }];

    /// <summary>CANCEL_BOOKING_ROOM as the client writes it (AloneBookRoomView.ts:141-146).</summary>
    private static JsonArray Unbook(long roomId) => [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 316, ["rid"] = roomId }];

    /// <summary>The low-card game as a game that buys in, its tables listed one by one (Liêng): tables of four, chips from 10 to 100 stakes.</summary>
    private static LowCardPays BuysIn() => new(new ToyFaults
    {
        RulesAs = rules => rules with { TableSizes = [4], BuyIn = new BuyInRules(LeastStakes: 10, MostStakes: 100), Listing = TableListing.EveryTable },
    });

    /// <summary>The pool of the buy-in game's stake at <paramref name="stakeIndex"/>, at a table of four.</summary>
    private static long BuyInPool(int stakeIndex) => new PoolNumber(LowCardPays.Id, stakeIndex, Seats: 4, CreateNew: false).Encode();

    /// <summary>The table list of the buy-in game: each row on table server 1, mM and mMBI 10 stakes, MMBI 100.</summary>
    private static string BuyInRows(params (long RoomId, long Stake, int Seated)[] rows) =>
        $$"""{"cmd":300,"rs":[{{string.Join(",", rows.Select(row =>
            $$"""{"inc":0,"gid":98,"rid":{{row.RoomId}},"b":{{row.Stake}},"sid":1,"Mu":4,"uC":{{row.Seated}},"mM":{{row.Stake * 10}},"mMBI":{{row.Stake * 10}},"MMBI":{{row.Stake * 100}},"hpwd":false,"hg":false}"""))}}]}""";

    /// <summary>The invitation list's frame (GamePlayManager.ts:490-497).</summary>
    private static JsonArray Invitations() => [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 303, ["rid"] = 48_211 }];

    /// <summary>A tile of the game's first stake (or <paramref name="stake"/>) at a table of two, answered with words: them.</summary>
    /// <summary>
    /// Gates G1 and G2 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): a person the admin banned from a card game reads the owner's words at
    /// its tile, at "chơi ngay" and at a new table — no room handed — and plays another game as before.
    /// </summary>
    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_person_banned_from_a_card_game_reads_the_ban_at_its_tiles_and_plays_another_game(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        host.Restrictions.Ban(1001, (short)LowCardPays.Id);
        await host.Services.GetRequiredService<PlayerRestrictions>().ReadAsync(TestContext.Current.CancellationToken);
        using var lobby = await host.LogInAsync(1001, json, lobby: true);

        Assert.Equal(IdentityMessages.GameBanned, await WordsAsync(lobby, LowCardPays.Id));
        Assert.Equal(IdentityMessages.GameBanned, await WordsAsync(lobby, LowCardPays.Id, create: true));
        await lobby.SendAsync(QuickPlay(LowCardPays.Id));
        Assert.Equal(IdentityMessages.GameBanned, (string)(await lobby.NextAsync(307))["mgs"]!);
        Assert.Equal(1L, (long)(await RoomAsync(lobby, TakeTurns.Id))["sid"]!);
    }

    /// <summary>
    /// Gate G2: a join of the pool by a person the admin banned from the game — the room handed before the ban — is refused at the table's
    /// door with the owner's words: no seat, nothing held; lifted, the same join sits it down.
    /// </summary>
    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_join_of_a_pool_by_a_person_banned_from_its_game_is_refused_with_the_words_and_sits_nobody(bool json)
    {
        await using var host = await RoomHost.StartAsync(tiles: true);
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        // The bench's rooms ask the host's reader, as a table host's rooms do (TableServices.GameRefusal).
        host.Bench.GameRefusal = restrictions.Refusal;
        host.Restrictions.Ban(1001, (short)LowCardPays.Id);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        using var table = await host.LogInAsync(1001, json);

        await table.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id, seats: 2)));
        Assert.Equal($$"""[3,false,0,0,"{{IdentityMessages.GameBanned}}"]""", (await table.NextAsync()).ToJsonString(Unescaped));

        host.Restrictions.Lift(1001, (short)LowCardPays.Id);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        Assert.True(await RoomHost.JoinAsync(table, TableBench.Pool(LowCardPays.Id, seats: 2)) > 0);
    }

    private static async Task<string> WordsAsync(RoomClient client, int gameId, long? stake = null, bool create = false)
    {
        var command = create ? 308 : 313;
        await client.SendAsync(create ? NewTable(gameId, stake ?? FirstStake, 2) : Tile(gameId, stake ?? FirstStake, 2));
        var body = await client.NextAsync(command);
        Assert.True(body.ContainsKey("mgs") && !body.ContainsKey("ri"), $"Expected words, got {body.ToJsonString(Unescaped)}.");
        return (string)body["mgs"]!;
    }

    /// <summary>A tile of the game's first stake (or <paramref name="stake"/>) at a table of two, answered with a room: its <c>ri</c>.</summary>
    private static async Task<JsonObject> RoomAsync(RoomClient client, int gameId, long? stake = null)
    {
        await client.SendAsync(Tile(gameId, stake ?? FirstStake, 2));
        var body = await client.NextAsync(313);
        Assert.True(body.ContainsKey("ri"), $"Expected a room, got {body.ToJsonString(Unescaped)}.");
        return body["ri"]!.AsObject();
    }

    /// <summary>The first stake of both toy games' lists.</summary>
    private const long FirstStake = 100;

    /// <summary>What the lobby reads changes; the lobby reads it again once its last read is a period old.</summary>
    private static Task AgainAsync(RoomHost host, Action change)
    {
        change();
        host.Clock.Advance(LobbyTables.ServingFor);
        return Task.CompletedTask;
    }

    private static byte[] Encoded(JsonArray frame, bool json) => json ? WireCodec.EncodeJson(frame) : WireCodec.EncodeMessagePack(frame);

    /// <summary>
    /// The game host as the program registers it with <c>Tables:Slot</c> = 1 — its endpoint, its sockets' loops, the
    /// gateway, the lobby, the host of the slot, the frame's core and the real Tiến Lên — over the fake store, with the
    /// slot's claim and sweep scripted, the slots as the lobby reads them scripted, and the game's switch open.
    /// </summary>
    private sealed class LobbySliceHost : WebApplicationFactory<Program>
    {
        private readonly HashSet<long> _funded = [];
        private bool _disposed;

        public LobbySliceHost()
        {
            Store = new FakeTableStore(Clock);
            Slots = new ScriptedSlots(Store);
            Ledger = new RoomLedger(Store);
            Switches.Open[TienLenWire.GameId] = true;

            // Before this host's start nobody holds slot 1 (step P6.6: a host does not claim a slot a process that
            // beats still holds), and no slot is marked serving yet (OpenAsync marks it, as the first tables-switch does).
            Serving.Slots = [ScriptedServing.Slot(1, SlotState.Stopped, epoch: 1, held: false, swept: true), ScriptedServing.Slot(2, SlotState.Stopped, epoch: 0, held: false, swept: false)];
        }

        public StagedClock Clock { get; } = new(new DateTimeOffset(2026, 10, 11, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public ScriptedSlots Slots { get; }

        public ScriptedServing Serving { get; } = new();

        public ScriptedSwitches Switches { get; } = new();

        public FakeRestrictionStore Restrictions { get; } = new();


        public RoomIdentity Identity { get; } = new();

        public RoomLedger Ledger { get; }

        public RoomLogs Logs { get; } = new();

        /// <summary>
        /// The host is up, its slot is swept and its door open — and the slot is marked serving, as the deployment's first
        /// tables-switch does once the host beats (gamehost.sh, before anybody plays): from then on the lobby reads slot 1
        /// held, swept, beating and serving.
        /// </summary>
        public async Task OpenAsync()
        {
            var tables = Services.GetRequiredService<TableHost>();
            await StagedClock.InRealTimeAsync(() => tables.Serving is not null, () => "The slot's door never opened.");
            await StagedClock.InRealTimeAsync(() => Services.GetRequiredService<TableServices>().RoundIds.Left > 0, () => "The pool of round ids was never filled.");
            Serving.Slots = [ScriptedServing.Slot(1, SlotState.Serving, epoch: 1, held: true, swept: true), ScriptedServing.Slot(2, SlotState.Stopped, epoch: 0, held: false, swept: false)];
        }

        /// <summary>A socket of <paramref name="playerId"/> on <c>/ws/<paramref name="endpoint"/></c>, opened and nothing more.</summary>
        public async Task<RoomClient> OpenAsync(string endpoint, long playerId, bool json)
        {
            if (_funded.Add(playerId))
            {
                Store.Fund(playerId, RoomHost.Funds);
            }

            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, $"/ws/{endpoint}?token=ws_fake"), Ct);
            return new RoomClient(socket, json, playerId);
        }

        /// <summary>The host's stop drains over a window of its clock: the clock moves while it stops. Once.</summary>
        public override async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            using var moving = new CancellationTokenSource();
            var mover = MoveClockAsync(moving.Token);
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                await moving.CancelAsync();
                await mover;
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", "Host=unused.invalid;Database=unused;Username=unused");
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(TableHostOptions.SlotKey, "1");
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(Logs);
                logging.AddFilter<RoomLogs>(null, LogLevel.Error);
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<Platform.Infrastructure.Hosting.IPortalStampReader>(new OriginalPortalStamp());
                services.AddSingleton<IIdentityService>(Identity);
                services.AddSingleton<Platform.Infrastructure.Identity.IPlayerRestrictionStore>(Restrictions);
                services.AddSingleton<ILedgerAccounts>(Ledger);
                services.AddSingleton<Platform.Infrastructure.Lobby.ILobbyBadges>(new NoLobbyBadges());
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(RetryJitter.None);
                services.AddSingleton<IClusterBus>(new RoomBus());
                services.AddNoXocDia();
                services.AddSingleton<ITaiXiuRoundStore>(new NoTaiXiuRounds());
                services.AddSingleton<ITaiXiuChat>(new NoTaiXiuChat());
                services.AddNoBauCua();

                // Below seam 1, in place of the store on PostgreSQL: the last registration is the one resolved.
                services.AddSingleton<ITableMoney>(Store);
                services.AddSingleton<ISeatRegistry>(Store);
                services.AddKeyedSingleton<ISeatRegistry>(Platform.GameHost.Games.CardTableHosting.StandingKey, Store);
                services.AddSingleton<ITableSlots>(new ServingSlots(Slots, Serving));
                services.AddKeyedSingleton<ITableSlots>(Platform.GameHost.Games.CardTableHosting.HeartbeatKey, Slots);
                services.AddSingleton<IGameSwitches>(Switches);
            });
        }

        private async Task MoveClockAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (true)
                {
                    Clock.Advance(TimeSpan.FromMilliseconds(500));
                    await Task.Delay(5, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The host stopped.
            }
        }
    }

    /// <summary>The host side's scripted slot, with the lobby's read of the slots answered as a test sets it.</summary>
    private sealed class ServingSlots(ScriptedSlots slots, ScriptedServing serving) : ITableSlots
    {
        public Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken) => slots.ClaimAsync(slot, incarnation, cancellationToken);

        public Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken) =>
            slots.SweepEarlierEpochsAsync(slot, epoch, notices, cancellationToken);

        public Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken) =>
            slots.SweepRoundsInDoubtAsync(closedFor, voidedNotice, quarantinedNotice, cancellationToken);

        public Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken) => slots.MarkSweptAsync(slot, epoch, cancellationToken);

        public Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken) => slots.CashOutStrandedAsync(cancellationToken);

        public Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken) => slots.BeatAsync(claim, cancellationToken);

        public Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken) => slots.MarkStoppedAsync(claim, cancellationToken);

        public Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken) => slots.ReleaseAsync(claim, cancellationToken);

        public Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken) => serving.ReadServingAsync(cancellationToken);
    }
}
