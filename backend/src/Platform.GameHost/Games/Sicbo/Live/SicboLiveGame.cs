using Games.Sicbo.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// Sicbo Live (gid 322) on the core's C5 game socket (docs/THIET-KE-SICBO-LIVE.md §2): the page's <c>gameId</c> <c>sb_77783</c>, a seat for each
/// socket, and what the seats share — the betting desk, the database's budget, the game's rules and round timing. Holds no state of its own
/// beyond them.
/// </summary>
internal sealed partial class SicboLiveGame : IC5LiveGame
{
    public SicboLiveGame(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        SicboLiveVirtualTable guests,
        TimeProvider time,
        ILogger<SicboLiveGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Ledger = ledger;
        Guests = guests;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(SicboLiveRules.Id)
            ?? throw new InvalidOperationException($"Sicbo Live ({SicboLiveRules.Id}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(SicboLiveRules.Id);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => SicboLiveRules.Id;

    public string WireGameId => SicboLiveWire.GameId;

    internal ILiveBetDesk Desk { get; }

    /// <summary>The ledger the balance of a page that reads one beyond its frames is read from (step C4, <see cref="C5Balance"/>).</summary>
    internal ILedgerAccounts Ledger { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §4.4).</summary>
    internal SicboLiveVirtualTable Guests { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal SicboLiveScene Shown(SicboLiveScene scene, DateTimeOffset now)
    {
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return SicboLiveFrames.WithGuests(scene, totals, players);
    }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new SicboLiveSeat(socket, this);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo Live: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sicbo Live: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);
    }
}
