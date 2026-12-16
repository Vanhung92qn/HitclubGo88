using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// The house games as a wire that names them by gids of its own reaches them (<see cref="HouseRooms.ForWire"/>; the generation-B
/// clients' Xóc Đĩa and Bầu Cua, docs/cong/go88/HOP-DONG-XOC-DIA.md §1, HOP-DONG-BAU-CUA.md §1): the wire's 9 is 2009 and its 14 is
/// 2012, its view holds no other game, and the host's own view — Sunwin's, whose gids are canonical — still finds gid 9's game for a 9,
/// as before 2009 came.
/// </summary>
public sealed class HouseWireTests
{
    private static readonly Dictionary<long, long> NineIsSevenGates = new() { [9] = 2009 };

    [Fact]
    public async Task Sunwins_own_view_still_reads_gid_9_as_9_with_2009_on_the_host()
    {
        var classic = new Recorded(9);
        var sevenGates = new Recorded(2009);
        var houses = new HouseRooms([classic, sevenGates], [], []);
        var lobby = new Recorded(0);

        Assert.Null(houses.GameNamed(9));
        Assert.Same(classic.Handler, houses.Lobby(9, TableWire.TableList));
        await AskAsync(houses.LobbyDispatch(TableWire.TableList, lobby.Handler), 9);
        await AskAsync(houses.LobbyDispatch(TableWire.TableList, lobby.Handler), 2009);

        Assert.Equal([9L], classic.Asked);
        Assert.Equal([2009L], sevenGates.Asked);
        Assert.Empty(lobby.Asked);
        Assert.Throws<InvalidOperationException>(() => houses.WireLobbyDispatch(TableWire.TableList, lobby.Handler));
    }

    [Fact]
    public async Task The_generation_b_view_reads_the_clients_9_as_2009_and_holds_no_other_house_game()
    {
        var classic = new Recorded(9);
        var sevenGates = new Recorded(2009);
        var wire = new HouseRooms([classic, sevenGates], [], []).ForWire(NineIsSevenGates, SocketDialects.SimmsJsonTables);
        var lobby = new Recorded(0);

        Assert.Equal(2009L, wire.GameNamed(9));
        Assert.Null(wire.GameNamed(2009));
        Assert.True(wire.Any);
        Assert.Empty(wire.Paths);
        // A rid's game is found by the canonical gid of its range — and Sunwin's 9 is not on this wire at all.
        Assert.Same(sevenGates, wire.Game(2009));
        Assert.Null(wire.Game(9));
        Assert.NotNull(wire.Command(2009, ScriptedHouse.Bet));
        Assert.Null(wire.Command(9, ScriptedHouse.Bet));

        var dispatch = wire.WireLobbyDispatch(TableWire.TableList, lobby.Handler);
        await AskAsync(dispatch, 9);
        await AskAsync(dispatch, 2009);
        await AskAsync(dispatch, 2);

        Assert.Empty(classic.Asked);
        Assert.Equal([9L], sevenGates.Asked);
        Assert.Equal([2009L, 2L], lobby.Asked);
    }

    [Fact]
    public void The_dialects_table_names_xoc_dia_9_as_2009_and_bau_cua_14_as_2012()
    {
        // Written out, apart from the wire's constants: the client's gid on the left (HOP-DONG-XOC-DIA.md §1, HOP-DONG-BAU-CUA.md §1).
        Assert.Equal(
            [(9L, 2009L), (14L, 2012L)],
            SocketDialects.SimmsJsonHouses.OrderBy(entry => entry.Key).Select(entry => (entry.Key, entry.Value)));
        Assert.Null(SocketDialects.SimmsJsonTables.CanonicalOf(9));
        Assert.Null(SocketDialects.SimmsJsonTables.CanonicalOf(14));
    }

    [Fact]
    public void A_wire_gid_of_its_card_tables_stops_the_host() =>
        Refused(
            () => new HouseRooms([new Recorded(2009)], [], []).ForWire(new Dictionary<long, long> { [2] = 2009 }, SocketDialects.SimmsJsonTables),
            "a card table game");

    [Fact]
    public void A_wire_gid_of_no_house_game_of_the_host_stops_the_host() =>
        Refused(() => new HouseRooms([new Recorded(9)], [], []).ForWire(NineIsSevenGates, SocketDialects.SimmsJsonTables), "no house game of this host");

    [Fact]
    public void A_house_game_named_twice_stops_the_host() =>
        Refused(
            () => new HouseRooms([new Recorded(2009)], [], []).ForWire(new Dictionary<long, long> { [9] = 2009, [19] = 2009 }, SocketDialects.SimmsJsonTables),
            "twice");

    [Theory]
    [InlineData(0L)]
    [InlineData(32_768L)]
    public void A_wire_gid_out_of_range_stops_the_host(long wireGameId) =>
        Refused(
            () => new HouseRooms([new Recorded(2009)], [], []).ForWire(new Dictionary<long, long> { [wireGameId] = 2009 }, SocketDialects.SimmsJsonTables),
            "1 to 32767");

    private static Task<Closing?> AskAsync(IZoneCommandHandler dispatch, long gameId) =>
        dispatch.HandleAsync(
            new ZoneRequest(null, new JsonObject { ["cmd"] = TableWire.TableList, ["gid"] = gameId }, WebSocketMessageType.Text, null!, NullLogger.Instance, Lobby: null),
            TestContext.Current.CancellationToken);

    private static void Refused(Func<object> build, string because)
    {
        var refused = Assert.Throws<ArgumentException>(build);
        Assert.Contains(because, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A house game that keeps the gid of every lobby request that reached its 300 — or, as gid 0, the lobby's own handler.</summary>
    private sealed class Recorded(long gameId) : IHouseRoomGame
    {
        private RecordingHandler? _handler;

        public List<long> Asked { get; } = [];

        public RecordingHandler Handler => _handler ??= new RecordingHandler(this);

        public long GameId => gameId;

        public IReadOnlyList<HouseLobbyCommand> Lobby => [new(TableWire.TableList, Handler)];

        public IReadOnlyList<HouseRoomCommand> Commands => [new(ScriptedHouse.Bet, QueueClass.Droppable, null, new NoCommand())];

        public ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Detached(HouseRoomBinding binding) => throw new NotSupportedException();
    }

    private sealed class RecordingHandler(Recorded game) : IHouseLobbyHandler, IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) => HandleAsync(request.Request, cancellationToken);

        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            game.Asked.Add((long)request.Body["gid"]!);
            return Task.FromResult<Closing?>(null);
        }

        public Closing? Refuse(HouseLobbyRequest request, Unserved why) => null;
    }

    private sealed class NoCommand : IHouseRoomCommandHandler
    {
        public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
