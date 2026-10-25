using Platform.GameHost.Tables;

namespace Platform.GameHost.Realtime;

/// <summary>What a <see cref="SeatWatch"/> needs of the socket it was made for — the session, and nothing else of it.</summary>
internal interface ISeatSocket
{
    /// <summary>
    /// How long ago the socket last proved a live page (<see cref="SocketConnection.SinceLastPing"/>): the SOCKET's number,
    /// the same for every watch it ever made. Any thread.
    /// </summary>
    TimeSpan SinceLastPing { get; }

    /// <summary>Cancelled when the socket's session ends: nothing waits for a socket that is gone.</summary>
    CancellationToken Stopping { get; }

    /// <summary>
    /// Any thread; never waits and never throws: one turn of the socket's work loop for <paramref name="watch"/>, behind
    /// the frames queued before it. False when it could not be queued — the work queue is full, or the socket is closing.
    /// </summary>
    bool TryQueueTurn(SeatWatch watch);

    /// <summary>Any thread; never waits and never throws: the seat fell behind — its socket is to be closed (1012).</summary>
    void CloseBehind();
}

/// <summary>One frame of a table on its way to a socket, with the binding the table told it for.</summary>
/// <param name="DueAt">A timestamp of the session's clock: the frame is not sent before it (the quiet of a snapshot); 0 when it never waits.</param>
internal readonly record struct ToldFrame(RoomBinding To, WireFrame Frame, long DueAt);

/// <summary>
/// The frames of ONE binding on their way to its socket (<see cref="ISeatWatch"/>, seam 3; docs/THIET-KE-P6.md §5.4,
/// §5.9, §5.11): made by the socket's work loop for each JoinRoom it passes on, written by the table that accepts the
/// join, and emptied by that work loop in turns of its own — in order with the socket's replies, so the answer to a
/// JoinRoom always goes out before the snapshot the table told meanwhile.
/// </summary>
/// <remarks>
/// <para><b>It dies with its binding, and what waits in it dies too.</b> A watch is LIVE, then SEALED (the table took the
/// seat away: what waits is still sent, the leave frame last, nothing after it), then DEAD — or dead at once: cancelled by
/// the table, killed by its socket (its zone logged out, was kicked, logged in as somebody else; the socket ended; its
/// JoinRoom was not accepted), or behind. A dead watch takes nothing and gives nothing: a frame told to an old binding
/// can never be sent on a newer one, whatever the order in which the table and the socket learn of the change.</para>
/// <para><b>Behind.</b> It holds <see cref="Capacity"/> frames at the most. One more — or a turn the work queue refuses —
/// and the seat is behind: the watch dies and has its socket closed (1012). Never a frame skipped for a seat that stays
/// bound: the client's reconnect brings a fresh snapshot, the one way it has to synchronise.</para>
/// <para><b>The last frame of a seal is never lost to a full watch.</b> A watch that holds its 64 frames still takes the
/// leave frame of <see cref="Seal"/> — one frame over the limit, and the last it ever takes — and sends it behind them:
/// nothing is told a sealed watch afterwards, so the one frame more bounds itself. A page is never left at a table that
/// is gone without a word: it reads its leave frame, or — the watch was dead already, or the work queue refused the
/// turn — its socket closes (1012), it reconnects, and its cmd 100 carries no room to go back to.</para>
/// <para><b>The quiet.</b> Every frame told within the quiet of a snapshot waits it out, the leave frame of a sealed
/// watch as any other; the frames keep their order (docs/THIET-KE-P6.md §5.11: a page that came through the table list
/// drops what reaches it while it changes scene, and a leave frame that reaches it there throws its player out to the
/// main lobby with no words).</para>
/// <para>No member that a table calls waits or throws: a table tells a whole step in one go.</para>
/// </remarks>
internal sealed class SeatWatch(ISeatSocket socket, TimeProvider time) : ISeatWatch
{
    /// <summary>The most frames that wait for the socket's work loop (seam 3).</summary>
    public const int Capacity = 64;

    /// <summary>
    /// The longest quiet a snapshot may ask for: far above the frame's policy (600 ms), and a bound on what a table can
    /// make this arithmetic do — a quiet without an end would hold a seat's frames for good.
    /// </summary>
    public static readonly TimeSpan MostQuiet = TimeSpan.FromSeconds(30);

    // A wake fires a moment after its frames are due, never before: a timer counts whole milliseconds.
    private static readonly TimeSpan WakeMargin = TimeSpan.FromMilliseconds(1);

    private const int Live = 0;
    private const int Sealed = 1;
    private const int Dead = 2;

    private readonly Lock _gate = new();

    // Under _gate.
    private readonly Queue<ToldFrame> _waiting = new();
    private long _quietUntil;

    // Written under _gate, read anywhere.
    private int _state;

