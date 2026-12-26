using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// What Siêu Tốc MD5's sockets are told (docs/cong/go88/HOP-DONG-LO-DE.md §6.2), read from the DATABASE and nothing else: every
/// <see cref="Poll"/> it reads each stream's open draw (its md5, never its sheet) and its newest settled draws
/// (<see cref="LoDeMd5Store.ReadBoardAsync"/>), and tells the sockets of a stream what changed — a draw newly SETTLED (201, its sheet and
/// origin: its settlement has committed, CLAUDE.md rule 19), then a draw newly opened (200, its md5). Whichever host drives, every host's
/// sockets are told the same, from the same rows; a host that missed a read tells what it finds at the next. "Không lộ" (§7) holds by
/// construction: the board has no sheet of a draw that is not settled.
/// </summary>
internal sealed partial class LoDeMd5Narrator(
    LoDeMd5Store store, DatabaseWork database, LoDeMd5Options options, BusinessCalendar calendar, TimeProvider time, ILogger<LoDeMd5Narrator> logger)
    : BackgroundService, IDrainParticipant, ISweptSocketBook
{
    /// <summary>How often the board is read: a draw's 201 and the next one's 200 reach the client within it.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    /// <summary>The settled draws <c>lr</c> has: the client's picker shows five (SC:3661-3664).</summary>
    public const int ShownSettled = 5;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    private readonly ConcurrentDictionary<LoDeMd5Socket, byte> _sockets = new();
    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private Snapshot? _snapshot;
    private int _draining;

    /// <summary>The newest board and the host's timestamp when it was read; null before the first read.</summary>
    private sealed record Snapshot(LoDeMd5Board Board, long ReadAt);

    public bool IsDraining => Volatile.Read(ref _draining) == 1;

    /// <summary>The newest board and the database's clock now: what every page has been told, or is being told; null before the first read.</summary>
    public (LoDeMd5Board Board, DateTimeOffset Now)? Seen => Volatile.Read(ref _snapshot) is { } snapshot ? (snapshot.Board, NowOf(snapshot)) : null;

    /// <summary>A socket told every change of its stream from now on, until the returned handle is disposed.</summary>
    public IDisposable Join(LoDeMd5Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _sockets[socket] = 0;
        return new Membership(this, socket);
    }

    /// <summary>
    /// Frame 100 for <paramref name="stream"/> (§6.2): the stream <c>g</c>, its open draw <c>cr</c> — seconds left, key, md5 — and its
    /// settled draws <c>lr</c>, newest first. Null before the board was first read. With no open draw (the switch closed, between a close
    /// and the next opening) <c>cr</c> is the draw the schedule has open now, its md5 empty: the client shows none (SC:3691).
    /// </summary>
    public string? WelcomeOf(LoDeMd5Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (Volatile.Read(ref _snapshot) is not { } snapshot)
        {
            return null;
        }

        var now = NowOf(snapshot);
        var view = snapshot.Board.Streams.FirstOrDefault(shown => shown.Stream == stream.Key);
        var current = view?.Open is { } open
            ? new CurrentDraw(SecondsUntil(open.Draw.ClosesAt, now), open.Draw.DrawKey, open.Md5 ?? string.Empty)
            : ScheduledNow(stream, now);
        IReadOnlyList<SettledDraw> settled = [.. (view?.Settled ?? []).Select(SettledOf)];
        return JsonSerializer.Serialize(new Welcome(100, new StreamName(stream.Id, stream.Name), current, settled), Json);
    }

    /// <summary>Reads the board every <see cref="Poll"/> until the host stops, and tells the sockets what changed.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IReadOnlyList<string> streams = [.. options.Streams.Select(stream => stream.Key)];
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var board = await database.BoundedAsync(ct => store.ReadBoardAsync(LoDeMd5Options.GameId, streams, ShownSettled, ct), stoppingToken);
                var read = new Snapshot(board, time.GetTimestamp());
                var before = Volatile.Read(ref _snapshot);
                Volatile.Write(ref _snapshot, read);
                if (before is not null)
                {
                    Tell(before.Board, read);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unread(logger, DatabaseWork.Describe(ex), heldBack);
                }
            }

            try
            {
                await Task.Delay(Poll, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Tells the sockets that are drawn: their sockets told to go — the client opens another, on a host that runs.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _draining, 1);
        await Task.WhenAll(_sockets.Keys.Select(socket => socket.CloseAsync(cancellationToken)));
    }

    /// <summary>
    /// The logins of the sockets here, for the login sweep: each socket's login was live when it opened, and nothing told it since — a
    /// logged-out or locked player's page went on being told every draw.
    /// </summary>
    public long[] LoginIds() => [.. _sockets.Keys.Select(socket => socket.Player.LoginId).Distinct()];

    /// <summary>The sockets of those logins closed, whatever the reason: the client that opens another is refused its token (§6.1).</summary>
    public void EndLogins(IReadOnlySet<long> loginIds, LoginEnd reason)
    {
        ArgumentNullException.ThrowIfNull(loginIds);
        foreach (var socket in _sockets.Keys.Where(socket => loginIds.Contains(socket.Player.LoginId)))
        {
            socket.Close();
        }
    }

    /// <summary>Each stream's draws newly settled (201, oldest first) and its draw newly opened (200), from one board to the next.</summary>
    private void Tell(LoDeMd5Board before, Snapshot after)
    {
        var now = NowOf(after);
        foreach (var view in after.Board.Streams)
        {
            var was = before.Streams.FirstOrDefault(shown => shown.Stream == view.Stream);
            var lastSettled = was?.Settled.Count > 0 ? was.Settled[0].Draw.Id : long.MinValue;
            var frames = new List<string>();
            foreach (var settled in view.Settled.Where(draw => draw.Draw.Id > lastSettled).Reverse())
            {
                var shown = SettledOf(settled);
                frames.Add(JsonSerializer.Serialize(new RoundResult(201, shown.No, shown.Result, shown.Md5, shown.Origin), Json));
            }

            if (view.Open is { } open && open.Draw.Id != was?.Open?.Draw.Id)
            {
                frames.Add(JsonSerializer.Serialize(new NewRound(200, SecondsUntil(open.Draw.ClosesAt, now), open.Draw.DrawKey, open.Md5 ?? string.Empty), Json));
            }

            if (frames.Count == 0)
            {
                continue;
            }

            foreach (var socket in _sockets.Keys.Where(socket => socket.Stream.Key == view.Stream))
            {
                foreach (var frame in frames)
                {
                    socket.Send(frame);
                }
            }
        }
    }

    private CurrentDraw ScheduledNow(LoDeMd5Stream stream, DateTimeOffset now)
    {
        var draw = stream.Schedule.OpenAt(calendar, now);
        return new CurrentDraw(SecondsUntil(draw.ClosesAt, now), draw.Key, string.Empty);
    }

    /// <summary>The database's clock now, as the read saw it plus the host's time since.</summary>
    private DateTimeOffset NowOf(Snapshot snapshot) => snapshot.Board.Now + time.GetElapsedTime(snapshot.ReadAt);

    private static SettledDraw SettledOf(LoDeMd5Draw draw)
    {
        var record = LoDeMd5Rest.ResultRecordOf(draw);
        return new SettledDraw(record.Code, record.Result, record.Md5, record.Origin);
    }

    /// <summary>Whole seconds from <paramref name="now"/> to <paramref name="at"/>, rounded up; 0 once it has come (never the client's −1).</summary>
    internal static int SecondsUntil(DateTimeOffset at, DateTimeOffset now)
    {
        var ticks = (at - now).Ticks;
        return ticks <= 0 ? 0 : (int)((ticks + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    private sealed class Membership(LoDeMd5Narrator narrator, LoDeMd5Socket socket) : IDisposable
    {
        public void Dispose() => narrator._sockets.TryRemove(socket, out _);
    }

    // The frames: every name as SC:3541-3676 reads it, written out (CLAUDE.md §2).

    internal sealed record Welcome(
        [property: JsonPropertyName("c")] int C,
        [property: JsonPropertyName("g")] StreamName G,
        [property: JsonPropertyName("cr")] CurrentDraw Cr,
        [property: JsonPropertyName("lr")] IReadOnlyList<SettledDraw> Lr);

    internal sealed record StreamName(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("name")] string Name);

    internal sealed record CurrentDraw(
        [property: JsonPropertyName("t")] int T,
        [property: JsonPropertyName("no")] string No,
        [property: JsonPropertyName("md5")] string Md5);

    internal sealed record SettledDraw(
        [property: JsonPropertyName("no")] string No,
        [property: JsonPropertyName("result")] LoDeMd5Rest.DrawResult Result,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("origin")] string Origin);

    internal sealed record NewRound(
        [property: JsonPropertyName("c")] int C,
        [property: JsonPropertyName("t")] int T,
        [property: JsonPropertyName("no")] string No,
        [property: JsonPropertyName("md5")] string Md5);

    internal sealed record RoundResult(
        [property: JsonPropertyName("c")] int C,
        [property: JsonPropertyName("no")] string No,
        [property: JsonPropertyName("result")] LoDeMd5Rest.DrawResult Result,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("origin")] string Origin);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: the sockets' board could not be read: {Reason}; they are told at the next read; {HeldBack} more since the last line")]
        public static partial void Unread(ILogger logger, string reason, long heldBack);
    }
}
