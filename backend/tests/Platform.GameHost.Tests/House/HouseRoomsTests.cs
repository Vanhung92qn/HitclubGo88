using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// What stops a host at startup (docs/HOP-DONG-PHONG-NHA.md §5): house games and paths the routing could not keep apart — a
/// gid outside the range, two games of a gid, a gid that is also a card game's, a lobby request no house game may answer or
/// one answered twice, a room command declared twice, an Ordered room command with a budget that would be dropped over it,
/// a path that serves nothing, serves a game the host has not or is declared twice (a path the host serves otherwise:
/// HouseRoomRoutingTests, at a host's start).
/// </summary>
public sealed class HouseRoomsTests
{
    private static readonly RequestBudget Budget = new("test.house", Burst: 2, TimeSpan.FromSeconds(1), PerPlayer: true);

    [Fact]
    public void Two_games_and_a_path_of_one_of_them_are_taken()
    {
        var houses = new HouseRooms([new ScriptedHouse(9), new ScriptedHouse(12)], [new HousePath("bc", new HashSet<long> { 12 }, 1012)], [new LowCardPays()]);

        Assert.True(houses.Any);
        Assert.Equal(9, houses.Game(9)!.GameId);
        Assert.Null(houses.Game(10));
        Assert.NotNull(houses.Command(12, ScriptedHouse.Bet));
        Assert.Null(houses.Command(12, 900));
        Assert.NotNull(houses.Lobby(9, TableWire.TableList));
        Assert.Null(houses.Lobby(9, TableWire.CreateTable));
        Assert.Equal("bc", Assert.Single(houses.Paths).Endpoint);
    }

    [Fact]
    public void A_host_without_house_games_has_none()
    {
        var houses = new HouseRooms([], [], [new LowCardPays()]);

        Assert.False(houses.Any);
        Assert.Empty(houses.Paths);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-9L)]
    [InlineData(4_701L)]
    public void A_gid_outside_the_range_stops_the_host(long gameId) =>
        Refused(() => new HouseRooms([new ScriptedHouse(gameId)], [], []), "1 to 4700");

    [Fact]
    public void Two_games_of_one_gid_stop_the_host() =>
        Refused(() => new HouseRooms([new ScriptedHouse(9), new ScriptedHouse(9)], [], []), "Two house games have gid 9");

    [Fact]
    public void A_gid_of_a_card_game_stops_the_host() =>
        Refused(() => new HouseRooms([new ScriptedHouse(LowCardPays.Id)], [], [new LowCardPays()]), "a card table game's");

    [Fact]
    public void A_lobby_request_no_house_game_answers_stops_the_host() =>
        Refused(
            () => new HouseRooms([new Declared(9, [new(TableWire.QuickPlayWithBet, new NoLobby())], [])], [], []),
            $"answers lobby request {TableWire.QuickPlayWithBet}");

    [Fact]
    public void A_lobby_request_answered_twice_stops_the_host() =>
        Refused(
            () => new HouseRooms([new Declared(9, [new(TableWire.QuickPlay, new NoLobby()), new(TableWire.QuickPlay, new NoLobby())], [])], [], []),
            "twice");

    [Fact]
    public void A_room_command_declared_twice_stops_the_host() =>
        Refused(
            () => new HouseRooms(
                [new Declared(9, [], [new(900, QueueClass.Droppable, null, new NoCommand()), new(900, QueueClass.Ordered, null, new NoCommand())])], [], []),
            "room command 900 twice");

    [Fact]
    public void An_ordered_room_command_with_a_budget_whose_handler_answers_no_refusal_stops_the_host() =>
        Refused(
            () => new HouseRooms([new Declared(9, [], [new(900, QueueClass.Ordered, Budget, new NoCommand())])], [], []),
            "does not answer what it refuses");

    [Fact]
    public void An_ordered_room_command_without_a_budget_or_answering_its_refusals_is_taken()
    {
        var houses = new HouseRooms(
            [new Declared(9, [], [new(900, QueueClass.Ordered, null, new NoCommand()), new(901, QueueClass.Ordered, Budget, new RefusingCommand())])], [], []);

        Assert.NotNull(houses.Command(9, 900));
        Assert.NotNull(houses.Command(9, 901));
    }

    [Theory]
    [InlineData("")]
    [InlineData("b/c")]
    public void A_path_that_is_not_one_segment_stops_the_host(string endpoint) =>
        Refused(() => new HouseRooms([new ScriptedHouse(12)], [new HousePath(endpoint, new HashSet<long> { 12 }, 1012)], []), "one segment");

    [Fact]
    public void A_path_of_no_game_stops_the_host() =>
        Refused(() => new HouseRooms([new ScriptedHouse(12)], [new HousePath("bc", new HashSet<long>(), 1012)], []), "serves no game");

    [Fact]
    public void A_path_of_a_game_the_host_has_not_stops_the_host() =>
        Refused(() => new HouseRooms([new ScriptedHouse(12)], [new HousePath("bc", new HashSet<long> { 12, 9 }, 1012)], []), "serves gid 9");

    [Fact]
    public void A_path_declared_twice_stops_the_host() =>
        Refused(
            () => new HouseRooms(
                [new ScriptedHouse(12)], [new HousePath("bc", new HashSet<long> { 12 }, 1012), new HousePath("bc", new HashSet<long> { 12 }, 1013)], []),
            "declared twice");

    /// <summary>
    /// A path's server id is the sid its games give (the lead, 2026-10-16): never the lobby's 0 — the page would send its join
    /// to the lobby's socket — and never another path's.
    /// </summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_path_whose_server_id_is_not_its_own_stops_the_host(long serverId) =>
        Refused(() => new HouseRooms([new ScriptedHouse(12)], [new HousePath("bc", new HashSet<long> { 12 }, serverId)], []), "0 is the lobby's path");

    [Fact]
    public void Two_paths_of_one_server_id_stop_the_host() =>
        Refused(
            () => new HouseRooms(
                [new ScriptedHouse(9), new ScriptedHouse(12)],
                [new HousePath("bc", new HashSet<long> { 12 }, 1012), new HousePath("xd", new HashSet<long> { 9 }, 1012)],
                []),
            "Two house paths have server id 1012");

    private static void Refused(Func<object> build, string because)
    {
        var refused = Assert.Throws<ArgumentException>(build);
        Assert.Contains(because, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A house game as declared, and nothing more: what it answers is never asked here.</summary>
    private sealed class Declared(long gameId, IReadOnlyList<HouseLobbyCommand> lobby, IReadOnlyList<HouseRoomCommand> commands) : IHouseRoomGame
    {
        public long GameId => gameId;

        public IReadOnlyList<HouseLobbyCommand> Lobby => lobby;

        public IReadOnlyList<HouseRoomCommand> Commands => commands;

        public ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Detached(HouseRoomBinding binding) => throw new NotSupportedException();
    }

    private sealed class NoLobby : IHouseLobbyHandler
    {
        public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Closing? Refuse(HouseLobbyRequest request, Unserved why) => throw new NotSupportedException();
    }

    private class NoCommand : IHouseRoomCommandHandler
    {
        public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RefusingCommand : NoCommand, IHouseRoomCommandRefusal
    {
        public Closing? Refuse(HouseRoomRequest request) => throw new NotSupportedException();
    }
}