    // 1 while a turn of the work loop is on its way for the watch; 1 while a wake waits out a quiet.
    private int _turnQueued;
    private int _wakeArmed;

    /// <summary>Its socket is bound through it: a room frame of the socket is its seat's. Any thread.</summary>
    public bool IsLive => Volatile.Read(ref _state) == Live;

    /// <summary>Nothing is taken and nothing will be sent any more. Any thread.</summary>
    public bool IsDead => Volatile.Read(ref _state) == Dead;

    /// <summary>
    /// The SOCKET's number, from the moment the watch is made — a table binds it and may ask in its very next message,
    /// before the socket has made the binding its own — and <see cref="TimeSpan.MaxValue"/> once the watch is no longer
    /// live: sealed, cancelled, killed, behind.
    /// </summary>
    public TimeSpan SinceLastPing => IsLive ? socket.SinceLastPing : TimeSpan.MaxValue;

    public bool Tell(RoomBinding to, WireFrame frame) => Take(to, frame, quiet: TimeSpan.Zero, last: false);

    public bool TellSnapshot(RoomBinding to, WireFrame snapshot, TimeSpan quiet) => Take(to, snapshot, quiet, last: false);

    public void Seal(RoomBinding to, WireFrame last) => Take(to, last, quiet: TimeSpan.Zero, last: true);

    public void Cancel() => Kill();

    /// <summary>
    /// The watch is dead from now, and what waited in it is dropped: the table's <see cref="Cancel"/>, and the socket's
    /// own end of a binding. Any thread; as often as it is called.
    /// </summary>
    public void Kill()
    {
        lock (_gate)
        {
            Volatile.Write(ref _state, Dead);
            _waiting.Clear();
        }
    }

    /// <summary>
    /// The work loop's turn: the frames whose time has come, in the order they were told; none of a dead watch. Frames
    /// that still wait out a quiet stay, and one wake brings their turn. A sealed watch that gave its last frame is dead.
    /// </summary>
    public IReadOnlyList<ToldFrame> TakeDue()
    {
        // Before anything is taken: what is told from now on asks for another turn.
        Volatile.Write(ref _turnQueued, 0);
        List<ToldFrame>? due = null;
        TimeSpan? held = null;
        lock (_gate)
        {
            var now = time.GetTimestamp();
            while (_waiting.TryPeek(out var next) && next.DueAt <= now)
            {
                (due ??= []).Add(_waiting.Dequeue());
            }

            if (_waiting.TryPeek(out var first))
            {
                held = time.GetElapsedTime(now, first.DueAt);
            }
            else if (_state == Sealed)
            {
                Volatile.Write(ref _state, Dead);
            }
        }

        if (held is { } quiet && Interlocked.Exchange(ref _wakeArmed, 1) == 0)
        {
            _ = WakeAfterAsync(quiet + WakeMargin);
        }

        return due is null ? [] : due;
    }

    private bool Take(RoomBinding to, WireFrame frame, TimeSpan quiet, bool last)
    {
        if (to is null || frame is null)
        {
            return false;
        }

        var waits = false;
        lock (_gate)
        {
            if (_state != Live)
            {
                return false;
            }

            if (_waiting.Count < Capacity || last)
            {
                // Behind the quiet of the snapshot before it; a snapshot starts the quiet of what follows IT.
                _waiting.Enqueue(new ToldFrame(to, frame, _quietUntil));
                if (quiet > TimeSpan.Zero)
                {
                    var stamps = (long)((quiet < MostQuiet ? quiet : MostQuiet).TotalSeconds * time.TimestampFrequency);
                    _quietUntil = Math.Max(_quietUntil, time.GetTimestamp() + stamps);
                }

                if (last)
                {
                    Volatile.Write(ref _state, Sealed);
                }

                waits = true;
            }
        }

        if (waits && AskForTurn())
        {
            return true;
        }

        // Behind: 64 frames wait already, or the work queue refused the turn. No frame is skipped for a seat that stays
        // bound — the seat's socket goes, and its page comes back to a fresh snapshot.
        Kill();
        socket.CloseBehind();
        return false;
    }

    private bool AskForTurn()
    {
        if (Interlocked.Exchange(ref _turnQueued, 1) == 1 || socket.TryQueueTurn(this))
        {
            return true;
        }

        Volatile.Write(ref _turnQueued, 0);
        return false;
    }

    /// <summary>The quiet of the frames that wait is over: their turn is asked for. Ends with the socket's session.</summary>
    private async Task WakeAfterAsync(TimeSpan quiet)
    {
        try
        {
            await Task.Delay(quiet, time, socket.Stopping);
        }
        catch (OperationCanceledException)
        {
            // The socket's session ended first.
            return;
        }

        Volatile.Write(ref _wakeArmed, 0);
        if (!IsDead && !AskForTurn())
        {
            Kill();
            socket.CloseBehind();
        }
    }
}
