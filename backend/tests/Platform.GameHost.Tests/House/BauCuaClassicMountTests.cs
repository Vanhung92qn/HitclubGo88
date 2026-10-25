using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.House;
using Platform.GameHost.Tests.Rooms;
using Platform.Protocol.BauCua.Classic;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// The classic Bầu Cua's room on the house rooms of zone "Simms" (docs/HOP-DONG-BAU-CUA.md §9, docs/HOP-DONG-PHONG-NHA.md §4):
/// its own path ws_bc, which serves gid 12 alone, a quick play there answered with its one room at the PATH's own server id —
/// the id get-bid gives <c>cardGameServer2</c> — never the lobby's 0; while the game's switch is closed, a join shown the game
/// closed once (the lead, 2026-10-16); with it open, the room — before any round, its players waiting — and its commands. The
/// rounds told in it run over the database (SocketGatewayTests.BauCuaClassic).
/// </summary>
public sealed class BauCuaClassicMountTests
{
    [Fact]
    public void The_game_host_mounts_ws_bc_for_gid_12_alone_at_its_own_server_id()
    {
        var services = new ServiceCollection().AddBauCuaClassic(new ConfigurationBuilder().Build());

        var path = Assert.IsType<HousePath>(Assert.Single(services, descriptor => descriptor.ServiceType == typeof(HousePath)).ImplementationInstance);
        Assert.Equal(("bc", 1012L), (path.Endpoint, path.ServerId));
        Assert.Equal([12L], path.Games);
        Assert.Equal(typeof(BauCuaClassicGame), Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IHouseRoomGame)).ImplementationType);
    }

    /// <param name="state">The game's switch: no row (as before V028), closed (as V028 inserts it), or not readable.</param>
    [Theory]
    [InlineData("no row")]
    [InlineData("closed")]
    [InlineData("unreadable")]
    public async Task Quick_play_on_ws_bc_answers_the_one_room_and_a_game_not_open_is_shown_closed_once(string state)
    {
        await using var host = await RoomHost.StartAsync();
        if (state == "closed")
        {
            host.Switches.Open[(int)BauCuaClassicWire.GameId] = false;
        }
        else if (state == "unreadable")
        {
            host.Switches.Throws = new TimeoutException("The database did not answer.");
        }

        var client = await host.OpenAsync(BauCuaClassicServiceCollectionExtensions.Endpoint, 1, json: true);
        await RoomHost.LogInAsync(client);

        await client.SendAsync(
            [6, TableWire.Zone, TableWire.LobbyPlugin, new JsonObject { ["cmd"] = TableWire.QuickPlay, ["gid"] = BauCuaClassicWire.GameId, ["aid"] = 1 }]);
        Assert.Equal(
            """{"cmd":307,"ri":{"rid":2100120000,"sid":1012,"gid":12,"b":1000,"Mu":8}}""",
            (await client.NextAsync(TableWire.QuickPlay)).ToJsonString());

        // The join is answered, then — behind it — an empty room that stops the page's 5 s join timer (nothing invented in it:
        // no round, no player, no result, the chips alone) and the notice that puts up a dialog; the page, holding no bet,
        // leaves by itself with rid -1 and is answered left (the lead, 2026-10-16).
        await client.SendAsync(ClientFrames.Join(BauCuaClassicWire.RoomId));
        Assert.Equal("[3,true,0,2100120000,\"\"]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(
            """{"cmd":202,"gS":1,"rmT":0,"ps":[],"ruc":0,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000],"htr":[]}""",
            (await client.NextAsync(TableWire.Snapshot)).ToJsonString());
        var notice = await client.NextAsync(BauCuaClassicWire.MessageInGame);
        Assert.Equal((BauCuaClassicGame.NotServed, 3L), (notice["message"]!.GetValue<string>(), notice["t"]!.GetValue<long>()));
        await client.SendAsync(ClientFrames.Leave(-1));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());

        // Another rid of gid 12's range is no room.
        await client.SendAsync(ClientFrames.Join(BauCuaClassicWire.RoomId + 1));
        Assert.Equal(TableFrames.JoinRefused(HouseFrames.NoSuchRoom).ToJsonString(), (await client.NextAsync()).ToJsonString());
    }

    /// <summary>
    /// The switch open and no round yet (the game's first, or a host just started): the room comes all the same within the
    /// page's 5 s — the player alone, waiting, its gold read —, and the room's commands are answered as the page reads them.
    /// </summary>
    [Fact]
    public async Task With_its_switch_open_the_room_is_joined_before_any_round_and_its_commands_are_answered()
    {
        await using var host = await RoomHost.StartAsync();
        host.Switches.Open[(int)BauCuaClassicWire.GameId] = true;
        var client = await host.OpenAsync(BauCuaClassicServiceCollectionExtensions.Endpoint, 1, json: true);
        var info = await RoomHost.LogInAsync(client);

        await client.SendAsync(ClientFrames.Join(BauCuaClassicWire.RoomId));
        Assert.Equal("[3,true,0,2100120000,\"\"]", (await client.NextAsync()).ToJsonString());
        var room = await client.NextAsync(TableWire.Snapshot);
        Assert.Equal((1L, 0L, 0L), (room["gS"]!.GetValue<long>(), room["rmT"]!.GetValue<long>(), room["ruc"]!.GetValue<long>()));
        Assert.Empty(room["htr"]!.AsArray());
        Assert.Equal(10, room["coins"]!.AsArray().Count);
        var me = Assert.IsType<JsonObject>(Assert.Single(room["ps"]!.AsArray()));
        Assert.Equal(client.Uid, me["uid"]!.GetValue<string>());
        Assert.Equal(info["As"]!["gold"]!.GetValue<long>(), me["m"]!.GetValue<long>());
        Assert.Empty(me["b"]!.AsArray());

        // v 0, as "đặt lại" sends for a gate it leaves as it is: the words the client leaves untoasted.
        await client.SendAsync(ClientFrames.Room(BauCuaClassicWire.RoomId, BauCuaClassicWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = 0 }));
        Assert.Equal(BauCuaMessages.InvalidBet, (await client.NextAsync(TableWire.Error))["mgs"]!.GetValue<string>());

        // No round takes bets: refused as a bet after the countdown.
        await client.SendAsync(ClientFrames.Room(BauCuaClassicWire.RoomId, BauCuaClassicWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = 1_000 }));
        Assert.Equal(BauCuaMessages.BettingClosed, (await client.NextAsync(TableWire.Error))["mgs"]!.GetValue<string>());

        // A line longer than the client's chat box is dropped without a word; one it can send comes back to its writer, by its uid.
        await client.SendAsync(ClientFrames.Room(BauCuaClassicWire.RoomId, TableWire.Chat, new JsonObject { ["mgs"] = new string('a', BauCuaClassicChatCommand.MaxLength + 1) }));
        await client.SendAsync(ClientFrames.Room(BauCuaClassicWire.RoomId, TableWire.Chat, new JsonObject { ["mgs"] = "  chào cả nhà  " }));
        var line = await client.NextAsync(TableWire.Chat);
        Assert.Equal((client.Uid, "chào cả nhà"), (line["uid"]!.GetValue<string>(), line["mgs"]!.GetValue<string>()));

        // The players' list paged past those the room lists: nobody hidden.
        await client.SendAsync(ClientFrames.Room(BauCuaClassicWire.RoomId, BauCuaClassicWire.HiddenUserOnline, new JsonObject { ["L"] = 6, ["S"] = 0 }));
        Assert.Equal("""{"cmd":1106,"ps":[]}""", (await client.NextAsync(BauCuaClassicWire.HiddenUserOnline)).ToJsonString());

        await client.SendAsync(ClientFrames.Leave(-1));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
    }
}
