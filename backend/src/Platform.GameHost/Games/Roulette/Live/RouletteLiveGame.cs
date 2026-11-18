using Games.Roulette.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>
/// Roulette C5 (gid 435) on the core's C5 game socket (docs/THIET-KE-ROULETTE-C5.md §2): the page's <c>gameId</c> <c>lctp_roulette_77886</c>,
/// a seat for each socket, and what the seats share — the betting desk, the ledger's balance reads and the database's budget, the game's
/// rules and round timing, and the day's top tippers read once for every page. Holds no state of its own beyond them.
/// </summary>
internal sealed partial class RouletteLiveGame : IC5LiveGame, IDisposable
{
    /// <summary>How long the day's top tippers are kept: the page asks after EVERY 101 (r000/C5RoulletDataManager.ts:291), a second a page.</summary>
    public static readonly TimeSpan TopTippersKept = TimeSpan.FromSeconds(5);

    /// <summary>The tippers 114 lists: the popup shows ten (r002/C5RoulletRankPopup.ts:215-242).</summary>
    public const int TopTippers = 10;

    private readonly SemaphoreSlim _topRead = new(1, 1);
    private TopRead? _top;

    public RouletteLiveGame(
        ILiveBetDesk desk,
        ILedgerAccounts ledger,
        DatabaseWork database,
        LiveBettingOptions betting,
        ILiveRulesCatalog catalog,
        RouletteLiveVirtualTable guests,
        TimeProvider time,
        ILogger<RouletteLiveGame> logger)
    {
        ArgumentNullException.ThrowIfNull(betting);
        ArgumentNullException.ThrowIfNull(catalog);
        Desk = desk;
        Guests = guests;
        Ledger = ledger;
        Database = database;
        Time = time;
        Logger = logger;
        Rules = catalog.RulesOf(RouletteLiveRules.Id)
            ?? throw new InvalidOperationException($"Roulette C5 ({RouletteLiveRules.Id}) is served with no rules in the live rules' catalog.");
        Timing = betting.TimingOf(RouletteLiveRules.Id);
        Failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => RouletteLiveRules.Id;

    public string WireGameId => RouletteLiveWire.GameId;

    /// <summary>
    /// The page's message budget (live-core-13; docs/THIET-KE-ROULETTE-C5.md §8.1): 60 at once, then one every 100 ms. Each chip is two
    /// messages — its 200 and the 216 the page sends after every 101 (r000/C5RoulletDataManager.ts:291) — and a player may hold 32 numbers a
    /// round: the core's default (20, then one every 250 ms) cut a player off at the 31st message in 2.9 s (the real-client e2e of
    /// 2026-11-18). Past it the socket holds the page back; nothing is closed or dropped.
    /// </summary>
    public C5MessageBudget MessageBudget { get; } = new(60, TimeSpan.FromMilliseconds(100));

    internal ILiveBetDesk Desk { get; }

    internal ILedgerAccounts Ledger { get; }

    internal DatabaseWork Database { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal ILiveRules Rules { get; }

    /// <summary>The game's round timing, as its driver lays its rounds (Live:Betting, per gid).</summary>
    internal LiveRoundTiming Timing { get; }

    /// <summary>One throttle for every seat's failed reads: a database that is down is said every 10 s, not by every socket every second.</summary>
    internal LogThrottle Failures { get; }

    /// <summary>The virtual table: its guests' money and number, added to what the page is shown (display only, §7).</summary>
    internal RouletteLiveVirtualTable Guests { get; }

    /// <summary>The scene as the page is shown it: with the virtual table's guests on our round of it.</summary>
    internal RouletteLiveScene Shown(RouletteLiveScene scene, DateTimeOffset now)
    {
        if (scene.Round is not { } round)
        {
            return scene;
        }

        var (totals, players) = Guests.ShownAt(round, now);
        return RouletteLiveFrames.WithGuests(scene, totals, players);
    }

    public IC5LiveSeat Seat(C5LiveSocket socket) => new RouletteLiveSeat(socket, this);

    /// <summary>
    /// The business day's top tippers (the core's, test accounts left out), read at most once every <see cref="TopTippersKept"/> for every
    /// page on this host. A failed read throws: the seat tells nothing rather than an empty ranking that is not the day's (CLAUDE.md rule 20).
    /// </summary>
    internal async Task<IReadOnlyList<LiveTipper>> TopTippersAsync(CancellationToken stop)
    {
        if (Fresh() is { } kept)
        {
            return kept;
        }

        await _topRead.WaitAsync(stop);
        try
        {
            if (Fresh() is { } read)
            {
                return read;
            }

            var tippers = await Database.BoundedAsync(token => Desk.ReadTopTippersAsync(GameId, TopTippers, token), stop);
            Volatile.Write(ref _top, new TopRead(Time.GetUtcNow(), tippers));
            return tippers;
        }
        finally
        {
            _topRead.Release();
        }
    }

    public void Dispose() => _topRead.Dispose();

    private IReadOnlyList<LiveTipper>? Fresh() =>
        Volatile.Read(ref _top) is { } top && Time.GetUtcNow() - top.At < TopTippersKept ? top.Tippers : null;

    private sealed record TopRead(DateTimeOffset At, IReadOnlyList<LiveTipper> Tippers);

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette C5: a read for player {PlayerId}'s page failed; it is tried again ({HeldBack} more held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long playerId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Roulette C5: round {RoundId}'s gates do not add up to what it paid player {PlayerId}; its win is not told")]
        public static partial void DoesNotAddUp(ILogger logger, long roundId, long playerId);
    }
}
