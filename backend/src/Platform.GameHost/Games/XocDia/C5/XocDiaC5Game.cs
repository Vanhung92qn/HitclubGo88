using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// A C5 version of Xóc Đĩa on the core's C5 game socket (docs/THIET-KE-XOC-DIA-C5.md §2): the page's <c>gameId</c>, a seat for each socket,
/// and what the seats share — the betting desk, the ledger's balance reads and the database's budget, the version's rules and round timing.
/// Holds no state of its own beyond them.
/// </summary>
internal sealed class XocDiaC5Game<TVersion> : IC5LiveGame
    where TVersion : IXocDiaC5Version
{
    public XocDiaC5Game(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        TimeProvider time,
        ILogger<XocDiaC5Game<TVersion>> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Table = TVersion.Table;
        Desk = desk;
        Ledger = ledger;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(Table.GameId)
            ?? throw new InvalidOperationException($"{Table.Name} ({Table.GameId}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(Table.GameId);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The version this game serves.</summary>
    internal XocDiaC5Table Table { get; }

    public short GameId => Table.GameId;

    public string WireGameId => Table.WireGameId;

    internal ILiveBetDesk Desk { get; }

    internal ILedgerAccounts Ledger { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The version's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new XocDiaC5Seat<TVersion>(socket, this);
}

/// <summary>The C5 Xóc Đĩa page parts' log lines (not in the generic types: the logging generator takes no generic class).</summary>
internal static partial class XocDiaC5Log
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
    public static partial void ReadFailed(ILogger logger, Exception exception, string game, long playerId, long heldBack);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Game}: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
    public static partial void DoesNotAddUp(ILogger logger, string game, long roundId, long playerId);
}
