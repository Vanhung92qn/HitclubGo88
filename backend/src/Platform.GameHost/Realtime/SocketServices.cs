using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Realtime;

/// <summary>
/// What every socket of a host shares: the wire its client speaks (its dialect, chosen once for the host), its database door, the reader of its players' balances, its zone commands, its
/// retry jitter, its meters, where the lobby's pushes go (its lobby directory, ticker board and the queue of the badges to
/// read after a LogIn), the budgets its players spend over all their sockets — and, on a host that holds card tables, the
/// way to them; with house games, the way to their rooms and the paths of house rooms only (docs/HOP-DONG-PHONG-NHA.md).
/// </summary>
/// <param name="dialect">The wire of the host's sockets (<see cref="SocketDialects"/>).</param>
/// <param name="rooms">The host's card tables (<see cref="RoomServices"/>); null on a host that holds none.</param>
/// <param name="houses">The host's house-banked games (<see cref="HouseRooms"/>); null for a session built without a host.</param>
/// <param name="housePaths">The paths of house rooms only; none for a session built without a host.</param>
internal sealed class SocketServices(
    ISocketDialect dialect,
    DatabaseWork database,
    BalanceReader balances,
    ZoneCommands commands,
    RetryJitter jitter,
    RealtimeMetrics metrics,
    LobbyDirectory lobbies,
    TickerBoard ticker,
    PlayerBudgets playerBudgets,
    BadgeQueue badgeAsks,
    RoomServices? rooms = null,
    HouseRooms? houses = null,
    HouseSocketPaths? housePaths = null,
    PlayerRestrictions? restrictions = null)
{
    public ISocketDialect Dialect { get; } = dialect;

    public DatabaseWork Database { get; } = database;

    public BalanceReader Balances { get; } = balances;

    public ZoneCommands Commands { get; } = commands;

    public RetryJitter Jitter { get; } = jitter;

    public RealtimeMetrics Metrics { get; } = metrics;

    public LobbyDirectory Lobbies { get; } = lobbies;

    public TickerBoard Ticker { get; } = ticker;

    public PlayerBudgets PlayerBudgets { get; } = playerBudgets;

    public BadgeQueue BadgeAsks { get; } = badgeAsks;

    public RoomServices? Rooms { get; } = rooms;

    public HouseRooms? Houses { get; } = houses;

    public HouseSocketPaths HousePaths { get; } = housePaths ?? HouseSocketPaths.None;

    /// <summary>The admin's game bans as the host reads them (part B2): null on a session built without a host — nobody banned.</summary>
    public PlayerRestrictions? Restrictions { get; } = restrictions;

    /// <summary>
    /// For a session built without a host (the close tests): its own door, balance reader — started here, no host starts
    /// it —, the lobby's zone commands and lobbies, meters nobody reads, on the wire the test gives it.
    /// </summary>
    /// <param name="rooms">The card tables the session reaches, when the test gives it some.</param>
    public static SocketServices Standalone(ISocketDialect dialect, ILedgerAccounts ledger, TimeProvider time, RoomServices? rooms = null)
    {
        var metrics = RealtimeMetrics.Unread;
        var database = new DatabaseWork(ledger, time, new DatabaseGate(metrics, time));
        var balances = new BalanceReader(ledger, database, metrics, time, NullLogger<BalanceReader>.Instance);
        balances.Start();
        return new SocketServices(
            dialect, database, balances, ZoneCommands.ForLobby(balances, metrics, time), RetryJitter.Random(), metrics, new LobbyDirectory(), new TickerBoard(dialect),
            new PlayerBudgets(time), new BadgeQueue(metrics, time, NullLogger<BadgeQueue>.Instance), rooms);
    }
}
