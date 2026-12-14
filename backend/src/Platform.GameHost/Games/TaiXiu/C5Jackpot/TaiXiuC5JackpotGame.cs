using Games.TaiXiu.C5Jackpot;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>
/// Tài Xỉu Jackpot (gid 327) on the core's C5 game socket (docs/THIET-KE-TAI-XIU-JACKPOT.md §2): the page's <c>gameId</c> <c>sb_77782</c>, a seat for
/// each socket, and what the seats share — the betting desk, the database's budget, the game's rules and round timing. Holds no state of its own
/// beyond them.
/// </summary>
internal sealed partial class TaiXiuC5JackpotGame : IC5LiveGame
{
    public TaiXiuC5JackpotGame(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        TaiXiuC5JackpotVirtualTable guests,
        TimeProvider time,
        ILogger<TaiXiuC5JackpotGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Ledger = ledger;
        Guests = guests;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(TaiXiuC5JackpotRules.Gid)
            ?? throw new InvalidOperationException($"Tài Xỉu Jackpot ({TaiXiuC5JackpotRules.Gid}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(TaiXiuC5JackpotRules.Gid);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => TaiXiuC5JackpotRules.Gid;

    public string WireGameId => TaiXiuC5JackpotWire.GameId;

    internal ILiveBetDesk Desk { get; }

    /// <summary>The ledger the balance of a page that reads one beyond its frames is read from (step C4, <see cref="C5Balance"/>).</summary>
    internal ILedgerAccounts Ledger { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §4.6).</summary>
    internal TaiXiuC5JackpotVirtualTable Guests { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal TaiXiuC5JackpotScene Shown(TaiXiuC5JackpotScene scene, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return TaiXiuC5JackpotFrames.WithGuests(scene, totals, players);
    }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new TaiXiuC5JackpotSeat(socket, this);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu Jackpot: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu Jackpot: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);
    }
}
