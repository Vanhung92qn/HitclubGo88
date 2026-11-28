using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// The house rooms at the socket, on the game host as it runs (docs/HOP-DONG-PHONG-NHA.md §4, §6): a frame of a house rid
/// reaches its house game and never a card table, a card table's frame never a house game, at every edge of the ranges; the
/// join's answer before the room's snapshot; room commands whole — never folded — within their player's budget; ONE binding
/// a socket, given up only through its own leave, both ways; the lobby's requests of a house gid answered by its game with the
/// asking socket's server id; a path of house rooms only that reaches no card table and no card lobby; and a host whose house
/// path is one it serves otherwise does not start.
/// </summary>
public sealed class HouseRoomRoutingTests
{
    private const long Classic = 9;
    private const long BauCua = 12;
    private const long PlayerA = 1;

    /// <summary>The test's path of house rooms only: its own server id, as the classic Bầu Cua's ws_bc has 1012.</summary>
    private const long HouseTestServerId = 1012;

    private static readonly long Room0 = HouseRoomId.Of(Classic, 0);
    private static readonly long Room1 = HouseRoomId.Of(Classic, 1);

    // ---- Joins ----

    /// <summary>The join's answer names the house room, the game's snapshot follows it — in that order on the wire — and no card table is asked.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_join_of_a_house_room_is_answered_then_its_snapshot_follows_and_no_card_table_is_asked(bool json)
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await host.LogInAsync(PlayerA, json);

        await client.SendAsync([3, TableWire.Zone, Room0, "secret"]);

