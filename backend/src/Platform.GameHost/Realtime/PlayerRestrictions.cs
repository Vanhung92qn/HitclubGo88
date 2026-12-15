using System.Threading.Channels;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Realtime;

/// <summary>How a gate stands to a person and a game.</summary>
internal enum GameAccessKind
{
    /// <summary>Not banned, as of the last answer of the database (while reads answer, or failing for no longer than <see cref="PlayerRestrictions.StaleAfter"/>).</summary>
    Allowed,

    /// <summary>Banned from this game: until a time, or for good.</summary>
    Banned,

    /// <summary>Never read, or reads failing and the last answer older than <see cref="PlayerRestrictions.StaleAfter"/>: refused, as banned (closed — rule 16).</summary>
    Unknown,
}

/// <summary>A gate's answer: may this person play this game now; when not, the words the player is told (§8).</summary>
internal readonly record struct GameAccess(GameAccessKind Kind, DateTimeOffset? Until)
{
    public static readonly GameAccess Allowed = new(GameAccessKind.Allowed, null);

    public bool IsAllowed => Kind == GameAccessKind.Allowed;

    /// <summary>The words of a refusal: the ban and its time (as the business calendar reads it), or busy; never the admin's reason (Q7).</summary>
    public string Words(BusinessCalendar calendar) => Kind switch
    {
        GameAccessKind.Allowed => throw new InvalidOperationException("An allowed command has no refusal."),
        GameAccessKind.Banned when Until is { } until => IdentityMessages.GameBannedUntil(until, calendar),
        GameAccessKind.Banned => IdentityMessages.GameBanned,
        _ => IdentityMessages.Busy,
    };
}

/// <summary>
/// A chat gate's answer (part B3): may this person say a line in this game now — its chat closed everywhere or in this game, the latest
/// until of the bans that reach it (or for good, null, when one of them is).
/// </summary>
internal readonly record struct ChatAccess(GameAccessKind Kind, DateTimeOffset? Until)
{
    public static readonly ChatAccess Allowed = new(GameAccessKind.Allowed, null);

    public bool IsAllowed => Kind == GameAccessKind.Allowed;

    /// <summary>The words of a refusal (§8): the chat closed, until a time or for good, or busy; never the admin's reason (Q7).</summary>
    public string Words(BusinessCalendar calendar) => Kind switch
    {
        GameAccessKind.Allowed => throw new InvalidOperationException("An allowed line has no refusal."),
        GameAccessKind.Banned when Until is { } until => IdentityMessages.ChatBannedUntil(until, calendar),
        GameAccessKind.Banned => IdentityMessages.ChatBanned,
        _ => IdentityMessages.Busy,
    };
}

/// <summary>The gates' one call: the refusal's words for this person and game, or null (no reader registered — a bare test host — bans nothing).</summary>
internal static class GameGate
{
    public static string? RefusalOf(IServiceProvider services, long playerId, int gameId) =>
        services.GetService<PlayerRestrictions>()?.Refusal(playerId, gameId);
}

/// <summary>
/// A book of sockets each of which plays one game (Bắn Cá's, cc30's seats, the C5 and Volta pages'): told after every read of the bans,
/// it ends the sockets (or seats) of a person now banned from their game — the way out of a long session (Poker AOF, Cờ Úp, Xì Dách,
/// Chắn, a fish table), part B2 §4.4.
/// </summary>
internal interface IGameBanBook
{
    void EndBanned(PlayerRestrictions restrictions);
}

