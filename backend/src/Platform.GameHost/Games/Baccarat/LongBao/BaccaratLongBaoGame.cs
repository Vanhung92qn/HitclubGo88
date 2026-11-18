using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>
/// Baccarat Long Bảo (gid 328) on the core's C5 game socket (docs/THIET-KE-BACCARAT-LONG-BAO.md §2): the page's <c>gameId</c> <c>bacca_77779</c>,
/// a seat for each socket, and what the seats share — the betting desk and the database's budget, the game's rules and round timing, and the
/// one word this host says of each Dealer result the rules cannot read. No state of its own beyond them.
/// </summary>
internal sealed partial class BaccaratLongBaoGame : IC5LiveGame
{
    private long _diagnosed = -1;

    public BaccaratLongBaoGame(
        ILiveBetDesk desk,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        BaccaratLongBaoVirtualTable guests,
        TimeProvider time,
        ILogger<BaccaratLongBaoGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Guests = guests;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(BaccaratLongBaoRules.Id)
            ?? throw new InvalidOperationException($"Baccarat Long Bảo ({BaccaratLongBaoRules.Id}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(BaccaratLongBaoRules.Id);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => BaccaratLongBaoRules.Id;

    public string WireGameId => BaccaratLongBaoWire.GameId;

    internal ILiveBetDesk Desk { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §7.1).</summary>
    internal BaccaratLongBaoVirtualTable Guests { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal BaccaratLongBaoScene Shown(BaccaratLongBaoScene scene, DateTimeOffset now)
    {
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return BaccaratLongBaoFrames.WithGuests(scene, totals, players);
    }

    /// <summary>
    /// Says ONCE on this host why the Dealer's result of <paramref name="view"/>'s round is one the rules cannot read (its round is refunded by
    /// the core): the problem's code and what was found (docs/THIET-KE-BACCARAT-LONG-BAO.md §3.5, the owner's Q3). Any thread.
    /// </summary>
    internal void Diagnose(LiveTableView view)
    {
        if (view.Table.Dealer is not { ResultIn: true, ResultRaw: { } raw } dealer
            || Interlocked.Exchange(ref _diagnosed, dealer.SessionId) == dealer.SessionId
            || BaccaratLongBaoRules.Diagnose(raw) is not { } problem)
        {
            return;
        }

        Log.Unreadable(Logger, dealer.SessionId, problem.Code, problem.Detail);
    }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new BaccaratLongBaoSeat(socket, this);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Long Bảo: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat Long Bảo: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Long Bảo: Dealer round {SessionId}'s result is not one the rules pay on ({Code}: {Detail}); the core refunds our round of it")]
        public static partial void Unreadable(ILogger logger, long sessionId, string code, string detail);
    }
}
