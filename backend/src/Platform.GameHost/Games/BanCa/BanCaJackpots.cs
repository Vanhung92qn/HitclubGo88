using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// What a version's jackpots did since the last reading: their amounts (and whether they moved), and the pops any host made. Told to the
/// sockets of that version only.
/// </summary>
internal sealed record BanCaJackpotNews(short GameId, IReadOnlyDictionary<RoomKind, long> Amounts, bool Moved, IReadOnlyList<BanCaPopNotice> Pops)
{
    /// <summary>1007's entries (docs/HOP-DONG-BAN-CA.md §3.3): room 1's 0, then rooms 3 and 4 — room 4's 2033 reads its own entry unguarded.</summary>
    public static IReadOnlyList<(int Kind, long Amount)> LobbyEntries(IReadOnlyDictionary<RoomKind, long> amounts) =>
        [(1, 0), (3, amounts.GetValueOrDefault(RoomKind.Dragon)), (4, amounts.GetValueOrDefault(RoomKind.Frog))];

    /// <summary>A pop's notice (1008 to a lobby, 2036 to a desk): <c>typ</c> 1 with the boss's kind (docs §12.3).</summary>
    public static JsonObject Notice(int requestId, BanCaPopNotice pop) =>
        BanCaFrames.JackpotNotice(requestId, pop.DisplayName, pop.Room == (short)RoomKind.Dragon ? FishKinds.Dragon : FishKinds.GoldenFrog, pop.Amount);
}

/// <summary>
/// The two jackpots of rooms 3 and 4 as this host last read them (docs/THIET-KE-BAN-CA.md §10.1), and the pops it has told. Read
/// every <see cref="Every"/> while a Bắn Cá socket is open here (<see cref="BanCaJackpotPump"/>): the amounts — 1007 to the
/// lobbies, 2033 to the desks of their rooms, when they moved — and the pops since the last reading, any host's, read from the
/// database (never told from a batch: after a COMMIT nothing waits, CLAUDE.md §3.3) — 1008 to the lobbies, 2036 to the desks.
/// For display only: money reads its jackpot under its lock.
/// </summary>
internal sealed class BanCaJackpots(BanCaSessionStore store, BanCaSockets sockets, BanCaVersion version)
{
    /// <summary>How often the jackpots are read while a socket is open here.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    /// <summary>At most this many pops told a reading: more is a burst no banner keeps up with, the rest wait for the next.</summary>
    private const int MostPops = 10;

    private static readonly IReadOnlyDictionary<RoomKind, long> Unread = new Dictionary<RoomKind, long>();

    private readonly Lock _lock = new();
    private IReadOnlyDictionary<RoomKind, long> _amounts = Unread;
    private long? _toldPop;

    /// <summary>The amounts as last read (none before the first reading).</summary>
    public IReadOnlyDictionary<RoomKind, long> Amounts
    {
        get
        {
            lock (_lock)
            {
                return _amounts;
            }
        }
    }

    /// <summary>A room's jackpot of version <paramref name="gameId"/> as last read, or null: never read, or not the version read here.</summary>
    public long? AmountOf(short gameId, RoomKind room) =>
        gameId == version.GameId && Amounts.TryGetValue(room, out var amount) ? amount : null;

    /// <summary>
    /// One reading (the pump's, one at a time): the amounts and the pops since the last one told — from the newest pop when the
    /// host starts telling, so a pop made while nobody was here is never told late — told to every socket here when anything is new.
    /// </summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        var amounts = await store.ReadJackpotsAsync(version.GameId, cancellationToken).ConfigureAwait(false);
        long after;
        lock (_lock)
        {
            after = _toldPop ?? -1;
        }

        if (after < 0)
        {
            after = await store.LastPopIdAsync(cancellationToken).ConfigureAwait(false);
        }

        var pops = await store.ReadPopsAfterAsync(version.GameId, after, MostPops, cancellationToken).ConfigureAwait(false);
        bool moved;
        lock (_lock)
        {
            moved = ReferenceEquals(_amounts, Unread) || !_amounts.OrderBy(pair => pair.Key).SequenceEqual(amounts.OrderBy(pair => pair.Key));
            _amounts = amounts;
            _toldPop = pops.Count > 0 ? pops[^1].Id : after;
        }

        if (moved || pops.Count > 0)
        {
            sockets.Jackpots(new BanCaJackpotNews(version.GameId, amounts, moved, pops));
        }
    }

    /// <summary>Nobody here: the next reading starts again from the newest pop.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _toldPop = null;
        }
    }
}

/// <summary>Reads the jackpots every <see cref="BanCaJackpots.Every"/> while a Bắn Cá socket is open here. A reading that fails is tried at the next tick.</summary>
internal sealed partial class BanCaJackpotPump(BanCaJackpots jackpots, BanCaSockets sockets, TimeProvider time, ILogger<BanCaJackpotPump> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(BanCaJackpots.Every, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (sockets.Count == 0)
                {
                    jackpots.Forget();
                    continue;
                }

                try
                {
                    await jackpots.ReadAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    LogReadFailed(logger, ex.Message);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Bắn Cá jackpots could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string reason);
}
