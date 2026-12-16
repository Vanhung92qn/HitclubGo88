using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// Tells this host's Keno sockets what the table does (docs/cong/go88/HOP-DONG-KENO.md §5): <c>{"created_game": …}</c> once a new round is
/// open, <c>{"game_result": …}</c> once a round is SETTLED. It learns both from the database, read every <see cref="Every"/>: what it tells
/// was committed before — a round's balls are told only once its settlement's COMMIT made them public (§3.4), whichever host settled it.
/// The first read tells nothing: what was then is the pages' to ask (<c>odds</c>, <c>result</c>). A drain participant: when the host stops,
/// its sockets are closed with 1012 and the pages reconnect to the other colour.
/// </summary>
internal sealed partial class KenoTwentyOfEightyNarrator(
    KenoTwentyOfEightyHistoryStore history, BusinessCalendar calendar, TimeProvider time, KenoTwentyOfEightyMetrics metrics,
    ILogger<KenoTwentyOfEightyNarrator> logger)
    : BackgroundService, IDrainParticipant
{
    /// <summary>How often the table is read: the frames come at most this late after the round moved.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);

    private readonly Lock _lock = new();
    private readonly HashSet<KenoTwentyOfEightySocket> _sockets = [];
    private bool _draining;
    private volatile bool _primed;
    private long? _toldOpen;
    private long? _toldSettled;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _sockets.Count;
            }
        }
    }

    /// <summary>The first read is done: from now on, a round that opens or is settled is told.</summary>
    internal bool Primed => _primed;

    /// <summary>A socket told the table's frames until disposed; one that joins while the host drains is closed at once.</summary>
    public IDisposable Join(KenoTwentyOfEightySocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        bool draining;
        lock (_lock)
        {
            _sockets.Add(socket);
            draining = _draining;
        }

        if (draining)
        {
            socket.Close(Closing.ServiceRestart);
        }

        return new Membership(this, socket);
    }

    public Task DrainAsync(CancellationToken cancellationToken)
    {
        KenoTwentyOfEightySocket[] sockets;
        lock (_lock)
        {
            _draining = true;
            sockets = [.. _sockets];
        }

        foreach (var socket in sockets)
        {
            socket.Close(Closing.ServiceRestart);
        }

        return Task.CompletedTask;
    }

    /// <summary>One read of the table and what it tells: the frames due, each sent to every socket. Internal for the tests.</summary>
    internal async Task TellAsync(CancellationToken cancellationToken)
    {
        var read = await history.ReadTableAsync(cancellationToken).ConfigureAwait(false);
        var latest = read.Latest;
        if (!_primed)
        {
            _toldOpen = latest is { Status: KenoTwentyOfEightyRoundStatus.Open } ? latest.Id : null;
            _toldSettled = latest is { Status: KenoTwentyOfEightyRoundStatus.Settled } ? latest.Id : null;
            _primed = true;
            return;
        }

        if (latest is { Status: KenoTwentyOfEightyRoundStatus.Open } && latest.Id != _toldOpen)
        {
            _toldOpen = latest.Id;
            Tell("created_game", KenoTwentyOfEightyBodies.Odds(latest, read, time.GetUtcNow(), calendar));
        }

        if (latest is { Status: KenoTwentyOfEightyRoundStatus.Settled } && latest.Id != _toldSettled)
        {
            _toldSettled = latest.Id;
            Tell("game_result", KenoTwentyOfEightyBodies.Result(latest, calendar));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every, time);
        do
        {
            try
            {
                await TellAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Read again at the next tick — the pages' frames are not worth the host: a frame missed while the database is away is the
                // pages' to ask again (they reload on reconnect). One that is no outage is a fault to see.
                if (DatabaseErrors.IsTransient(ex))
                {
                    Log.Unread(logger, ex);
                }
                else
                {
                    Log.Failed(logger, ex);
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private void Tell(string kind, JsonObject data)
    {
        var frame = System.Text.Encoding.UTF8.GetBytes(new JsonObject { [kind] = data }.ToJsonString());
        KenoTwentyOfEightySocket[] sockets;
        lock (_lock)
        {
            sockets = [.. _sockets];
        }

        foreach (var socket in sockets)
        {
            socket.Send(frame);
        }

        metrics.Told(kind);
    }

    private void Leave(KenoTwentyOfEightySocket socket)
    {
        lock (_lock)
        {
            _sockets.Remove(socket);
        }
    }

    private sealed class Membership(KenoTwentyOfEightyNarrator narrator, KenoTwentyOfEightySocket socket) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                narrator.Leave(socket);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno 2415: the table could not be read; read again at the next tick")]
        public static partial void Unread(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno 2415: telling the table failed; tried again at the next tick")]
        public static partial void Failed(ILogger logger, Exception exception);
    }
}
