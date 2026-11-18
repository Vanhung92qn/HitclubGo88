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
        XocDiaC5VirtualTable<TVersion> guests,
        LiveJackpotStore jackpots,
        TimeProvider time,
        ILogger<XocDiaC5Game<TVersion>> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Table = TVersion.Table;
        Guests = guests;
        Jackpots = jackpots;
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

    /// <summary>The core's jackpot pops (the jackpot page, 329: a player's share at 104, the history 117/118 - read only).</summary>
    internal LiveJackpotStore Jackpots { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §6).</summary>
    internal XocDiaC5VirtualTable<TVersion> Guests { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal XocDiaC5Scene Shown(XocDiaC5Scene scene, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return XocDiaC5Frames.WithGuests(scene, totals, players);
    }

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

    [LoggerMessage(Level = LogLevel.Error, Message = "{Game}'s virtual table is on but Crowd:Uses names no guests for game {GameId}: it shows nobody")]
    public static partial void Nameless(ILogger logger, string game, short gameId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: the crowd's names could not be read; the last ones stand")]
    public static partial void NamesUnread(ILogger logger, Exception exception, string game);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    public static partial void ChatFailed(ILogger logger, Exception exception, string game, long heldBack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: drawing our round's guests failed; a pop of it may be shared on nobody ({HeldBack} more failures held back)")]
    public static partial void FollowFailed(ILogger logger, Exception exception, string game, long heldBack);
}
