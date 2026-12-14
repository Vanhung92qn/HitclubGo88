using Games.Baccarat.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>
/// Baccarat Live (gid 324) on the core's C5 game socket (docs/THIET-KE-BACCARAT-LIVE.md §2): the page's <c>gameId</c> <c>bacca_77778</c>, a
/// seat for each socket, and what the seats share — the betting desk and the database's budget, the game's rules and round timing. Holds no
/// state of its own beyond them.
/// </summary>
internal sealed partial class BaccaratLiveGame : IC5LiveGame
{
    public BaccaratLiveGame(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        BaccaratLiveVirtualTable guests,
        LiveJackpotStore jackpots,
        TimeProvider time,
        ILogger<BaccaratLiveGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Ledger = ledger;
        Guests = guests;
        Jackpots = jackpots;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(BaccaratLiveRules.Id)
            ?? throw new InvalidOperationException($"Baccarat Live ({BaccaratLiveRules.Id}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(BaccaratLiveRules.Id);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => BaccaratLiveRules.Id;

    public string WireGameId => BaccaratLiveWire.GameId;

    internal ILiveBetDesk Desk { get; }

    /// <summary>The ledger the balance of a page that reads one beyond its frames is read from (step C4, <see cref="C5Balance"/>).</summary>
    internal ILedgerAccounts Ledger { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §7).</summary>
    internal BaccaratLiveVirtualTable Guests { get; }

    /// <summary>The core's record of the table's pops and of what our table shared on each (117, 118, a 104's share).</summary>
    internal LiveJackpotStore Jackpots { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal BaccaratLiveScene Shown(BaccaratLiveScene scene, DateTimeOffset now)
    {
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return BaccaratLiveFrames.WithGuests(scene, totals, players);
    }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new BaccaratLiveSeat(socket, this);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Live: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat Live: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);
    }
}
