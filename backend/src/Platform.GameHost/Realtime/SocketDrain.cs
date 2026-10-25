namespace Platform.GameHost.Realtime;

/// <summary>
/// Work that must end before the sockets do when the host is told to stop (docs/THIET-KE-P4.md §4.7.1, step 2): from P5
/// the game actors stop opening rounds and settle or refund the ones in progress. P4 registers none; the drain runs every
/// registered participant, in order, before it closes any socket.
/// </summary>
internal interface IDrainParticipant
{
    Task DrainAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Drains the host when it is told to stop — SIGTERM from Compose, the old colour of a blue/green switch
/// (docs/THIET-KE-P4.md §4.7.1):
/// <list type="number">
/// <item><b>Draining.</b> A socket admitted from now on is closed at once. Few still come: the host's services stop
///   concurrently (<see cref="RealtimeEndpoints"/>), so Kestrel stops listening at the start, and Caddy sends the new
///   openings to the other colour.</item>
/// <item><b>The participants</b>, in order — every one: one that fails is logged and the drain goes on.</item>
/// <item><b>Every socket closed with 1012 "service restart"</b>, each at a moment drawn uniformly within
///   <see cref="Window"/>: the clients come back spread out (client patch 5.1 adds 0.5–2.5 s of its own), not as one
///   storm on the new colour. Each close follows the rules of any close: the replies already queued go first, and a
///   client that does not answer is cut off <see cref="SocketConnection.CloseGrace"/> after.</item>
/// </list>
/// Kestrel waits for the connections to end; the host gives it all <see cref="ShutdownTimeout"/>, below Compose's
/// stop_grace_period (90 s), after which Docker would kill it.
/// </summary>
internal sealed partial class SocketDrain(TimeProvider time, IEnumerable<IDrainParticipant> participants, ILogger<SocketDrain> logger)
    : IHostedService
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(75);

    /// <summary>
    /// The participants' share of the stop: what is left of <see cref="ShutdownTimeout"/> once the sockets' window and their
    /// close grace are kept. Past it a participant is left to finish alone — one deaf to its token held up the ones after it
    /// and every socket until Kestrel cut them, and one that took the whole stop left the sockets no window (review P4.6
    /// round 5).
    /// </summary>
    public static readonly TimeSpan ParticipantsShare = ShutdownTimeout - Window - SocketConnection.CloseGrace;

    // Where a late end falls, in its line (HearLater).
    private const string AfterItsShare = "after its share of the stop";
    private const string WithNoneOfTheShare = "with none of the share of the stop";

    private readonly Lock _lock = new();

    // Each socket of the host, and its end: one that ends within the window is not waited for.
    private readonly Dictionary<SocketSession, TaskCompletionSource> _sessions = [];
    private readonly TaskCompletionSource _listed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _draining;

    public bool IsDraining
    {
        get
        {
            lock (_lock)
            {
                return _draining;
            }
        }
    }

    /// <summary>
    /// Done once a stop, its participants' turn over, has listed the sockets to close and set each one's moment in the window.
    /// Nothing in the host waits on it: a test moving a fake clock waits on it first, as the participants' turn takes real time.
    /// </summary>
    internal Task Listed => _listed.Task;

    /// <summary>A socket of this host, from its admission to its end. One that joins while the host drains is closed at once.</summary>
    public IDisposable Join(SocketSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        bool draining;
        lock (_lock)
        {
            _sessions.Add(session, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            draining = _draining;
        }

        if (draining)
        {
            session.Drain();
        }

        return new Membership(this, session);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// The host is stopping: the participants, then every socket closed within the window. Returns once each has been told
    /// to close or has ended on its own; Kestrel then waits for the connections themselves. A stop out of time closes the
    /// rest at once.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _draining = true;
        }

        // The participants' turn never throws — a report that failed is kept for the end — so every socket is told 1012
        // whatever that turn met: a line that threw there skipped the 1012s, and Kestrel cut every socket at 75 s with 1006,
        // what rounds 4 and 5 fixed for a participant that failed (review P4.6 round 8).
        var faults = new List<Exception>();
        await DrainParticipantsAsync(faults, cancellationToken);
        await CloseSocketsAsync(cancellationToken);

        if (faults.Count > 0)
        {
            // Reports that failed on the way: the participants after them ran, the sockets got their 1012; the host tells it.
            throw new AggregateException("The drain could not report on its participants.", faults);
        }
    }

