using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A read by key that many sockets ask for at the same instant, made as few statements — the bet writer's shape
/// (docs/THIET-KE-P5.md §4.5), for reads. An ask that finds a read free is read at once, alone; while every read is in
/// flight, the asks that arrive wait together and go in ONE statement of the next read. No window and no timer: idle, an
/// ask costs one read; busy, a read carries up to <c>keysPerRead</c> keys. Each read takes one permit of the database
/// door and its budget (<see cref="DatabaseWork.BoundedAsync"/>), whatever it carries.
/// </summary>
/// <remarks>
/// <para><b>An answer is never older than its ask.</b> A statement is built from the asks its lane holds when it is
/// SENT, and answers those and no other: one that arrives while it is in flight waits for the next. So every ask is
/// answered from a statement sent after it was made — a player who just bet, or was just paid, is never shown what the
/// database held before that. Nothing a statement brought back is kept for a later ask.</para>
/// <para><b>A read that fails fails its own asks,</b> each with the read's failure, and is told once — by the read, not
/// by each ask: a line for every ask buried the real errors during an outage (review round 5). The asks behind it go in
/// the next read. A failure that one key of several causes (<see cref="IsOneKeysOwn"/>) is no reason to fail the asks
/// that shared its statement: its keys are read again by halves, down to the key that is broken.</para>
/// <para><b>An ask waits <see cref="DatabaseWork.DatabaseBudget"/> at most,</b> in the queue and in its reads together,
/// then fails as a query that timed out does — as it did when it was a query of its own. An ask given up — its budget,
/// or its socket's end — leaves its read to the others, and costs none when no read has taken it yet.</para>
/// <para><b>A statement holds its lane a read's budget, and that is far less than an ask's</b>
/// (<see cref="CoalescedRead.Budget"/>). A budget cancels a command; it does not make the driver return — on a
/// connection dead without a reset a statement ends at its own command timeout plus the pool's connect timeout
/// (<see cref="Platform.Infrastructure.Persistence.BoundedStatements"/>: 8 s for a read of balances) — and the lanes are
/// few. With one budget for both, a lane handed back found no ask of that herd alive: four dead connections were every
/// ask's failure, where a read an ask lost one ask a dead connection (review B2-1). So when a statement has not come
/// back within a read's budget its lane LEAVES IT BEHIND and goes on: the asks it carried that have no answer yet go
/// in the lane's next statement, with what waits by then. A dead connection costs a lane a read's budget, and its asks
/// nothing but that time.</para>
/// <para><b>A command left behind may still answer its own asks, and no other.</b> When it comes back with what it
/// read, those of ITS asks that have no answer yet take it; the first statement back answers an ask, once, whichever
/// it is. Both were sent after the ask was made — it was in the batch each was built from — so neither answer is older
/// than its ask; an ask made since is in the later statement alone, and the earlier one never reaches it. Dropping the
/// earlier result instead would turn a database that answers in two seconds into one that answers nobody: every
/// statement left at one second, its successor at two, until the asks' own budgets end. A command that comes back with
/// a failure fails nobody: its asks are another statement's by then. The database being away is told already, by the
/// line of the reads left behind; any other failure is told by a line of its own, once in ten seconds — a read that is
/// broken must not hide behind being slow.</para>
/// <para><b>The reader's share of the database door is bounded: three permits a lane at the very worst.</b> A command
/// left behind keeps its permit until the driver returns — every command has its own, so the door's bound holds. A
/// reader may have <see cref="CoalescedRead.LeftBehindALane"/> of them out for each of its lanes: enough for every
/// lane to meet a dead connection twice in a row and still serve its asks inside their budget. Past that a lane WAITS
/// — for its statement, however long the driver takes, as every lane did before any was left, or for one of the
/// commands that are out to come back and make room to leave it: its asks end by their own budgets meanwhile, and the
/// asks in the queue wait for a lane that is free. The door's arithmetic, for every reader of the host together, is
/// written once: <see cref="DatabaseGate"/>.</para>
/// <para><b>What a read's budget costs a database that is slow and alive.</b> One that answers every statement later
/// than a read's budget is asked each batch up to three times — the lane's statement and the two it may leave — on
/// three permits a lane and no more; its asks take the first answer back. That is the price of telling a dead connection
/// from a slow one by time alone, and it is counted: <see cref="ReadLeftBehind"/>, and <see cref="ReadReturned"/> for how
/// long a read takes on the host as it runs.</para>
/// <para><b>The queue needs no capacity of its own.</b> At most one ask of a socket waits (its work loop makes them one
/// at a time), an ask lives a budget, and a lane drops every ask given up that it passes: the queue holds no more than
/// the host's sockets asked within a budget plus the longest time no lane passes. That is a read's budget while a lane
/// may still leave its statement behind; with as many left as the reader may leave and every lane waiting, as long as
/// the driver takes to return — 8 s for the reads bounded as the balances' are: three asks a socket at the most.</para>
/// <para>It keeps reading while the host drains — the sockets still open ask until they close — and stops when the host
/// is disposed; the asks still waiting then end as cancelled. Its loops run until then. One that ends before — a fault
/// no path of it expected — fails the reader at once, and with it the host (<see cref="BackgroundLoops"/>, as P4's
/// loops): never a host whose asks wait in a queue nobody reads, with nothing said.</para>
/// </remarks>
/// <typeparam name="TKey">What a value is asked by: a player. Compared by its default equality.</typeparam>
/// <typeparam name="TValue">What the database holds for a key.</typeparam>
internal abstract class CoalescingReader<TKey, TValue> : BackgroundService, IAsyncDisposable
    where TKey : notnull
{
    /// <summary>
    /// One line at most in this long for the asks that went unanswered with no failed read to tell it, and one for the
    /// reads left behind, each with its number since the last — the window of the admission's lines
    /// (<see cref="AdmissionLog.Window"/>): every one of them is counted in the reader's numbers, and a line for each
    /// buried the real errors.
    /// </summary>
    private static readonly TimeSpan LineEvery = TimeSpan.FromSeconds(10);

    private readonly string _what;
    private readonly int _keysPerRead;
    private readonly int _readsInFlight;
    private readonly int _leftBehindAtMost;
    private readonly DatabaseWork _database;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // No capacity: see the remarks. Read by every loop, written by every socket's work loop — and a lane that waits for
    // an ask takes it on the thread that makes it (synchronous continuations): its statement is on its way before the
    // asker goes on. Woken through the thread pool, an idle lane started behind whatever the pool had queued — at a herd,
    // the herd's own work: measured, the wait inside the reader at p99 went from 32-39 ms to 8 ms without that hop
    // (BalanceReadBenchmarkTests, the regime of a herd).
    private readonly Channel<Ask> _asks = Channel.CreateUnbounded<Ask>(new UnboundedChannelOptions { AllowSynchronousContinuations = true });
    private readonly CancellationTokenSource _stop = new();

    // The stop's token, kept: the source is disposed with the reader, and an ask may still come after.
    private readonly CancellationToken _stopping;
    private readonly ExceptionDispatchInfo _stopped;

    // The commands left behind at a read's budget that are not done with: each holds its permit until the driver
    // returns, and is here until what it brought back is told. As many as the reader may leave.
    private readonly Lock _leavingBehind = new();
    private readonly List<Task> _leftBehind = [];

    // Completed, and replaced, each time one of them is done with: what a lane out of room waits for beside its statement.
    private TaskCompletionSource _room = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Ends, with its fault, if telling what a command left behind brought back throws: a loop of the reader like its lanes.
    private readonly TaskCompletionSource _tellingFaulted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The asks that went unanswered with no failed read to say so, since the last line that told of them.
    private readonly LogThrottle _unansweredLine;
    private long _unanswered;

    // The reads left behind, and their keys, since the last line that told of them.
    private readonly LogThrottle _leftBehindLine;
    private long _readsLeft;
    private long _keysLeft;

    // The commands left behind that came back with a failure other than the database being away, since the last line.
    private readonly LogThrottle _leftFailedLine;
    private long _leftFailed;
    private int _started;
    private int _disposed;
    private Task[]? _loops;
    private Task? _supervised;

    /// <param name="what">What is read, as a line of the log names it: "Balances".</param>
    /// <param name="keysPerRead">Keys in one statement at most: what one read costs, and what one failed read fails.</param>
    /// <param name="readsInFlight">
    /// The reader's lanes: statements it sends at once at most, not counting those it left behind
    /// (<see cref="CoalescedRead.PermitsAtWorst"/> for what it may hold of the database door).
    /// </param>
    protected CoalescingReader(string what, int keysPerRead, int readsInFlight, DatabaseWork database, TimeProvider time, ILogger logger)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keysPerRead, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(readsInFlight, 1);

        _what = what;
        _keysPerRead = keysPerRead;
        _readsInFlight = readsInFlight;
        _leftBehindAtMost = CoalescedRead.LeftBehindALane * readsInFlight;
        _database = database;
        _time = time;
        _logger = logger;
        _unansweredLine = new LogThrottle(time, LineEvery);
        _leftBehindLine = new LogThrottle(time, LineEvery);
        _leftFailedLine = new LogThrottle(time, LineEvery);
        _stopping = _stop.Token;
        _stopped = ExceptionDispatchInfo.Capture(new OperationCanceledException($"{what}: the reader stopped with its host.", _stopping));
    }

    /// <summary>
    /// The value the database holds for <paramref name="key"/>, read after this call began. Throws what its read threw, or
    /// <see cref="OperationCanceledException"/> past <see cref="DatabaseWork.DatabaseBudget"/> — the caller's token not
    /// cancelled then: the failure <see cref="DatabaseWork.IsTransient"/> knows as a database that did not answer in time.
    /// </summary>
    public async Task<TValue> AskAsync(TKey key, CancellationToken cancellationToken)
    {
        var ask = new Ask(key, _time.GetTimestamp());
        if (!_asks.Writer.TryWrite(ask))
        {
            // Stopped with the host: nothing reads any more.
            _stopped.Throw();
        }

        Answer answer;
        // Its budget ends the ask as an answer does, on the same object: whichever comes first is what the ask gets, and
        // what is counted — once, however many statements carried it. Given up, the read that would take it, or holds
        // it, goes on for the others.
        using (_time.CreateTimer(GiveUp, ask, DatabaseWork.DatabaseBudget, Timeout.InfiniteTimeSpan))
        {
            try
            {
                answer = await ask.Answered.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Its socket ended: given up as well.
                ask.Answered.TrySetCanceled(CancellationToken.None);
                throw;
            }
        }

        if (answer.Late)
        {
            Asked(AskOutcome.Late, _time.GetElapsedTime(ask.AskedAt));
            throw new OperationCanceledException($"{_what}: no answer within the database budget.");
        }

        answer.Failure?.Throw();
        return answer.Value;
    }

    /// <summary>
    /// The commands left behind at a read's budget that are not done with: the permits of the door this reader holds
    /// beyond its lanes' own.
    /// </summary>
    internal int LeftBehind
    {
        get
        {
            lock (_leavingBehind)
            {
                return _leftBehind.Count;
            }
        }
    }

    /// <summary>Reading and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        Start();
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the reader serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Once: the container disposes the reader under both its registrations (the service and the hosted service), so a
    /// second call does nothing. Never throws: thrown from here, a fault stopped the container disposing the services
    /// after this one.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Exception? cancelling = null;
        try
        {
            // The stop first, then the queue: a loop takes a closed queue for the end only once the stop is set (as the
            // bet writer's).
            await _stop.CancelAsync();
        }
        catch (Exception ex)
        {
            // A cancellation callback of another's code — the database driver's, a query's — threw as the stop reached it.
            // The stop is set all the same: the disposal goes on, and the fault is told once everything else is done.
            cancelling = ex;
        }

        _asks.Writer.TryComplete();
        if (_loops is { } loops)
        {
            // Only their end is waited for: a fault a loop ended with is its supervision's to tell the host (ExecuteAsync).
            await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        // The commands left behind are waited for as a lane's own read is — until each is back and done with: each holds
        // a permit of a door disposed after the reader.
        Task[] behind;
        lock (_leavingBehind)
        {
            behind = [.. _leftBehind];
        }

        await Task.WhenAll(behind).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        while (_asks.Reader.TryRead(out var left))
        {
            left.Answered.TrySetResult(new Answer(default!, _stopped));
        }

        _stop.Dispose();
        Dispose();
        if (cancelling is not null)
        {
            try
            {
                CoalescingReaderLog.StopFaulted(_logger, cancelling, _what);
            }
            catch (Exception)
            {
                // The line threw as well. Nothing is left to tell it to, and thrown on from here it stopped the container
                // disposing the services after this one — the very thing the line was about.
            }
        }
    }

    /// <summary>
    /// The loops, started once: by the host (<see cref="StartAsync"/>), or by whoever built a reader without one
    /// (<see cref="SocketServices.Standalone"/>).
    /// </summary>
    internal void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        var stop = _stopping;
        _loops = [.. Enumerable.Range(0, _readsInFlight).Select(_ => ReadLoopAsync(stop)), TellingFaultAsync(stop)];
        _supervised = BackgroundLoops.SuperviseAsync($"the reader of {_what}", stop, _loops);
    }

    /// <summary>What the host awaits, and stops on when it fails: the loops, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>
    /// ONE statement for <paramref name="keys"/> — distinct, at most <c>keysPerRead</c> — with what it found by key. A key
    /// it leaves out fails its asks (<see cref="Unanswered"/>): a read whose "nothing there" is an answer says so in
    /// <typeparamref name="TValue"/>. Never through the database door: the reader took its permit, and its budget runs.
    /// </summary>
    protected abstract Task<IReadOnlyDictionary<TKey, TValue>> ReadAsync(IReadOnlyList<TKey> keys, CancellationToken cancellationToken);

    /// <summary>
    /// True for the failure of a statement that ONE of its keys causes — what the database holds for that key is broken —
    /// and that the others would not meet alone: its keys are then read again by halves.
    /// </summary>
    protected virtual bool IsOneKeysOwn(Exception failure) => false;

    /// <summary>The failure of an ask whose key its read left out.</summary>
    protected virtual Exception Unanswered(TKey key) => new InvalidOperationException($"{_what}: the read answered nothing for {key}.");

    /// <summary>A read begins, of this many keys: the reader's numbers.</summary>
    protected virtual void Reading(int keys)
    {
    }

    /// <summary>
    /// A read's command came back — to its lane, or left behind — this long after the read began, its wait at the
    /// database door included: the reader's numbers, and what <see cref="CoalescedRead.Budget"/> is held against.
    /// </summary>
    protected virtual void ReadReturned(TimeSpan took)
    {
    }

    /// <summary>A read was left behind at its budget: the reader's numbers.</summary>
    protected virtual void ReadLeftBehind()
    {
    }

    /// <summary>An ask ended as an <see cref="AskOutcome"/>, this long after it was made: the reader's numbers.</summary>
    protected virtual void Asked(string outcome, TimeSpan waited)
    {
    }

    private async Task ReadLoopAsync(CancellationToken stop)
    {
        // The asks this lane holds: those of the statement it waits for — or, between two statements, those a statement
        // left behind carried and that have no answer yet.
        var batch = new List<Ask>();
        try
        {
            while (true)
            {
                var unanswered = 0;
                if (batch.Count == 0)
                {
                    Take(batch, await _asks.Reader.ReadAsync(stop), ref unanswered);
                }

                // What waits NOW, and nothing that comes once the statement is on its way: an answer older than its ask
                // would show a player the balance it had before its bet.
                while (batch.Count < _keysPerRead && _asks.Reader.TryRead(out var next))
                {
                    Take(batch, next, ref unanswered);
                }

                if (unanswered > 0)
                {
                    WentUnanswered(unanswered);
                }

                if (batch.Count > 0)
                {
                    batch = await ReadAsync(batch, stop);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException && stop.IsCancellationRequested)
        {
            // Disposed: the asks this loop held end as those still waiting do.
            foreach (var ask in batch)
            {
                ask.Answered.TrySetResult(new Answer(default!, _stopped));
            }
        }
        catch (Exception ex)
        {
            // A fault no path of the loop expected ends it — and, supervised, the host. The asks it still held are told that
            // fault first: left as they were, each waited out its budget for a loop that was gone.
            var fault = ExceptionDispatchInfo.Capture(ex);
            foreach (var ask in batch)
            {
                Fail(ask, fault);
            }

            throw;
        }
    }

    /// <summary>
    /// The reader's last loop: it ends — and, supervised, the host with it — with the fault of telling what a command left
    /// behind brought back, as a lane ends with the fault of telling its own; with the reader otherwise.
    /// </summary>
    private async Task TellingFaultAsync(CancellationToken stop)
    {
        try
        {
            await _tellingFaulted.Task.WaitAsync(stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Disposed.
        }
    }

    /// <summary>
    /// An ask that has its end already is dropped here: it costs no read, and holds no place in one. One that waited out
    /// its budget is counted into <paramref name="unanswered"/>, once: no read failed for it, and nothing else tells it.
    /// </summary>
    private static void Take(List<Ask> batch, Ask ask, ref int unanswered)
    {
        if (!ask.Answered.Task.IsCompleted)
        {
            batch.Add(ask);
        }
        else if (ask.EndedLateUntold())
        {
            unanswered++;
        }
    }

    /// <summary>
    /// Asks went unanswered with no failed read to say so — each waited out its budget in the queue, or inside a read
    /// that came back after it: a host whose lanes work, too slowly for the asks behind them, said nothing at all
    /// (review B-4, B2-4). Each is counted (<see cref="Asked"/>, late); here they are told, one line at most every
    /// <see cref="LineEvery"/>.
    /// </summary>
    private void WentUnanswered(int asks)
    {
        Interlocked.Add(ref _unanswered, asks);
        if (_unansweredLine.TryWrite(out _))
        {
            CoalescingReaderLog.WentUnanswered(_logger, _what, Interlocked.Exchange(ref _unanswered, 0));
        }
    }

    /// <summary>
    /// One statement for the asks of <paramref name="batch"/>, told what it brought back. Returns the asks its lane goes
    /// on with: none — or, when the statement was left behind at its budget, those it carried that have no answer yet.
    /// </summary>
    /// <param name="again">True for a half of a statement that one of its keys failed.</param>
    private async Task<List<Ask>> ReadAsync(List<Ask> batch, CancellationToken stop, bool again = false)
    {
        var keys = batch.Select(ask => ask.Key).Distinct().ToArray();
        Reading(keys.Length);
        IReadOnlyDictionary<TKey, TValue>? read = null;
        Exception? failed = null;
        var started = _time.GetTimestamp();
        // Armed before the command starts: the lane is free of this statement at a read's budget, back or not.
        using var budget = new CancellationTokenSource(CoalescedRead.Budget, _time);
        try
        {
            var reading = _database.BoundedAsync(token => ReadAsync(keys, token), stop);
            if (!await BackWithinAsync(reading, budget.Token) && await LeftBehindAsync(reading, batch, keys.Length, started))
            {
                // Its asks that have no answer yet go in this lane's next statement: sent later than this one, so no
                // older than any of them. The list itself stays the command's — what it may still answer.
                return StillAsking(batch);
            }

            // Back in time — or waited for, however long, with no room to leave it.
            read = await reading;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            failed = ex;
        }

        ReadReturned(_time.GetElapsedTime(started));
        if (failed is not null)
        {
            if (keys.Length > 1 && IsOneKeysOwn(failed))
            {
                return await ReadByHalvesAsync(batch, keys, failed, again, stop);
            }

            // The asks first, then the line: a line that threw left them waiting out their budget for a read already over.
            var failure = ExceptionDispatchInfo.Capture(failed);
            foreach (var ask in batch)
            {
                Fail(ask, failure);
            }

            if (DatabaseWork.IsTransient(failed))
            {
                CoalescingReaderLog.Unavailable(_logger, _what, keys.Length, DatabaseWork.Describe(failed));
            }
            else
            {
                CoalescingReaderLog.Failed(_logger, failed, _what, keys.Length);
            }
        }
        else
        {
            Tell(batch, read!);
        }

        batch.Clear();
        return batch;
    }

    /// <summary>True once <paramref name="reading"/> is over, whatever it ended with; false when the budget ended first.</summary>
    private static async Task<bool> BackWithinAsync(Task reading, CancellationToken budget)
    {
        // Not under the stop: stopped, a read is cancelled by its own token, and is waited for as any other.
        await reading.WaitAsync(budget).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return reading.IsCompleted;
    }

    /// <summary>
    /// Leaves a statement that did not come back within a read's budget: the command keeps its permit of the door until
    /// the driver returns, and <paramref name="asks"/> — the asks it was built from — for what it may still answer. True
    /// once it is left. With as many commands out already as the reader may leave, the lane WAITS here — for room to leave
    /// this one, or for the statement itself: false then, and nothing is left.
    /// </summary>
    private async Task<bool> LeftBehindAsync(Task<IReadOnlyDictionary<TKey, TValue>> reading, List<Ask> asks, int keys, long started)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            Task room;
            lock (_leavingBehind)
            {
                if (_leftBehind.Count < _leftBehindAtMost)
                {
                    // Before its return is awaited: a command that is back already is done with — and taken out — at once.
                    _leftBehind.Add(done.Task);
                    break;
                }

                room = _room.Task;
            }

            await Task.WhenAny(reading, room);
            if (reading.IsCompleted)
            {
                return false;
            }
        }

        _ = BackAsync(reading, asks, started, done);
        ReadLeftBehind();
        Interlocked.Increment(ref _readsLeft);
        Interlocked.Add(ref _keysLeft, keys);
        if (_leftBehindLine.TryWrite(out _))
        {
            CoalescingReaderLog.LeftBehind(
                _logger, _what, Interlocked.Exchange(ref _readsLeft, 0), Interlocked.Exchange(ref _keysLeft, 0), (long)CoalescedRead.Budget.TotalMilliseconds);
        }

        return true;
    }

    /// <summary>
    /// A command left behind came back. With what it read: those of ITS asks that have no answer yet take it — it was
    /// sent after each of them was made. With a failure: no ask hears of it — its asks are a later statement's, which
    /// tells them what it finds — and when it is the database being away (the driver gave the command up, its budget
    /// cancelled it) the line of the reads left behind has said all there is. Any OTHER failure is told
    /// (<see cref="CoalescingReaderLog.LeftBehindFailed"/>): a read that is broken must not hide behind being slow. Then
    /// its place is free. Never throws: what telling throws ends the reader as a lane's fault does.
    /// </summary>
    private async Task BackAsync(Task<IReadOnlyDictionary<TKey, TValue>> reading, List<Ask> asks, long started, TaskCompletionSource done)
    {
        try
        {
            await ((Task)reading).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            ReadReturned(_time.GetElapsedTime(started));
            if (reading.IsCompletedSuccessfully)
            {
                Tell(asks, await reading);
            }
            else if (reading.Exception?.GetBaseException() is { } failed && !DatabaseWork.IsTransient(failed))
            {
                Interlocked.Increment(ref _leftFailed);
                if (_leftFailedLine.TryWrite(out _))
                {
                    CoalescingReaderLog.LeftBehindFailed(_logger, failed, _what, Interlocked.Exchange(ref _leftFailed, 0));
                }
            }
        }
        catch (Exception ex)
        {
            _tellingFaulted.TrySetException(ex);
        }
        finally
        {
            TaskCompletionSource room;
            lock (_leavingBehind)
            {
                _leftBehind.Remove(done.Task);
                room = _room;
                _room = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            // Room for one: a lane that waits out of room leaves its statement now.
            room.TrySetResult();
            done.TrySetResult();
        }
    }

    /// <summary>
    /// The asks of a statement left behind that its lane reads again: those with no end yet. One that ended meanwhile is
    /// not read again — and, late, is told (<see cref="WentUnanswered"/>).
    /// </summary>
    private List<Ask> StillAsking(List<Ask> left)
    {
        var asking = new List<Ask>(left.Count);
        var unanswered = 0;
        foreach (var ask in left)
        {
            Take(asking, ask, ref unanswered);
        }

        if (unanswered > 0)
        {
            WentUnanswered(unanswered);
        }

        return asking;
    }

    /// <summary>
    /// What a statement brought back, told to the asks it was built from: each takes its answer unless it has its end
    /// already — an answer from another statement that carried it, its budget, its socket's end. One whose budget ended
    /// first is told (<see cref="WentUnanswered"/>): its read came back, so no failure says it.
    /// </summary>
    private void Tell(List<Ask> asks, IReadOnlyDictionary<TKey, TValue> read)
    {
        var leftOut = 0;
        var unanswered = 0;
        foreach (var ask in asks)
        {
            if (read.TryGetValue(ask.Key, out var value))
            {
                if (ask.Answered.TrySetResult(new Answer(value, null)))
                {
                    Asked(AskOutcome.Answered, _time.GetElapsedTime(ask.AskedAt));
                }
                else if (ask.EndedLateUntold())
                {
                    unanswered++;
                }
            }
            else
            {
                Fail(ask, ExceptionDispatchInfo.Capture(Unanswered(ask.Key)));
                leftOut++;
            }
        }

        if (unanswered > 0)
        {
            WentUnanswered(unanswered);
        }

        if (leftOut > 0)
        {
            CoalescingReaderLog.LeftOut(_logger, _what, leftOut, asks.Count);
        }
    }

    /// <summary>
    /// The statement these asks shared failed for what ONE of its keys holds: its keys are read again in two halves, and
    /// a half that fails in two again, down to the key that is broken — which fails its own asks and no other, as it did
    /// when every ask was a read of its own. Two statements a level: some twenty for one broken key in a thousand, where
    /// a read a key was a thousand of them through the door, on one lane (review B-5). Returns the asks of the halves
    /// left behind at their budget that have no answer yet: the lane's next statement carries them.
    /// </summary>
    private async Task<List<Ask>> ReadByHalvesAsync(List<Ask> batch, TKey[] keys, Exception shared, bool again, CancellationToken stop)
    {
        if (!again)
        {
            // Told once, by the statement that failed first: a half that fails again is the same story.
            CoalescingReaderLog.ReadingByHalves(_logger, _what, keys.Length, DatabaseWork.Describe(shared));
        }

        var asking = new List<Ask>();
        var first = new HashSet<TKey>(keys.Take(keys.Length / 2));
        foreach (var inFirst in new[] { true, false })
        {
            var half = new List<Ask>();
            var meanwhile = 0;
            foreach (var ask in batch)
            {
                if (first.Contains(ask.Key) == inFirst)
                {
                    // An ask given up meanwhile is not read again — nor told by a line of its own: the statement it was
                    // in failed, and said so.
                    Take(half, ask, ref meanwhile);
                }
            }

            if (half.Count > 0)
            {
                asking.AddRange(await ReadAsync(half, stop, again: true));
            }
        }

        return asking;
    }

    private void Fail(Ask ask, ExceptionDispatchInfo failure)
    {
        if (ask.Answered.TrySetResult(new Answer(default!, failure)))
        {
            Asked(AskOutcome.Failed, _time.GetElapsedTime(ask.AskedAt));
        }
    }

    /// <summary>
    /// An ask's budget ran out, on a timer's thread: it ends the ask, unless an answer already has, and does nothing else —
    /// a callback that throws on that thread ends the process (docs/THIET-KE-P4.md §4.5.4).
    /// </summary>
    private static readonly TimerCallback GiveUp = static state => ((Ask)state!).Answered.TrySetResult(new Answer(default!, null, Late: true));

    /// <summary>An ask's answer: the value, the failure of its read, or — <paramref name="Late"/> — neither within its budget.</summary>
    private readonly record struct Answer(TValue Value, ExceptionDispatchInfo? Failure, bool Late = false);

    /// <summary>
    /// One ask waiting. Its answer is always a result, never a fault — a fault nobody awaited any more (its asker gone)
    /// went unobserved; cancelled, by its asker alone, once its socket ended.
    /// </summary>
    /// <param name="askedAt">When it was made (a timestamp of the reader's clock).</param>
    private sealed class Ask(TKey key, long askedAt)
    {
        private int _toldLate;

        public TKey Key { get; } = key;

        public long AskedAt { get; } = askedAt;

        public TaskCompletionSource<Answer> Answered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// True the first time it is asked of an ask that ended by its budget: several statements may carry an ask, and each
        /// of them — or a lane that passes it — may find it so; the line counts it once.
        /// </summary>
        public bool EndedLateUntold()
        {
            var answered = Answered.Task;
            return answered.IsCompletedSuccessfully && answered.Result.Late && Interlocked.Exchange(ref _toldLate, 1) == 0;
        }
    }
}

/// <summary>
/// What every <see cref="CoalescingReader{TKey, TValue}"/> holds ONE statement to. An ask has
/// <see cref="DatabaseWork.DatabaseBudget"/>; a statement has much less, so that a lane which draws a connection that
/// never answers is free while the asks it carried are still alive (review B2-1).
/// </summary>
internal static class CoalescedRead
{
    /// <summary>
    /// What a lane gives one statement before it leaves it behind and sends the next: one second. From what a read was
    /// measured to take (docs/THIET-KE-P4.md §4.3; BalanceReadBenchmarkTests prints it; the host counts it from now
    /// on, realtime.balance.read.duration):
    /// <list type="bullet">
    /// <item>one statement of 1,000 players, alone: 3.7 to 15 ms at the median, the machine at 30 to 100 % CPU;</item>
    /// <item>114,000 reads of the reader in herds of 10,000 and 25,000 asks — the pool asleep, and the pool kept full of
    ///   other work — on a workstation at up to 100 % CPU: p99 3 to 23 ms, p99.9 20 to 109 ms, the longest 177 ms, none
    ///   over 250 ms: a second is five times the longest read seen, some fifty times a read at p99;</item>
    /// <item>on staging at 10,000 players (V16 runs 3 and 4) the longest any ASK waited inside the reader — for a lane and
    ///   in its read together, so longer than its read — was 0.76 s and 0.94 s among 980,000 asks a run, in seconds when
    ///   the whole host stalled as long (a pong took 0.74 s; a collection paused it 0.7 s): no read was seen to take a
    ///   second there either, with little to spare in such a second.</item>
    /// </list>
    /// A read slower than this and alive — a stall like those — costs one statement more, not its asks: left behind, it
    /// still answers them when it comes back. And five such budgets are an ask's: a lane may meet a dead connection four
    /// times in a row before the asks it carries end.
    /// </summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Commands a reader may have left behind at once, for each of its lanes: every lane may meet a dead connection
    /// twice in a row and still be free for its asks — two read budgets into the five of an ask's. Each command out holds
    /// a permit of the door until the driver returns (8 s for a statement bounded as the balances' are), so this number
    /// is permits taken from the door's other users: <see cref="PermitsAtWorst"/>.
    /// </summary>
    public const int LeftBehindALane = 2;

    /// <summary>
    /// The permits of the database door a reader of <paramref name="lanes"/> lanes holds at the very worst: as many
    /// commands left behind as it may leave, and every lane waiting for one more (<see cref="DatabaseGate"/> has the
    /// sum for the host).
    /// </summary>
    public static int PermitsAtWorst(int lanes) => lanes * (1 + LeftBehindALane);
}

/// <summary>How an ask of a <see cref="CoalescingReader{TKey, TValue}"/> ended: the outcome tag of its numbers.</summary>
internal static class AskOutcome
{
    /// <summary>Answered with what its read found.</summary>
    public const string Answered = "answered";

    /// <summary>Its read failed, or left its key out.</summary>
    public const string Failed = "failed";

    /// <summary>No answer within <see cref="DatabaseWork.DatabaseBudget"/>, in the queue and in its reads together: given up.</summary>
    public const string Late = "late";
}

/// <summary>The lines of every <see cref="CoalescingReader{TKey, TValue}"/>, under the category of the reader that writes them.</summary>
internal static partial class CoalescingReaderLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "{What} of {Keys} key(s) not read: the database is unavailable ({Failure}); their asks go unanswered")]
    public static partial void Unavailable(ILogger logger, string what, int keys, string failure);

    [LoggerMessage(Level = LogLevel.Error, Message = "{What} of {Keys} key(s) not read, for a reason other than the database being unavailable; their asks go unanswered")]
    public static partial void Failed(ILogger logger, Exception exception, string what, int keys);

    [LoggerMessage(Level = LogLevel.Error, Message = "{What}: the read answered nothing for the key of {LeftOut} of its {Asks} ask(s); those go unanswered")]
    public static partial void LeftOut(ILogger logger, string what, int leftOut, int asks);

    [LoggerMessage(Level = LogLevel.Error, Message = "{What} of {Keys} key(s) not read in one statement: what the database holds for one of them is broken ({Failure}); they are read again by halves")]
    public static partial void ReadingByHalves(ILogger logger, string what, int keys, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{What}: {Asks} ask(s) went unanswered since the last line like this one: each waited out the database budget before a read answered it")]
    public static partial void WentUnanswered(ILogger logger, string what, long asks);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{What}: {Reads} read(s) of {Keys} key(s) did not come back within {Budget} ms since the last line like this one: each is left behind with its place at the database door, and its asks go in the next read")]
    public static partial void LeftBehind(ILogger logger, string what, long reads, long keys, long budget);

    [LoggerMessage(Level = LogLevel.Error, Message = "{What}: {Reads} read(s) left behind at a read's budget came back failed, for a reason other than the database being unavailable, since the last line like this one: nobody waited for them — their asks went in the next read")]
    public static partial void LeftBehindFailed(ILogger logger, Exception exception, string what, long reads);

    [LoggerMessage(Level = LogLevel.Error, Message = "{What}: a cancellation callback threw as the reader stopped; the reader stopped all the same")]
    public static partial void StopFaulted(ILogger logger, Exception exception, string what);
}
