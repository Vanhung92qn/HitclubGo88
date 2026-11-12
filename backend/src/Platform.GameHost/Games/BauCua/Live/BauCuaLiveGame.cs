using Games.BauCua.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// Bầu Cua Live (gid 323) on the core's C5 game socket (docs/THIET-KE-BAU-CUA-LIVE.md §2): the page's <c>gameId</c> <c>bc_77784</c>, a
/// seat for each socket, and what the seats share — the betting desk, the ledger's balance reads and the database's budget, the game's
/// rules and round timing. Holds no state of its own beyond them.
/// </summary>
internal sealed partial class BauCuaLiveGame : IC5LiveGame
{
    public BauCuaLiveGame(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        BauCuaLiveVirtualTable guests,
        BauCuaLiveAudience audience,
        TimeProvider time,
        ILogger<BauCuaLiveGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Guests = guests;
        Audience = audience;
        Ledger = ledger;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(BauCuaLiveRules.Id)
            ?? throw new InvalidOperationException($"Bầu Cua Live ({BauCuaLiveRules.Id}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(BauCuaLiveRules.Id);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => BauCuaLiveRules.Id;

    public string WireGameId => BauCuaLiveWire.GameId;

    internal ILiveBetDesk Desk { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §4.5).</summary>
    internal BauCuaLiveVirtualTable Guests { get; }

    /// <summary>Whether a page is open here: each seat says so at every tell (the guests' chat speaks only then, §4.3).</summary>
    internal BauCuaLiveAudience Audience { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal BauCuaLiveScene Shown(BauCuaLiveScene scene, DateTimeOffset now)
    {
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return BauCuaLiveFrames.WithGuests(scene, totals, players);
    }

    internal ILedgerAccounts Ledger { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new BauCuaLiveSeat(socket, this);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bầu Cua Live: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bầu Cua Live: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);
    }
}