    /// <summary>
    /// Each participant in turn, within the participants' share of the stop. A report about one that fails — its line threw —
    /// is kept for the end: the next ones still run (review P4.6 round 8).
    /// </summary>
    private async Task DrainParticipantsAsync(List<Exception> faults, CancellationToken cancellationToken)
    {
        using var share = new CancellationTokenSource(ParticipantsShare, time);
        using var participantsTime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, share.Token);
        foreach (var participant in participants)
        {
            try
            {
                await DrainOneAsync(participant, participantsTime);
            }
            catch (Exception ex)
            {
                faults.Add(ex);
            }
        }
    }

    /// <summary>One participant: what it does is its own; what it did is told. Only a report can throw out of here.</summary>
    private async Task DrainOneAsync(IDrainParticipant participant, CancellationTokenSource participantsTime)
    {
        var name = participant.GetType().Name;
        // The share spent before its turn: told with its token cancelled, it may stop what it opens, never settle anything.
        var givenNone = participantsTime.IsCancellationRequested;
        Task? draining = null;
        try
        {
            draining = participant.DrainAsync(participantsTime.Token);
            await draining.WaitAsync(participantsTime.Token);
        }
        catch (OperationCanceledException) when (participantsTime.IsCancellationRequested)
        {
            // Its share of the stop is over: the ones after it are told at once, and the sockets keep their window. Heard
            // first, then told: a line that threw before left it unheard (review P4.6 round 8).
            if (draining is not null)
            {
                HearLater(draining, name, givenNone);
            }

            if (givenNone)
            {
                Log.ParticipantGivenNoTime(logger, name);
            }
            else
            {
                Log.ParticipantOutOfTime(logger, name);
            }
        }
        catch (Exception ex)
        {
            // Logged, and the drain goes on: one participant that failed skipped the ones after it, and no socket was told
            // 1012 — Kestrel cut each at the end of ShutdownTimeout, 1006 (review P4.6 round 4).
            Log.ParticipantFailed(logger, ex, name);
        }
    }

    /// <summary>Every socket closed with 1012 within the window; the closes on their way before any line about them.</summary>
    private async Task CloseSocketsAsync(CancellationToken cancellationToken)
    {
        (SocketSession Session, Task Ended)[] sessions;
        lock (_lock)
        {
            sessions = [.. _sessions.Select(pair => (pair.Key, pair.Value.Task))];
        }

        var closing = Task.WhenAll(sessions.Select(pair => CloseWithinWindowAsync(pair.Session, pair.Ended, cancellationToken)));
        _listed.TrySetResult();
        try
        {
            Log.Draining(logger, sessions.Length, Window.TotalSeconds);
        }
        finally
        {
            await closing;
        }

        Log.Drained(logger, sessions.Length);
    }

    /// <summary>
    /// A participant past its share runs on alone — until the process exits, at the end of <see cref="ShutdownTimeout"/> at
    /// the latest, which cuts it off: P5 recovers on startup the rounds it leaves unsettled. How it ends is heard: finished
    /// (Information); given up at its token, or failed — what it was settling may be left unsettled (Error). Unobserved, a
    /// refund that threw after the share left no trace at all (review P4.6 round 6); one that gave up at its token, the usual
    /// .NET way, read as finished (round 7); one given none of the share was told it ended "after its share" (round 8).
    /// </summary>
    private void HearLater(Task draining, string participant, bool givenNone)
    {
        var when = givenNone ? WithNoneOfTheShare : AfterItsShare;
        draining.ContinueWith(
            ended =>
            {
                if (ended.IsFaulted)
                {
                    Log.ParticipantFailedLate(logger, ended.Exception!.GetBaseException(), participant, when);
                }
                else if (ended.IsCanceled)
                {
                    Log.ParticipantGaveUpLate(logger, participant, when);
                }
                else
                {
                    Log.ParticipantFinishedLate(logger, participant, when);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task CloseWithinWindowAsync(SocketSession session, Task ended, CancellationToken cancellationToken)
    {
        // No money decision depends on it: System.Random is right here. Cancelled (the stop ran out of time), the delay ends
        // the wait as well: closed now.
        var moment = Task.Delay(Window * System.Random.Shared.NextDouble(), time, cancellationToken);
        if (await Task.WhenAny(moment, ended) == ended)
        {
            // The client went, or the socket closed for a reason of its own: nothing left to close.
            return;
        }

        session.Drain();
    }

    private void Leave(SocketSession session)
    {
        TaskCompletionSource? ended;
        lock (_lock)
        {
            _sessions.Remove(session, out ended);
        }

        ended?.TrySetResult();
    }

    private sealed class Membership(SocketDrain drain, SocketSession session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                drain.Leave(session);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining: {Count} socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);

        [LoggerMessage(Level = LogLevel.Information, Message = "Drained: {Count} socket(s) told to close")]
        public static partial void Drained(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Error, Message = "Drain participant {Participant} failed; the drain goes on")]
        public static partial void ParticipantFailed(ILogger logger, Exception exception, string participant);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Drain participant {Participant} ran out of the participants' share of the stop; the drain goes on")]
        public static partial void ParticipantOutOfTime(ILogger logger, string participant);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Drain participant {Participant} was given none of the participants' share of the stop: it was spent before its turn; the drain goes on")]
        public static partial void ParticipantGivenNoTime(ILogger logger, string participant);

        [LoggerMessage(Level = LogLevel.Error, Message = "Drain participant {Participant} gave up at its token {When}: what it was settling may be left unsettled")]
        public static partial void ParticipantGaveUpLate(ILogger logger, string participant, string when);

        [LoggerMessage(Level = LogLevel.Error, Message = "Drain participant {Participant} failed {When}: what it was settling may be left unsettled")]
        public static partial void ParticipantFailedLate(ILogger logger, Exception exception, string participant, string when);

        [LoggerMessage(Level = LogLevel.Information, Message = "Drain participant {Participant} finished {When}")]
        public static partial void ParticipantFinishedLate(ILogger logger, string participant, string when);
    }
}