/// <summary>
/// The admin's game bans as this HOST last read them (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §4.2): what every gate of a new
/// command asks — never what money is decided on alone; the card tables' hold and deal ask the database again, in their own transaction
/// (<see cref="PlayerRestrictionSql.MayPlay"/>).
/// </summary>
/// <remarks>
/// Read whole every <see cref="Period"/>, at once on player.restricted and on every (re)connection of the bus, on the database gate's
/// background lane. As the game switches' cache does, a read that fails does NOT leave the last answer standing for ever: once reads FAIL
/// and the last that answered is older than <see cref="StaleAfter"/>, every gate refuses (closed — CLAUDE.md rule 16), with the busy
/// words; and before the first answer. Time alone closes nothing: a clock that jumps while the database answers (a test's) is no
/// outage. A ban's until is compared with this host's clock between two reads.
/// </remarks>
internal sealed partial class PlayerRestrictions(
    IPlayerRestrictionStore store,
    DatabaseWork database,
    IClusterBus bus,
    TimeProvider time,
    ILogger<PlayerRestrictions> logger,
    IEnumerable<IGameBanBook> books,
    BusinessCalendar? calendar = null) : BackgroundService, IClusterSubscriber
{
    /// <summary>How often the bans are read: what a lost player.restricted costs.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    /// <summary>Reads failing, and the last answer older than this: every gate refuses.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(10);

    private readonly BusinessCalendar _calendar = calendar ?? BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private readonly IGameBanBook[] _books = [.. books];

    // Capacity 1, dropped when full: a read already asked for covers every later ask.
    private readonly Channel<bool> _readNow = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    // Replaced whole by each read: any thread reads it without a lock.
    private volatile Snapshot? _snapshot;

    // The last read failed (the database did not answer, or answered an error): from then, the snapshot ages out.
    private volatile bool _failing;
    private IDisposable? _subscription;

    // The loop's own: reads that failed in a row.
    private int _failures;

    /// <summary>The calendar a refusal's time is said by: the one conversion of a time to the player's zone.</summary>
    public BusinessCalendar Calendar => _calendar;

    /// <summary>Any thread; never waits. A bot or a crowd name is never banned (V541's foreign key), but is refused as busy all the same.</summary>
    public GameAccess Check(long playerId, int gameId)
    {
        var snapshot = _snapshot;
        var now = time.GetUtcNow();
        if (snapshot is null || (_failing && now - snapshot.ReadAt > StaleAfter))
        {
            return new GameAccess(GameAccessKind.Unknown, null);
        }

        return snapshot.Bans.TryGetValue((playerId, (short)gameId), out var until) && (until is null || until > now)
            ? new GameAccess(GameAccessKind.Banned, until)
            : GameAccess.Allowed;
    }

    /// <summary>The words a gate refuses with, or null when the person may play the game.</summary>
    public string? Refusal(long playerId, int gameId) => Check(playerId, gameId) is { IsAllowed: false } access ? access.Words(_calendar) : null;

    /// <summary>
    /// A chat gate's question (part B3), any thread, never waits: refused when the person's chat is closed everywhere or in this game and the
    /// ban is not past its until; as busy on the same rule as <see cref="Check"/> (never read, or reads failing past <see cref="StaleAfter"/>).
    /// </summary>
    public ChatAccess CheckChat(long playerId, int gameId)
    {
        var snapshot = _snapshot;
        var now = time.GetUtcNow();
        if (snapshot is null || (_failing && now - snapshot.ReadAt > StaleAfter))
        {
            return new ChatAccess(GameAccessKind.Unknown, null);
        }

        var banned = false;
        var forGood = false;
        DateTimeOffset latest = default;
        foreach (var reach in (ReadOnlySpan<short>)[Everywhere, (short)gameId])
        {
            if (snapshot.Chats.TryGetValue((playerId, reach), out var until) && (until is null || until > now))
            {
                banned = true;
                forGood |= until is null;
                latest = until is { } ends && ends > latest ? ends : latest;
            }
        }

        return !banned ? ChatAccess.Allowed : new ChatAccess(GameAccessKind.Banned, forGood ? null : latest);
    }

    /// <summary>The words a chat gate refuses with, or null when the person may say the line.</summary>
    public string? ChatRefusal(long playerId, int gameId) => CheckChat(playerId, gameId) is { IsAllowed: false } access ? access.Words(_calendar) : null;

    /// <summary>Whether this person is banned from this game as last read — a book's question; unknown is not banned there (nothing ends on it).</summary>
    public bool IsBanned(long playerId, int gameId) => Check(playerId, gameId).Kind == GameAccessKind.Banned;

    /// <summary>
    /// Subscribed, and read once, HERE: hosted services start before the host serves, so no command meets an unread host (it would be
    /// refused as busy). A database that does not answer within the background lane's budget leaves the host unread — closed — and
    /// serving: the loop reads again.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = bus.Subscribe(this);
        await ReadAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _subscription?.Dispose();
        base.Dispose();
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        if (clusterEvent is PlayerRestricted)
        {
            _readNow.Writer.TryWrite(true);
        }

        return Task.CompletedTask;
    }

    public Task OnResyncedAsync(CancellationToken cancellationToken)
    {
        _readNow.Writer.TryWrite(true);
        return Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                using var period = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var asked = _readNow.Reader.WaitToReadAsync(period.Token).AsTask();
                var waited = Task.Delay(Period, time, period.Token);
                await Task.WhenAny(asked, waited);
                await period.CancelAsync();
                _readNow.Reader.TryRead(out _);
                stoppingToken.ThrowIfCancellationRequested();
                await ReadAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>ONE read of the bans, then each book told. The loop's body; tests take it by hand.</summary>
    internal async Task ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var read = await database.BackgroundAsync(store.ReadInForceAsync, cancellationToken);
            var byGame = new Dictionary<(long, short), DateTimeOffset?>(read.GameBans.Count);
            foreach (var ban in read.GameBans)
            {
                byGame[(ban.PlayerId, ban.GameId)] = ban.Until;
            }

            var chats = new Dictionary<(long, short), DateTimeOffset?>(read.ChatBans.Count);
            foreach (var ban in read.ChatBans)
            {
                chats[(ban.PlayerId, ban.GameId ?? Everywhere)] = ban.Until;
            }

            _snapshot = new Snapshot(time.GetUtcNow(), byGame, chats);
            _failing = false;
            _failures = 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _failing = true;

            // Said at the first, second, fourth, eighth... failure in a row: a database that is away says it every two seconds.
            if (int.IsPow2(++_failures))
            {
                Log.ReadFailed(logger, _failures, DatabaseWork.Describe(ex));
            }

            return;
        }

        foreach (var book in _books)
        {
            try
            {
                book.EndBanned(this);
            }
            catch (Exception ex)
            {
                Log.BookFailed(logger, book.GetType().Name, ex);
            }
        }
    }

    /// <summary>A chat ban's key when it reaches every game (no game id is 0).</summary>
    private const short Everywhere = 0;

    /// <summary>The game bans by (player, game), the chat bans by (player, game or <see cref="Everywhere"/>): until, or null for good.</summary>
    private sealed record Snapshot(DateTimeOffset ReadAt, Dictionary<(long, short), DateTimeOffset?> Bans, Dictionary<(long, short), DateTimeOffset?> Chats);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Game bans not read ({Failures} in a row): {Problem}; past 10 s every gate refuses")]
        public static partial void ReadFailed(ILogger logger, int failures, string problem);

        [LoggerMessage(Level = LogLevel.Error, Message = "Game bans: {Book} failed to end the sockets of banned players; the next read finds them")]
        public static partial void BookFailed(ILogger logger, string book, Exception exception);
    }
}