        Assert.Equal($"[3,true,0,{Room0},\"\"]", (await client.NextAsync()).ToJsonString());
        var snapshot = await client.NextAsync(ScriptedHouse.Snapshot);
        Assert.Equal((Room0, "secret"), ((long)snapshot["rid"]!, (string)snapshot["pwd"]!));
        var join = Assert.Single(house.Joins);
        Assert.Equal((Room0, PlayerA), (join.RoomId, join.Session.PlayerId));
        Assert.Empty(tables.Joins);
    }

    /// <summary>Every id below the house range is a card table's (a table's own id, a pool's number) and every one in it a house room's: neither ever reaches the other.</summary>
    [Theory]
    [InlineData(1_999_999_999L, true)]
    [InlineData(TableWire.FirstPoolNumber, true)]
    [InlineData(2_099_999_999L, true)]
    [InlineData(2_100_090_000L, false)]
    [InlineData(2_100_090_001L, false)]
    public async Task A_join_goes_to_the_card_tables_or_to_the_house_game_by_its_rid_alone(long roomId, bool card)
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await host.LogInAsync(PlayerA);

        await client.SendAsync(ClientFrames.Join(roomId));
        var answer = await client.NextAsync();

        Assert.True((bool)answer[1]!, $"Expected a join accepted, got {answer.ToJsonString()}.");
        Assert.Equal(card ? 1 : 0, tables.Joins.Count);
        Assert.Equal(card ? 0 : 1, house.Joins.Count);
        Assert.Equal(card ? Array.Empty<long>() : [roomId], house.Joins.Select(join => join.RoomId));
    }

    /// <summary>A rid of the range whose gid no house game of the host has — gid 0, gid 8, beyond gid 4,700 — is no room: refused with words, no game or table asked.</summary>
    [Theory]
    [InlineData(2_100_000_000L)]
    [InlineData(2_100_080_000L)]
    [InlineData(2_147_483_647L)]
    public async Task A_join_of_a_house_rid_no_game_here_has_is_refused_with_words(long roomId)
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await host.LogInAsync(PlayerA, json: true);

        await client.SendAsync(ClientFrames.Join(roomId));

        Assert.Equal(TableFrames.JoinRefused(HouseFrames.NoSuchRoom).ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.Empty(house.Joins);
        Assert.Empty(tables.Joins);
    }

    [Fact]
    public async Task A_join_the_game_refuses_is_answered_with_its_words_and_binds_nothing()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        house.OnJoin = _ => new HouseJoin.Refused("Bàn đang bảo trì");
        var client = await host.LogInAsync(PlayerA, json: true);

        await client.SendAsync(ClientFrames.Join(Room0));
        Assert.Equal(TableFrames.JoinRefused("Bàn đang bảo trì").ToJsonString(), (await client.NextAsync()).ToJsonString());
        await client.SendAsync(Bet(Room0, gate: 1, amount: 1_000));
        await host.SettleAsync(client);

        Assert.Empty(house.Told);
        Assert.Empty(house.Watches);
    }

    /// <summary>
    /// Gate G3 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): a player the admin banned from the house game joins none of its rooms —
    /// the owner's words, nothing bound — and one already in a room when the ban comes is refused its next bet (a toast), the game never
    /// told; what does not stake (the chat) goes on.
    /// </summary>
    [Fact]
    public async Task A_player_banned_from_the_house_game_joins_no_room_and_its_bets_in_a_room_are_refused()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var restrictions = host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>();
        var seated = await JoinedAsync(host, PlayerA, Room0, json: true);
        host.Restrictions.Ban(PlayerA, (short)Classic);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);

        await seated.SendAsync(Bet(Room0, gate: 1, amount: 1_000));
        Assert.Equal(TableFrames.Error(IdentityMessages.GameBanned).ToJsonString(), (await seated.NextAsync()).ToJsonString());
        Assert.Empty(house.Told);

        var fresh = await host.LogInAsync(PlayerA, json: true);
        await fresh.SendAsync(ClientFrames.Join(Room0));
        Assert.Equal(TableFrames.JoinRefused(IdentityMessages.GameBanned).ToJsonString(), (await fresh.NextAsync()).ToJsonString());
    }

    /// <summary>
    /// Part B3, gate C4: a line of chat of a person whose chat the admin closed in the house game is refused in the game's own error frame,
    /// the game never told; another person's line, and a person muted in another game only, go on.
    /// </summary>
    [Fact]
    public async Task A_line_of_chat_of_a_person_whose_chat_is_closed_is_refused_in_the_games_frame_and_the_game_never_told()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var restrictions = host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>();
        var muted = await JoinedAsync(host, PlayerA, Room0, json: true);
        host.Restrictions.Mute(PlayerA, (short)Classic);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);

        await muted.SendAsync(ClientFrames.Room(Room0, ScriptedHouse.Chat, new JsonObject { ["mgs"] = "xin chào" }));
        Assert.Equal(TableFrames.Error(IdentityMessages.ChatBanned).ToJsonString(), (await muted.NextAsync()).ToJsonString());
        Assert.Empty(house.Told);

        host.Restrictions.Unmute(PlayerA, (short)Classic);
        host.Restrictions.Mute(PlayerA, 999);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await muted.SendAsync(ClientFrames.Room(Room0, ScriptedHouse.Chat, new JsonObject { ["mgs"] = "đã mở" }));
        await muted.NextAsync(ScriptedHouse.Chat);
        Assert.Single(house.Told);
    }

    // ---- Room commands ----

    /// <summary>
    /// The classic Bầu Cua's "re-bet" sends one 1101 for each gate, <c>v: 0</c> included, at once: each reaches the game whole
    /// and in order — never folded, never deduplicated — and the game answers each.
    /// </summary>
    [Fact]
    public async Task Room_commands_reach_the_game_whole_and_one_by_one_never_folded()
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await JoinedAsync(host, PlayerA, Room0);

        for (var gate = 1; gate <= 6; gate++)
        {
            await client.SendAsync(Bet(Room0, gate, amount: 0));
        }

        for (var gate = 1; gate <= 6; gate++)
        {
            var echoed = await client.NextAsync(ScriptedHouse.Bet);
            Assert.Equal(((long)gate, 0L), ((long)echoed["eid"]!, (long)echoed["v"]!));
        }

        Assert.Equal([1L, 2L, 3L, 4L, 5L, 6L], house.Told.Select(told => (long)told.Body["eid"]!));
        Assert.All(house.Told, told => Assert.Same(Assert.Single(house.Watches), told.Binding.Watch));
        Assert.Empty(tables.Told);
    }

    /// <summary>
    /// A command of another house room, of a card table, or of a house room the socket is not bound to is dropped — counted,
    /// one debug line — and never closes the socket: it answers its next request as before.
    /// </summary>
    [Fact]
    public async Task A_command_of_a_room_the_socket_is_not_bound_to_is_dropped_and_the_socket_lives_on()
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var unbound = await host.LogInAsync(2, json: true);
        await unbound.SendAsync(Bet(Room0, gate: 1, amount: 1_000));
        var client = await JoinedAsync(host, PlayerA, Room0);

        await client.SendAsync(Bet(Room1, gate: 1, amount: 1_000));
        await client.SendAsync(ClientFrames.Room(5_000, 900));
        await client.SendAsync([5, TableWire.Zone, Room0, new JsonObject { ["cmd"] = 777 }]);

        Assert.Empty(await client.FlushAsync());
        Assert.Empty(await unbound.FlushAsync());
        Assert.Empty(house.Told);
        Assert.Empty(tables.Told);
        // Counted by why: the unbound socket's and the card table's (no seat bound), another room's, a command its game has not.
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.AnotherRoom));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unlisted));
        await client.SendAsync(Bet(Room0, gate: 2, amount: 1_000));
        Assert.Equal(2L, (long)(await client.NextAsync(ScriptedHouse.Bet))["eid"]!);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Passed));
    }

    /// <summary>
    /// Over its PLAYER's budget an Ordered command whose handler answers its refusals is answered ("Thao tác quá nhanh…"), a
    /// Droppable one is dropped; neither closes the socket. The budget is the player's over all its sockets.
    /// </summary>
    [Fact]
    public async Task Over_its_players_budget_a_command_is_refused_by_its_handler_or_dropped_never_a_close()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var client = await JoinedAsync(host, PlayerA, Room0);

        for (var i = 0; i < ScriptedHouse.BetBudget.Burst + 1; i++)
        {
            await client.SendAsync(Bet(Room0, gate: 1, amount: 1_000));
        }

        var bets = await client.FlushAsync();
        for (var i = 0; i < ScriptedHouse.ChatBudget.Burst + 2; i++)
        {
            await client.SendAsync([5, TableWire.Zone, Room0, new JsonObject { ["cmd"] = ScriptedHouse.Chat, ["mgs"] = $"line {i}" }]);
        }

        var chats = await client.FlushAsync();

        Assert.Equal(ScriptedHouse.BetBudget.Burst, bets.Count(frame => RoomClient.CommandOf(frame) == ScriptedHouse.Bet));
        Assert.Equal(ScriptedHouse.TooFast, (string)Assert.Single(bets, frame => RoomClient.CommandOf(frame) == TableWire.Error)[1]!["mgs"]!);
        Assert.Equal(ScriptedHouse.ChatBudget.Burst, chats.Count(frame => RoomClient.CommandOf(frame) == ScriptedHouse.Chat));
        Assert.Equal(ScriptedHouse.ChatBudget.Burst, chats.Count);
        Assert.Equal(ScriptedHouse.BetBudget.Burst + ScriptedHouse.ChatBudget.Burst, house.Told.Count);
    }

    // ---- Leaves ----

    /// <summary>
    /// A LeaveRoom from a socket bound to a house room goes to its game whatever rid it names — the classic Bầu Cua sends
    /// -1 — and "left" ends the binding: its watch disposed, the game told, no command of it passed any more.
    /// </summary>
    [Theory]
    [InlineData(-1L)]
    [InlineData(2_100_090_000L)]
    [InlineData(5_000L)]
    public async Task A_leave_of_a_bound_socket_goes_to_its_game_whatever_rid_it_names(long named)
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await JoinedAsync(host, PlayerA, Room0);
        var watch = Assert.Single(house.Watches);

        await client.SendAsync(ClientFrames.Leave(named));

        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        var binding = Assert.Single(house.Leaves);
        Assert.Same(binding, Assert.Single(house.DetachedBindings));
        Assert.True(watch.Disposed);
        Assert.Empty(tables.Leaves);
        await client.SendAsync(Bet(Room0, gate: 1, amount: 1_000));
        Assert.Empty(await client.FlushAsync());
        Assert.Empty(house.Told);
    }

    /// <summary>Refused while the player plays: the one sentence the client knows, and the binding stays — its commands still pass.</summary>
    [Fact]
    public async Task A_leave_refused_while_playing_answers_the_clients_sentence_and_the_binding_stays()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        house.OnLeave = _ => HouseLeave.RefusedWhilePlaying;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);

        await client.SendAsync(ClientFrames.Leave(-1));

        Assert.Equal(TableFrames.LeaveRefusedWhilePlaying().ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.Empty(house.DetachedBindings);
        await client.SendAsync(Bet(Room0, gate: 3, amount: 1_000));
        Assert.Equal(3L, (long)(await client.NextAsync(ScriptedHouse.Bet))["eid"]!);
    }

    [Fact]
    public async Task A_leave_of_a_house_rid_from_a_socket_bound_to_nothing_is_answered_left()
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var client = await host.LogInAsync(PlayerA);

        await client.SendAsync(ClientFrames.Leave(Room0));

        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        Assert.Empty(house.Leaves);
        Assert.Empty(tables.Leaves);
    }

    // ---- One binding a socket ----

    /// <summary>
    /// Seated at a card table whose round holds the seat's money, a join of a house room is refused with the table's own
    /// sentence and the seat stays bound; once the table lets it go, the seat is left through the table's leave and the house
    /// room bound.
    /// </summary>
    [Fact]
    public async Task From_a_card_seat_to_a_house_room_only_through_the_tables_own_leave()
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        var (client, seat, _) = await host.BindAsync(tables, PlayerA, 5_000, json: true);
        tables.OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.RefusedWhilePlaying);

        await client.SendAsync(ClientFrames.Join(Room0));

        Assert.Equal(TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying).ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.Empty(house.Joins);
        Assert.Empty(tables.DetachedBindings);
        await client.SendAsync(ClientFrames.Room(5_000, 900));
        await host.SettleAsync(client);
        Assert.Same(seat, Assert.Single(tables.Told).Binding);

        tables.OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.Left);
        await client.SendAsync(ClientFrames.Join(Room0));

        Assert.Equal($"[3,true,0,{Room0},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(ScriptedHouse.Snapshot);
        Assert.All(tables.Leaves, leave => Assert.Same(seat, leave.Binding));
        Assert.Equal(2, tables.Leaves.Count);
        Assert.Same(seat, Assert.Single(tables.DetachedBindings));
        Assert.Single(house.Joins);
    }

    /// <summary>
    /// Bound to a house room whose game says the player plays, a join of a card POOL is refused with the client's sentence and
    /// the house binding stays; once the game lets it go, it is left through the game's leave and the card seat taken.
    /// </summary>
    [Fact]
    public async Task From_a_house_room_to_a_card_pool_only_through_the_games_own_leave()
    {
        var (host, tables, house) = await StartAsync();
        await using var _ = host;
        house.OnLeave = _ => HouseLeave.RefusedWhilePlaying;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);
        var pool = TableWire.FirstPoolNumber + 7;

        await client.SendAsync(ClientFrames.Join(pool));

        Assert.Equal(TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying).ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.Empty(tables.Joins);
        Assert.Empty(house.DetachedBindings);
        await client.SendAsync(Bet(Room0, gate: 4, amount: 1_000));
        Assert.Equal(4L, (long)(await client.NextAsync(ScriptedHouse.Bet))["eid"]!);

        house.OnLeave = _ => HouseLeave.Left;
        await client.SendAsync(ClientFrames.Join(pool));

        var answer = await client.NextAsync();
        Assert.True((bool)answer[1]!, $"Expected the pool's join accepted, got {answer.ToJsonString()}.");
        Assert.Equal(pool, Assert.Single(tables.Joins).RoomId);
        Assert.Equal(2, house.Leaves.Count);
        Assert.Single(house.DetachedBindings);
        Assert.True(Assert.Single(house.Watches).Disposed);
    }

    /// <summary>From one house room to another: the first is left through its game's leave — refused while playing, it stays.</summary>
    [Fact]
    public async Task From_a_house_room_to_another_only_through_the_first_ones_leave()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        house.OnLeave = _ => HouseLeave.RefusedWhilePlaying;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);

        await client.SendAsync(ClientFrames.Join(Room1));
        Assert.Equal(TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying).ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.Single(house.Joins);

        house.OnLeave = _ => HouseLeave.Left;
        await client.SendAsync(ClientFrames.Join(Room1));
        Assert.Equal($"[3,true,0,{Room1},\"\"]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(Room1, (long)(await client.NextAsync(ScriptedHouse.Snapshot))["rid"]!);
        Assert.Equal(Room0, Assert.Single(house.DetachedBindings).RoomId);
        await client.SendAsync(Bet(Room1, gate: 5, amount: 1_000));
        await client.NextAsync(ScriptedHouse.Bet);
        Assert.Equal(Room1, house.Told.Last().Binding.RoomId);
    }

    /// <summary>The same room again — a join back — leaves nothing: the new binding takes the old one's place, which ends.</summary>
    [Fact]
    public async Task A_join_back_to_the_same_room_replaces_the_binding_without_a_leave()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        house.OnLeave = _ => HouseLeave.RefusedWhilePlaying;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);

        await client.SendAsync(ClientFrames.Join(Room0));

        Assert.Equal($"[3,true,0,{Room0},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(ScriptedHouse.Snapshot);
        Assert.Empty(house.Leaves);
        var watches = house.Watches.ToArray();
        Assert.Equal([true, false], watches.Select(watch => watch.Disposed));
        Assert.Same(watches[0], Assert.Single(house.DetachedBindings).Watch);
    }

    // ---- The binding's end ----

    /// <summary>The zone's LogOut, a kick, a LogIn as another login, the socket's end: each ends the binding — its watch disposed, its game told once.</summary>
    [Theory]
    [InlineData("logout")]
    [InlineData("kick")]
    [InlineData("gone")]
    public async Task The_binding_ends_with_its_zones_session_or_its_socket(string how)
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);
        var watch = Assert.Single(house.Watches);

        switch (how)
        {
            case "logout":
                await client.SendAsync(ClientFrames.LogOut(TableWire.Zone));
                Assert.Equal("[2,true,0]", (await client.NextAsync()).ToJsonString());
                break;
            case "kick":
                await host.KickAsync(PlayerA);
                Assert.Equal(2L, (long)(await client.NextAsync())[0]!);
                break;
            default:
                client.Dispose();
                break;
        }

        await StagedClock.InRealTimeAsync(() => !house.DetachedBindings.IsEmpty, () => "The game was never told the binding ended.");
        Assert.True(watch.Disposed);
        Assert.Single(house.DetachedBindings);
        Assert.Empty(house.Leaves);
    }

    /// <summary>What the game tells a binding after it ended reaches nobody: its watch takes nothing.</summary>
    [Fact]
    public async Task What_the_game_tells_an_ended_binding_reaches_nobody()
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var client = await JoinedAsync(host, PlayerA, Room0, json: true);
        var first = Assert.Single(house.Watches);
        await client.SendAsync(ClientFrames.Leave(-1));
        await client.NextAsync();

        Assert.False(first.Tell([TableWire.ExtensionResponse, new JsonObject { ["cmd"] = 1100 }]));
        Assert.Empty(await client.FlushAsync());
    }

    // ---- The lobby's requests ----

    /// <summary>
    /// The table list and quick play of a house gid are its game's, told the asking socket's server id — 0 on the lobby's
    /// path, the slot on a table server's; a request of its gid it does not answer (a new table) and every other gid's stay
    /// the lobby's own.
    /// </summary>
    [Theory]
    [InlineData(true, 0L)]
    [InlineData(false, 1L)]
    public async Task The_lobby_requests_of_a_house_gid_are_its_games_with_the_asking_sockets_server_id(bool lobby, long serverId)
    {
        var (host, _, house) = await StartAsync();
        await using var _ = host;
        var client = await host.LogInAsync(PlayerA, json: true, lobby: lobby);

        // One at a time, each answered before the next: a table list waiting in the queue folds the next one into it, whatever
        // its gid (ZoneCommands: 300 is Foldable) — as the client asks, one game's list at a time.
        await client.SendAsync(Lobby(TableWire.TableList, Classic));
        Assert.Equal($$"""{"cmd":300,"gid":9,"sid":{{serverId}}}""", (await client.NextAsync(TableWire.TableList)).ToJsonString());
        await client.SendAsync(Lobby(TableWire.QuickPlay, Classic));
        Assert.Equal($$"""{"cmd":307,"gid":9,"sid":{{serverId}}}""", (await client.NextAsync(TableWire.QuickPlay)).ToJsonString());
        await client.SendAsync(Lobby(TableWire.CreateTable, Classic));
        Assert.Equal(NoTableYet(TableWire.CreateTable), (await client.NextAsync(TableWire.CreateTable)).ToJsonString());
        await client.SendAsync(Lobby(TableWire.TableList, LowCardPays.Id));
        Assert.Equal("""{"cmd":300,"rs":[]}""", (await client.NextAsync(TableWire.TableList)).ToJsonString());
        Assert.Equal(2, house.LobbyAsked.Count);
    }

    // ---- A path of house rooms only ----

    /// <summary>
    /// On a path of house rooms only (ws_bc), on a host that holds card tables and answers their lobby: its own game's rooms
    /// are served; another house game's, and any card room, are "no room"; a card room's leave is "left" and its commands
    /// dropped — none reaches a card table — and the lobby's requests of any other gid are answered as on a host without
    /// tables, never by the card tables' lobby.
    /// </summary>
    [Fact]
    public async Task A_path_of_house_rooms_only_serves_its_games_and_never_reaches_a_card_table_or_their_lobby()
    {
        var tables = new ScriptedRooms();
        var classic = new ScriptedHouse(Classic);
        var bauCua = new ScriptedHouse(BauCua);
        await using var host = await RoomHost.StartAsync(tables, tiles: true, houses: [classic, bauCua], housePaths: [new HousePath("housetest", new HashSet<long> { BauCua }, HouseTestServerId)]);
        var client = await host.OpenAsync("housetest", PlayerA, json: true);
        var info = await RoomHost.LogInAsync(client);
        Assert.False(info.ContainsKey("lr"));

        await client.SendAsync(ClientFrames.Leave(5_000));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        await client.SendAsync(ClientFrames.Room(5_000, 900));
        await client.SendAsync(ClientFrames.Join(5_000));
        Assert.Equal(TableFrames.JoinRefused(HouseFrames.NoSuchRoom).ToJsonString(), (await client.NextAsync()).ToJsonString());
        await client.SendAsync(ClientFrames.Join(Room0));
        Assert.Equal(TableFrames.JoinRefused(HouseFrames.NoSuchRoom).ToJsonString(), (await client.NextAsync()).ToJsonString());
        await client.SendAsync(Lobby(TableWire.QuickPlayWithBet, LowCardPays.Id));
        Assert.Equal(NoTableYet(TableWire.QuickPlayWithBet), (await client.NextAsync(TableWire.QuickPlayWithBet)).ToJsonString());
        await client.SendAsync(Lobby(TableWire.CreateTable, LowCardPays.Id));
        Assert.Equal(NoTableYet(TableWire.CreateTable), (await client.NextAsync(TableWire.CreateTable)).ToJsonString());
        await client.SendAsync(Lobby(TableWire.TableList, Classic));
        Assert.Equal("""{"cmd":300,"rs":[]}""", (await client.NextAsync(TableWire.TableList)).ToJsonString());
        // The path's own server id, not the lobby's 0: the page that asks sends its join back on this socket (the lead, 2026-10-16).
        await client.SendAsync(Lobby(TableWire.QuickPlay, BauCua));
        Assert.Equal($$"""{"cmd":307,"gid":12,"sid":{{HouseTestServerId}}}""", (await client.NextAsync(TableWire.QuickPlay)).ToJsonString());

        var room = HouseRoomId.Of(BauCua, 0);
        await client.SendAsync(ClientFrames.Join(room));
        Assert.Equal($"[3,true,0,{room},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(ScriptedHouse.Snapshot);

        Assert.Empty(tables.Joins);
        Assert.Empty(tables.Leaves);
        Assert.Empty(tables.Told);
        Assert.Empty(tables.Standings);
        Assert.Empty(classic.Joins);
        Assert.Empty(classic.LobbyAsked);
        Assert.Single(bauCua.Joins);
    }

    /// <summary>A host whose house path is a path it serves otherwise does not start.</summary>
    [Fact]
    public async Task A_house_path_named_as_a_path_the_host_serves_otherwise_stops_the_host()
    {
        var host = new RoomHost(houses: [new ScriptedHouse(BauCua)], housePaths: [new HousePath("cardgame", new HashSet<long> { BauCua }, HouseTestServerId)]);
        try
        {
            var refused = Assert.ThrowsAny<Exception>(() => host.Services);
            Assert.Contains("House path cardgame is a path the host serves otherwise", refused.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    // ---- A host without card tables ----

    /// <summary>A host that holds no card table serves house rooms; a card room's frame is ignored there, as before house rooms.</summary>
    [Fact]
    public async Task A_host_without_card_tables_serves_house_rooms_and_ignores_card_room_frames_as_before()
    {
        var house = new ScriptedHouse(Classic);
        await using var host = await RoomHost.StartAsync(tables: false, houses: [house]);
        var client = await host.LogInAsync(PlayerA, json: true, lobby: true);

        await client.SendAsync(ClientFrames.Join(5_000));
        await client.SendAsync(ClientFrames.Leave(5_000));
        Assert.Empty(await client.FlushAsync());
        await client.SendAsync(ClientFrames.Join(Room0));

        Assert.Equal($"[3,true,0,{Room0},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(ScriptedHouse.Snapshot);
        await client.SendAsync(Bet(Room0, gate: 6, amount: 1_000));
        Assert.Equal(6L, (long)(await client.NextAsync(ScriptedHouse.Bet))["eid"]!);
    }

    private static async Task<(RoomHost Host, ScriptedRooms Tables, ScriptedHouse House)> StartAsync()
    {
        var tables = new ScriptedRooms();
        var house = new ScriptedHouse(Classic);
        return (await RoomHost.StartAsync(tables, houses: [house]), tables, house);
    }

    /// <summary>A logged-in socket bound to <paramref name="roomId"/>: the answer and the snapshot read.</summary>
    private static async Task<RoomClient> JoinedAsync(RoomHost host, long playerId, long roomId, bool json = false)
    {
        var client = await host.LogInAsync(playerId, json);
        await client.SendAsync(ClientFrames.Join(roomId));
        Assert.Equal($"[3,true,0,{roomId},\"\"]", (await client.NextAsync()).ToJsonString());
        await client.NextAsync(ScriptedHouse.Snapshot);
        return client;
    }

    private static JsonArray Bet(long roomId, int gate, long amount) =>
        [5, TableWire.Zone, roomId, new JsonObject { ["cmd"] = ScriptedHouse.Bet, ["eid"] = gate, ["v"] = amount }];

    private static JsonArray Lobby(long command, long gameId) =>
        [6, TableWire.Zone, TableWire.LobbyPlugin, new JsonObject { ["cmd"] = command, ["gid"] = gameId, ["aid"] = 1 }];

    /// <summary>The lobby's answer to a request for a table of a game without tables, as its body reads.</summary>
    private static string NoTableYet(long command) => ServerFrames.NoTable(command, ZoneCommands.NoTableYetMessage)[1]!.ToJsonString();
}
