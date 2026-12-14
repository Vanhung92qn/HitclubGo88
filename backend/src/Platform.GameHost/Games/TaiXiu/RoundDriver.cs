using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>How long a lease lasts, and how often it is renewed or sought (docs/THIET-KE-P5.md §4.8).</summary>
/// <param name="SelfFence">
/// A holder whose last renewal is this old takes no STEP until a renewal succeeds again — well before the lease can
/// lapse. It stops stepping; it does not give the lease up: the lease is still its own in the database for the rest of
/// its lifetime, and after it for as long as no other host takes it, and the driver that was there when a round had to
/// close is the one that closes it, however late. The lease is dropped only when the database says another holder has it.
/// </param>
internal sealed record LeaseTiming(TimeSpan Lifetime, TimeSpan Renew, TimeSpan Acquire, TimeSpan SelfFence)
{
    public static readonly LeaseTiming Production = new(
        Lifetime: TimeSpan.FromSeconds(10), Renew: TimeSpan.FromSeconds(2), Acquire: TimeSpan.FromSeconds(1), SelfFence: TimeSpan.FromSeconds(6));

    /// <summary>
    /// What ONE renewal is given: a renewal period. Past it the attempt's token is cancelled — which ends the attempt
    /// when the SERVER is there to end it, and only then (measured with Npgsql 10.0.3 and the hosts' connection
    /// settings, 2026-10-10; review P5.6 round 2, D2-7):
    /// <list type="bullet">
    /// <item>A renewal that waits on a server that is alive — for a lock, behind a slow disk — is back at the budget:
    ///   2.03 s for a budget of 2 s (the server cancels the statement, 57014). The keeper is then on its own clock: an
    ///   attempt every Renew + RenewBudget = 2 × Renew at the latest (4 s in production), two or more inside any
    ///   Lifetime (10 s), and its self-fence (6 s) noticed at most 4 s late.</item>
    /// <item>A renewal on a connection that DIED WITHOUT A RESET — everything sent is swallowed, nothing is closed — is
    ///   not ended by its token at all. Npgsql performs no cancellation while what it sent ahead of the command is
    ///   unanswered (a pooled connection's reset goes out with its next command). What ends it is the statement's OWN
    ///   command timeout — this budget, two seconds (TaiXiuRoundStore.QuickStatement) — and then Npgsql's cancel request
    ///   on a new connection, which is given the pool's connect timeout (3 s): 5.0 s when that one is swallowed too,
    ///   3 s when it is refused, 4 s when it reaches the server (review P5.6 round 3, D3-1; BoundedStatements; with
    ///   Npgsql's defaults it was 30 s + 15 s = 45 s). For those seconds the keeper renews nothing and looks at
    ///   nothing. Counted as the KEEPER lives them (review P5.6 round 4, D4-2) — its attempt goes out a renewal period
    ///   after the last answer — it is back, failed, 7 s after that answer at the latest (6.1 s where the server still
    ///   takes new connections): PAST the self-fence (6 s). The steps are fenced from 6 s until the attempt after it, a
    ///   period later, is answered — 9 s at the latest — and the driver says so at Warning; inside the lease's lifetime
    ///   (10 s): ONE dead connection does not lapse the lease.
    ///   <para>A POOL of them does. What kills one pooled connection without a reset usually kills them all, and where
    ///   the server still takes new connections Npgsql hands the keeper the next dead one (measured with three,
    ///   DeadConnectionMeasurements: attempts at 2.0, 8.1 and 14.2 s after the last answer, 4.1 s each, and an answer
    ///   at 20.2 s on a new connection). The lease runs out at 10 s. With nobody else to take it, the first renewal
    ///   that is answered brings it back under the same epoch and the driver that was there goes on; with another host
    ///   asking, that host takes it, and a round whose close time passed meanwhile is refunded — the lapse of a lease,
    ///   as it always was (docs/THIET-KE-P5.md §4.8).</para>
    ///   The same costs hold for the offer, the acquisition and the two reads of a drain's turn; a TRANSITION keeps
    ///   the pool's 30 s and lasts 33 s there — the stepper reads the self-fence itself and takes no step after 6 s,
    ///   and the keeper, on another connection of the pool, goes on renewing.</item>
    /// </list>
    /// </summary>
    public TimeSpan RenewBudget => Renew;
}

/// <summary>
/// Drives Tài Xỉu's rounds from the host that holds the lease (docs/THIET-KE-P5.md §4.2–4.8). Every host runs one; one
/// holds the lease and drives, the others keep asking for it. A turn reads the newest round and takes the ONE step that is
/// due — open, close, settle, freeze or void — each a transition the database applies only from the status it expects and
/// only for the lease's epoch, so a driver that lost its lease, or two that believe they hold it, cannot get a round wrong.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Schedule</b> (§4.3): betting closes at the round's close time; the round settles <see cref="SettleDelay"/> after
///   it closed — once every client has revealed the dice, never before (§4.7): the client's shake, and
///   <see cref="RevealMargin"/> for the result's way to the client and a device that is slow; the next opens the paying
///   time after the close. Each of the three is held to the database's clock by its statement; this host's clock only
///   says when to ask. A drain that ends the round itself waits for the settlement to be due like any other turn:
///   settled early, the result is given away before the bowl opens — by the answer to the client's OWN balance
///   question (cmd 310, asked when the close is told: this host's sockets are open while it drains, SocketDrain runs
///   its participants BEFORE it closes them) and by the balance the OTHER colour pushes to the lobbies it serves. Not
///   by a push of this host's: a draining host pushes nothing, its bus stopped with the stop (THIET-KE-P4 §4.7). Which
///   has a cost of its own: a round the draining host settles itself is never pushed to its own lobbies — the client
///   asks at its reveal (6 s), reads the balance from before the settlement (9 s), and shows it until its socket is
///   closed and it logs in again. The money is right in the ledger; the number on that screen is late.</item>
/// <item><b>Recovery</b> (§4.8, the owner's E7): a round whose close NO DRIVER WAS PRESENT FOR is frozen and refunded
///   whole; one whose driver held the lease at the close time is closed, however late. Which of the two is a fact of the
///   database — the lease's acquisition time against the round's close time — asked again at every turn that finds a
///   round due to close: nothing is decided once and remembered here, so nothing is lost with a turn that fails. A round
///   still taking bets just goes on; a closed one is always settled.</item>
/// <item><b>Lease</b> (§4.8): renewed by its own loop. Not renewed for <see cref="LeaseTiming.SelfFence"/> — the database
///   does not answer — the driver takes no step, and keeps the lease and keeps renewing: a database that is slow or away
///   leaves the round as it is, and it goes on from the same place under the same driver when the database returns (§6).
///   The lease is given up only when the database says another holder has it; whether THAT holder was there at a round's
///   close time is then its acquisition time's to tell (Recovery, above).</item>
/// <item><b>Drain</b> (§4.8): offer the lease and hand the round over to whoever takes it. The lease is never
///   OFFERED inside the last <see cref="HandOverGuard"/> of betting, nor past the close: the round is closed here
///   first — at its time, or late. (An offer made BEFORE those seconds stays on the row through them, and the database
///   hands the lease over up to the close time itself: its taker is stamped by then, was there, and closes the round.
///   What the database does not do is hand an offered lease over PAST the close of a round still open.) "Late" has
///   one end: a close the database REFUSES for a whole HandOverGuard of answers — its clock is behind this host's — is
///   given up, said, and the lease is then offered with the round open; every turn that waits for a successor asks
///   that close again once the round is past its time. Nobody takes the lease for <see cref="HandOverWait"/> of
///   answered turns (the game is stopping): an open round the database does not hold due is refunded, one it does is
///   closed, a closed one is settled when it is due, before the host exits. The drain is a loop of turns on fresh
///   facts, as the steps are, and it concludes only from what the database ANSWERED: a query that fails, or runs out
///   of its budget, says nothing — it is never "nobody took the lease", and never time waited.
///   <para>Its time, with the database answering AT ONCE, from its FIRST TURN: at most HandOverGuard + HandOverWait +
///   SettleDelay = 5 + 3 + 9 = 17 s (a stop that meets a round just under 8 s from its close: the round comes within
///   its last seconds while a successor is waited for, is closed here at its time, the wait for a successor starts
///   again, and the round is settled 9 s after its close). On a database that answers SLOWLY the three waits stay
///   what they are — the wait for a successor is then two turns after the one that began it, 8.4 s with every query
///   of a turn at the edge of its two seconds (<see cref="HandOverWait"/>; review P5.6 round 4, D4-3) — and what is
///   added is what the statements themselves take: a close and a settlement are some twenty of them. All of it comes
///   out of the 60 s the host's drain gives its participants
///   (SocketDrain.ParticipantsShare: the 75 s of the host's shutdown less the sockets' 10 s window and their 5 s close
///   grace; Docker kills at stop_grace_period, 90 s). Before its first turn the drain waits for the step loop to end:
///   at once when it sleeps, the rest of a step when one is under way — not counted in the 17 s, and bounded by the
///   same 60 s (<see cref="DrainAsync"/>). Without answers the drain waits, and ends with its token: the round is left
///   as it is, the last line says so, and the next host to take the lease goes on from there. (A TURN's own query in
///   flight ends on that token only when the server is there to end it; on a connection that died without a reset it
///   lasts its own timeouts — five seconds for a renewal, an offer or a read, thirty-three for a transition:
///   <see cref="LeaseTiming.RenewBudget"/>. The host's drain does not wait for it: a participant past its share is
///   left to finish alone.)</para></item>
/// <item><b>Its two loops</b> run until the driver is stopped. One that ends before — a fault no path here expected —
///   fails the driver at once, and with it the host (<see cref="BackgroundLoops"/>, as P4's loops): the host drains,
///   which hands the round over or ends it, and the container restarts. Never a host that holds the lease and takes no
///   step, or steps under a lease nobody renews, with nothing said.</item>
/// </list>
/// </remarks>
internal sealed partial class RoundDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>
    /// How long past the client's shake the settlement waits: what keeps the lobby's balance — pushed when the money
    /// moves — from giving the result away before the bowl opens (§4.7, V12). The client reveals 6 s of animation after
    /// it RECEIVES the result, not after the close: reveal = the close told (the narrator's read: up to ~0.5 s) + 6 s +
    /// what a device short of CPU adds. Measured with two real client pages on staging, 2026-10-10: reveals 6.2 to 6.9 s
    /// after the close; and, with the 0.5 s this margin was then, the settlement's balance push 6.19 to 6.29 s after it —
    /// 0.7 s BEFORE the slower page's reveal, and ~0.23 s behind a perfect device's. 3 s puts the push 9 s after the
    /// close: 2 s behind the slowest reveal measured. The client asks its balance itself when it reveals (cmd 310) and
    /// reads the old one; the push follows. That is intended.
    /// </summary>
    public static readonly TimeSpan RevealMargin = TimeSpan.FromSeconds(3);

    /// <summary>From a round's close to its settlement: the client's shake (6 s) and <see cref="RevealMargin"/> (§4.3).</summary>
    public static readonly TimeSpan SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin;

    /// <summary>
    /// The last stretch of betting a drain never OFFERS its lease in: the round is closed here first. (An offer made
    /// before it stays on the row, and is taken, through it.) Also how long a drain goes on asking for a close the
    /// database keeps REFUSING (answer after answer: it does not find the round due — this host's clock runs ahead of
    /// its own) before it says so and goes on to the offer, with the round still open.
    /// </summary>
    public static readonly TimeSpan HandOverGuard = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a draining driver waits for another host to take the lease it offered — counted in TURNS the database
    /// answered "still yours" with nothing in a successor's way, one after the other: each adds the time since the one
    /// before it, of which the time the driver merely slept, or did not run while it slept, counts
    /// <see cref="MostATurnCounts"/> at the most, and the time the turn's own queries took — each of them answered —
    /// counts in full. And a turn that JUMPED — it counted more than that, right after one that did not — is followed
    /// by a successor's whole acquisition period of answered turns before anything is concluded
    /// (<see cref="Draining.WaitedOut"/>; review P5.6 round 5, D5-2). A turn without an answer starts the wait again;
    /// so does one that waits for a close of this driver's own, or meets an open round past its close (nobody can be
    /// given the lease then: the store's NoCloseOverdue).
    /// </summary>
    /// <remarks>
    /// So the wait is three seconds on a database that answers at once (fifteen turns), and bounded in TIME on one
    /// that answers slowly (review P5.6 round 4, D4-3): a turn whose renewal and read took 1.5 s each counts 3 s, and
    /// "nobody took" is said two turns after the one that began the wait — 6.4 s; with both at the edge of their two
    /// seconds, 8.4 s. Counted at two polls a turn whatever the turn cost, the same wait took eight turn-PERIODS —
    /// 25.6 s and 33.6 s — and a full stop on a slow database ran out of its share with its round closed and unsettled.
    /// A successor asks once a second, and its one statement is slow by the same factor as this driver's: a turn that
    /// took three seconds of answered queries is three seconds in which it asked.
    /// <para>Unless the host did not RUN for those three seconds, with the answer already in its socket — and the
    /// successor, on the same machine, did not either. The driver cannot tell the two apart in one turn; it can in two:
    /// a database that answers slowly answers the next turn slowly too. So the first slow turn after one that was not
    /// — a jump — is counted, and the successor is then owed its period (<see cref="LeaseTiming.Acquire"/>, a second)
    /// of answered turns after it: five turns on a database that answers at once, none on one that answers slowly
    /// (the next turn is that long itself — the times above do not move). And the wait still ENDS where jumps keep
    /// coming less than a second apart — slow, at once, slow: once the turns that did NOT jump add up to the whole
    /// wait by themselves, the jumps are not needed to say it. What this leaves: a host that stalls with a query out
    /// on a database that WAS answering slowly (the turn before counted more than two polls too) is taken for that
    /// database.</para>
    /// </remarks>
    public static readonly TimeSpan HandOverWait = TimeSpan.FromSeconds(3);

    /// <summary>How often a draining driver takes a turn while it waits — for a successor, a close time, a settlement due.</summary>
    private static readonly TimeSpan HandOverPoll = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The most the time BETWEEN a turn's queries adds to the wait for a successor: two polls. Two answers three
    /// seconds apart because the host did not run for a while — starved, with the rest of the machine and the successor
    /// on it — are two answers, not three seconds in which somebody could have taken the lease and did not (review
    /// P5.6 round 3, D3-3). What a turn's own queries took is not capped: the database was answering through it — or
    /// the host did not run with a query out, which is why a turn that counted MORE than this is looked at twice
    /// (<see cref="HandOverWait"/>, D5-2).
    /// </summary>
    private static readonly TimeSpan MostATurnCounts = HandOverPoll + HandOverPoll;

    /// <summary>
    /// How long disposal waits for the two loops to end. It comes after the host's own stop (75 s at the most, with
    /// Docker's kill at 90): what is left then is a few seconds, for every service of the host. A loop that has not
    /// ended by then is inside a statement its token cannot end — a connection that died without a reset
    /// (<see cref="LeaseTiming.RenewBudget"/>) — and is left behind.
    /// </summary>
    internal static readonly TimeSpan DisposalWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// After a transition that did not apply — not yet due on the database's clock (the close, the settlement and the
    /// next opening are each held to it there), or the lease just lost.
    /// </summary>
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);

    /// <summary>After a failure: the database is down, or a brake refused (logged, throttled).</summary>
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often a driver whose game is CLOSED BY ITS SWITCH asks to open a round again (docs/THIET-KE-P5.md §4.14):
    /// once a second — as often as a host without the lease asks for it. A closed game costs its driver three small
    /// statements a second, for as long as it is closed; opened again, it has its round within that second.
    /// </summary>
    internal static readonly TimeSpan PausedPoll = TimeSpan.FromSeconds(1);

    private readonly ITaiXiuRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly short _gameId;
    private readonly RoundParameters _parameters;
    private readonly IDieSource _dice;
    private readonly TimeProvider _time;
    private readonly TaiXiuMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();

    // Two stops: the steps end first — a drain takes them over — and the lease's keeper only once the drain is done.
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private TaiXiuLease? _lease;
    private long _renewedAt;

    // 1 once the "not renewed" line was written for the present failure to renew; back to 0 with the next renewal.
    private int _fenced;

    // 1 once the "paused" line was written: the game's switch is closed. Back to 0 with the round that opens after it.
    private int _paused;

    // The epoch of the lease this driver offered while draining — an offer the database ANSWERED; 0 before: tells a
    // hand-over from a lease lost. And the epoch of the lease it SENT an offer of that may have been applied without
    // an answer coming back: taken after that, the lease may have been on offer, and nothing says it was stolen.
    private long _offeredEpoch;
    private long _offerSentEpoch;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _steppingStopped;
    private int _stopped;
    private int _disposed;

    public RoundDriver(
        ITaiXiuRoundStore store, IGameSwitches switches, TaiXiuOptions options, IDieSource dice, TimeProvider time, TaiXiuMetrics metrics, ILogger<RoundDriver> logger)
        : this(
            store,
            (options ?? throw new ArgumentNullException(nameof(options))).Round,
            dice,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)),
            options.GameId)
    {
    }

    /// <param name="host">The lease's holder host: a container keeps its name across a restart, and takes its lease back.</param>
    /// <param name="switches">
    /// Where the game's switch is read, to tell "closed by its switch" from the other refusals of an opening. Null where
    /// no game is ever closed (tests): every refusal is then asked again at once.
    /// </param>
    /// <param name="gameId">The game whose switch that is: the plain Tài Xỉu's unless another is given.</param>
    internal RoundDriver(
        ITaiXiuRoundStore store,
        RoundParameters parameters,
        IDieSource dice,
        TimeProvider time,
        TaiXiuMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        short gameId = TaiXiuRoundStore.GameId)
    {
        _store = store;
        _switches = switches;
        _gameId = gameId;
        _parameters = parameters;
        _dice = dice;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public TaiXiuLease? Lease => Volatile.Read(ref _lease);

    /// <summary>
    /// Two loops: one takes the steps (and the lease, when it has none), the other keeps the lease alive — on its own
    /// clock, so a step slower than the lease's lifetime (a database in distress) cannot let it lapse under the step, have
    /// the step refused by the fence, take the lease again and repeat the slow step forever. Started and supervised
    /// HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.
    /// </summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        // The driver's stop, to its supervision, is the steps': the first of the two. The keeper goes on through the
        // drain and is awaited to its end with it.
        _supervised = BackgroundLoops.SuperviseAsync("Tài Xỉu's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its round over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Step 2 of the host's drain (docs/THIET-KE-P4.md §4.7.1): stop stepping, then hand the round over — or, with nobody
    /// to take it, end it. The lease's keeper goes on meanwhile, until the lease is handed over or the round ended: the
    /// drain never works on what happens to be left of a lease. A turn of the drain that gets no answer concludes nothing
    /// and is followed by another, as a turn of the step loop would be, until the drain's token ends; the drain throws
    /// only that end, or a failure that will not pass (the host's drain logs it and goes on).
    /// </summary>
    /// <remarks>
    /// Its two waits for the driver's own loops — the step loop before the first turn, the keeper after the last — are
    /// bounded by the same token (review P5.6 round 3, D3-6): a loop inside a statement that its token cannot end (a
    /// connection that died without a reset) is waited for while the drain has time, and left behind when it has none
    /// (<see cref="StopDrivingAsync"/>). With the step loop still inside a statement no turn is taken — that step may
    /// still land — and the drain ends on its token, having asked nothing.
    /// </remarks>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopSteppingAsync(cancellationToken);
        try
        {
            if (Lease is { } lease)
            {
                var drain = new Draining();
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await HandOverOrEndAsync(lease, drain, cancellationToken);
                }
                finally
                {
                    await SayHowTheRoundWasLeftAsync(lease, drain, cancellationToken);
                }
            }
        }
        finally
        {
            await StopDrivingAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The last line of a drain that was driving, however it ended — handed over, ended, or failed: how the round was left,
    /// as the DATABASE says it: whose the lease is and the newest round, read in one statement within a renewal's budget
    /// (what this driver remembers of a lease is not asked). By what it finds:
    /// <list type="bullet">
    /// <item>The lease is another host's and the round goes on there — Information. Unless that holder can only REFUND
    ///   the round: it is frozen, or it is open under a lease taken after its close time ("nobody was there": the
    ///   store's AbsentAtClose) — then a Warning: this switch costs a round, and the line that says so on the other
    ///   host is not in this one's log.</item>
    /// <item>The round is still live and the lease still this driver's — an Error: nobody drives it, and the host is
    ///   about to exit.</item>
    /// <item>The read fails: an Error, with what the drain last read — a Warning when a renewal had already been REFUSED
    ///   (the lease is another host's: the one thing that matters was read).</item>
    /// </list>
    /// Asked once, never repeated and never thrown from: it runs on a drain's way out, whatever took it there — and not
    /// at all once the drain's own token has ended: then the line says that, and what the drain last read.
    /// </summary>
    private async Task SayHowTheRoundWasLeftAsync(TaiXiuLease lease, Draining drain, CancellationToken cancellationToken)
    {
        GameStanding standing;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            standing = await WithinBudgetAsync(_store.ReadStandingAsync, cancellationToken);
        }
        catch (Exception ex)
        {
            var reason = cancellationToken.IsCancellationRequested ? "the drain ran out of its time" : DatabaseWork.Describe(ex);
            if (Lease == lease)
            {
                Log.DrainedUnread(_logger, lease.Epoch, reason, drain.LastRead);
            }
            else
            {
                Log.DrainedElsewhereUnread(_logger, lease.Epoch, reason, drain.LastRead);
            }

            return;
        }

        var mine = standing.IsHeldAs(lease);
        if (!mine)
        {
            GiveUp(lease);
        }

        if (standing.Round is not { } round)
        {
            Log.DrainedNoRound(_logger, lease.Epoch);
        }
        else if (!mine && standing.OnlyARefundIsLeft)
        {
            var why = round.Status == RoundStatus.Voiding ? "it is frozen" : "it was still open past its close time when the lease was taken";
            Log.DrainedToARefund(_logger, lease.Epoch, round.Sid, round.Status, why);
        }
        else if (!mine)
        {
            Log.DrainedElsewhere(_logger, lease.Epoch, round.Sid, round.Status);
        }
        else if (round.Status is RoundStatus.Settled or RoundStatus.Voided)
        {
            Log.DrainedEnded(_logger, round.Sid, round.Status);
        }
        else
        {
            Log.DrainedLive(_logger, round.Sid, round.Status, lease.Epoch);
        }
    }

    /// <summary>
    /// Stops both loops and waits for them <see cref="DisposalWait"/> at the most — on the driver's clock — and throws
    /// nothing: a loop still inside a statement then is left behind (<see cref="StopDrivingAsync"/>).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        using (var left = new CancellationTokenSource(DisposalWait, _time))
        {
            await StopDrivingAsync(left.Token);
        }

        // Both were cancelled first: a loop left behind holds a token that says so, whatever becomes of its source.
        _stopSteps.Dispose();
        _stop.Dispose();
        Dispose();
    }

    /// <summary>What the host awaits, and stops on when it fails: the two loops, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>
    /// Ends the step loop, and it alone: the lease goes on being renewed. Its end is waited for until
    /// <paramref name="left"/> ends — what is left of the stop this is part of — and no longer; never thrown from.
    /// </summary>
    private async Task StopSteppingAsync(CancellationToken left)
    {
        if (Interlocked.Exchange(ref _steppingStopped, 1) == 0)
        {
            await _stopSteps.CancelAsync();
        }

        if (_drive is { } drive)
        {
            // Only its end is waited for. A fault it ended with is its supervision's to tell the host (ExecuteAsync), not
            // the drain's to fail on: the drain is what hands the round over once a loop is gone.
            await drive.WaitAsync(left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Ends both loops, and waits for their end until <paramref name="left"/> ends: what is left of the stop — a
    /// drain's token, or disposal's few seconds. Never thrown from. A loop that has not ended by then is inside a
    /// statement its token could not end (a connection that died without a reset: <see cref="LeaseTiming.RenewBudget"/>)
    /// and is LEFT BEHIND, as the socket drain leaves a participant that outlives its share: it ends when its statement
    /// does, on its token — cancelled before this returns — having asked nothing more. Until then the task its
    /// supervision gave the host (<see cref="ExecuteAsync"/>) stays pending: the host does not wait for it at its stop
    /// (<see cref="StopAsync"/> is the drain's), and exits. Both loops catch whatever a statement throws, so a loop
    /// left behind ends without a fault, and its supervision with it — which, in a process on its way out, nobody is told.
    /// </summary>
    private async Task StopDrivingAsync(CancellationToken left)
    {
        await StopSteppingAsync(left);
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _stop.CancelAsync();
        }

        if (_keep is { } keep)
        {
            await keep.WaitAsync(left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// The drain, turn by turn, each on fresh facts — as the steps are. A turn first asks the database whose the lease is:
    /// a renewal, answered "still yours" (which also makes good a lease that had lapsed untaken, so nothing later in the
    /// turn is refused for that) or refused (another holder has it: the round is that host's, and the drain is over). Then
    /// it reads the round again, and takes the ONE step the two call for (<see cref="DrainStepAsync"/>). A turn that gets
    /// no answer — a query that failed in a way that passes, or ran out of its budget — says NOTHING: it is not "nobody
    /// took the lease", it is not time waited, and whatever the turns before it were counting starts again
    /// (<see cref="Draining.Unanswered"/>); the next turn asks everything anew. Nothing is asked twice on the strength of
    /// an older answer, and nothing that could not be repeated is repeated: every transition is conditional on what it
    /// leaves, and the money steps keep their key. Ends with the lease another host's, with no round left live, or with
    /// the drain's token.
    /// </summary>
    private async Task HandOverOrEndAsync(TaiXiuLease lease, Draining drain, CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            drain.TurnBegan = _time.GetTimestamp();
            try
            {
                if (Lease != lease || !await RenewWithinBudgetAsync(lease, cancellationToken))
                {
                    GiveUp(lease);
                    return;
                }

                var round = await WithinBudgetAsync(_store.ReadLatestRoundAsync, cancellationToken);
                drain.Read(round);
                if (await DrainStepAsync(lease, round, drain, cancellationToken) is not { } next)
                {
                    return;
                }

                wait = next;
            }
            catch (Exception ex) when (Passes(ex) && !cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }

                drain.Unanswered();
                wait = AfterFailure;
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    /// <summary>
    /// The one step of a drain's turn, from the lease — this driver's, the database just said — and the round just read.
    /// In this order:
    /// <list type="number">
    /// <item>An open round inside its last <see cref="HandOverGuard"/> of betting, or past its close: THIS driver closes
    ///   it, at its close time or after — it was there. Nothing else comes before that: no offer is MADE with a close of
    ///   this driver's own still to make (one made earlier stays on the row), and nothing is concluded about a successor
    ///   (one could not be given the lease past the close anyway: the store's NoCloseOverdue). The one way past this
    ///   rule with the round open: the database refused the close for a whole HandOverGuard of answers, and the drain
    ///   gave it up (<see cref="Draining.GaveUpClosing"/>).</item>
    /// <item>The lease is offered — until one offer is answered "applied" — on these facts: also with an open round
    ///   whose close was given up.</item>
    /// <item>A successor is waited for: <see cref="HandOverWait"/>, counted turn by turn (<see cref="Draining.WaitedOut"/>)
    ///   — only turns that were answered "still yours" with the lease on offer and nothing in a successor's way.</item>
    /// <item>Nobody came — the game is stopping: the round is ended (<see cref="EndRoundAsync"/>).</item>
    /// </list>
    /// Returns how long until the next turn; null once nothing is left to do.
    /// </summary>
    private async Task<TimeSpan?> DrainStepAsync(TaiXiuLease lease, RoundRecord? round, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (round is { Status: RoundStatus.Open } && round.ClosesAt - now < HandOverGuard && drain.GaveUpClosing != round.Id)
        {
            // No successor is waited for meanwhile: what the wait had counted is void, and it starts again once the
            // round is closed — past the close time nobody could have been given the lease.
            drain.WaitAgain();
            if (now < round.ClosesAt)
            {
                var due = round.ClosesAt - now;
                return due < HandOverPoll ? due : HandOverPoll;
            }

            // A close that fails is asked again with other dice: nothing of the failed one was kept, or the round is no
            // longer open — the next turn reads which.
            if (await CloseOrRefundMissedAsync(lease, round, cancellationToken))
            {
                drain.RefusedSince = null;
                return TimeSpan.Zero;
            }

            // Refused, with the lease just renewed and the round just read open: the database does not hold it due yet —
            // its clock is behind this host's. Asked again; given up, and said, only after a whole guard of such answers.
            drain.RefusedSince ??= _time.GetTimestamp();
            if (_time.GetElapsedTime(drain.RefusedSince.Value) < HandOverGuard)
            {
                return Recheck;
            }

            Log.NotClosed(_logger, round.Sid, HandOverGuard);
            drain.GaveUpClosing = round.Id;
            return TimeSpan.Zero;
        }

        if (!drain.Offered)
        {
            // SENT, from before it leaves: an offer whose answer never comes may have been applied all the same.
            var sentBefore = Interlocked.Exchange(ref _offerSentEpoch, lease.Epoch) == lease.Epoch;
            var offered = await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken);
            if (!offered)
            {
                // No longer held: taken, or lapsed since this turn's renewal. The next turn's renewal says which. This
                // offer was not applied — which unsays it, but not one sent before it that got no answer.
                if (!sentBefore)
                {
                    Interlocked.Exchange(ref _offerSentEpoch, 0);
                }

                return Recheck;
            }

            drain.Offered = true;
            Interlocked.Exchange(ref _offeredEpoch, lease.Epoch);
            _metrics.Lease("offered");
        }

        if (!drain.NoSuccessor)
        {
            // An open round past its close by this host's clock, here: its close was given up — the database did not
            // hold it due. Whether it does by now, the close itself tells, and this driver is the one to make it:
            // applied, nobody could be given the lease while it was overdue, and the wait starts again with the round
            // closed; refused, the database still does not hold it due, a successor may take the lease, and the turn counts.
            if (round is { Status: RoundStatus.Open } overdue && now >= overdue.ClosesAt
                && await CloseOrRefundMissedAsync(lease, overdue, cancellationToken))
            {
                drain.WaitAgain();
                return TimeSpan.Zero;
            }

            if (!drain.WaitedOut(_time, _timing.Acquire))
            {
                return HandOverPoll;
            }

            drain.NoSuccessor = true;
            Log.NoSuccessor(_logger, lease.Epoch);
        }

        return await EndRoundAsync(lease, round, cancellationToken);
    }

    /// <summary>
    /// The database says <paramref name="lease"/> is another holder's: a renewal refused, or the row read. Dropped once,
    /// by whichever of the keeper and the drain learns it first, and said as what HAPPENED, as far as this driver knows:
    /// taken after it offered it (handed over); taken after it sent an offer that may have been applied — its answer
    /// never came — which is no more a lease stolen than the first; or taken with no offer of this driver's: lost.
    /// </summary>
    private void GiveUp(TaiXiuLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) != lease)
        {
            return;
        }

        if (Interlocked.Read(ref _offeredEpoch) == lease.Epoch)
        {
            Log.HandedOver(_logger, lease.Epoch);
            _metrics.Lease("handed-over");
        }
        else if (Interlocked.Read(ref _offerSentEpoch) == lease.Epoch)
        {
            Log.TakenPerhapsOnOffer(_logger, lease.Epoch);
            _metrics.Lease("taken");
        }
        else
        {
            Log.Lost(_logger, lease.Epoch);
            _metrics.Lease("lost");
        }
    }

    /// <summary>
    /// A failure after which a drain's turn is simply taken again: the database did not answer, or the ledger says "send
    /// it again" (an outcome not known, nothing applied — the money steps keep their key).
    /// </summary>
    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(exception);

    private async Task DriveAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                wait = await TurnAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.Failed(_logger, ex, heldBack);
                    }
                }

                wait = AfterFailure;
            }

            try
            {
                await Task.Delay(wait, _time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// One turn: take the lease when this host has none, else the step that is due. Returns how long until the next turn —
    /// never longer than a renewal period while holding it, so a lease lost meanwhile is noticed soon.
    /// </summary>
    private async Task<TimeSpan> TurnAsync(CancellationToken stop)
    {
        if (Lease is not { } lease)
        {
            if (await _store.TryAcquireLeaseAsync(_host, _holder, _timing.Lifetime, stop) is not { } acquired)
            {
                return _timing.Acquire;
            }

            Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
            Interlocked.Exchange(ref _fenced, 0);
            Volatile.Write(ref _lease, acquired);
            Log.Acquired(_logger, acquired.Epoch, _host);
            _metrics.Lease("acquired");
            return TimeSpan.Zero;
        }

        if (SelfFenced)
        {
            // Not renewed for the self-fence: no step now — the database may refuse this lease already, or be about to.
            // The lease is kept: its keeper goes on renewing, and the first renewal that succeeds lets the steps go on.
            return Recheck;
        }

        var next = await StepAsync(lease, stop);
        return next < _timing.Renew ? next : _timing.Renew;
    }

    /// <summary>The last successful renewal (or the acquisition) is at least <see cref="LeaseTiming.SelfFence"/> old.</summary>
    private bool SelfFenced => _time.GetElapsedTime(Interlocked.Read(ref _renewedAt)) >= _timing.SelfFence;

    /// <summary>
    /// Keeps the lease alive every <see cref="LeaseTiming.Renew"/>, whatever the steps are doing — and keeps TRYING for
    /// as long as this driver has a lease: a database that does not answer, for however long, never makes it give the
    /// lease up (the steps wait behind the self-fence meanwhile). Only a renewal the database REFUSES drops it: the row
    /// then names another holder — a host that took it once it had expired, or was offered. Dropping never touches a
    /// newer lease the step loop took meanwhile.
    /// </summary>
    private async Task KeepAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_timing.Renew, _time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (Lease is not { } lease)
            {
                continue;
            }

            try
            {
                if (await RenewWithinBudgetAsync(lease, stop))
                {
                    Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
                    if (Interlocked.Exchange(ref _fenced, 0) == 1)
                    {
                        Log.Resumed(_logger, lease.Epoch);
                    }
                }
                else
                {
                    GiveUp(lease);
                }

                continue;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // No answer says nothing about the lease: it is kept, and the next period tries again.
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }
            }

            if (SelfFenced && Interlocked.Exchange(ref _fenced, 1) == 0)
            {
                Log.Lapsed(_logger, lease.Epoch, _timing.SelfFence);
                _metrics.Lease("lapsed");
            }
        }
    }

    /// <summary>
    /// One renewal, given <see cref="LeaseTiming.RenewBudget"/>: past it its token is cancelled and — the server being
    /// there to cancel it, see the budget — the attempt ends like a query that timed out (the budget of every other
    /// database call of the host is made the same way, DatabaseWork). Whether a renewal given up was applied is not
    /// known, and does not matter: the next one says where the lease stands.
    /// </summary>
    private Task<bool> RenewWithinBudgetAsync(TaiXiuLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    /// <summary>
    /// One query given <see cref="LeaseTiming.RenewBudget"/> — a renewal, and the drain's reads of the round and its
    /// offer, which a drain's turn should not wait the command timeout for either. Not the transitions: a close or a
    /// settlement of many bets may rightly take longer, is fenced by the database, and keeps the caller's token alone.
    /// The budget is a token cancelled in time: it ends a query a live server can cancel. One on a connection that died
    /// without a reset is ended by the statement's own command timeout, of the same two seconds, and Npgsql's cancel
    /// request after it: five seconds (<see cref="LeaseTiming.RenewBudget"/>).
    /// </summary>
    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>
    /// A round due to close (§4.8, the owner's E7): refunded when no driver was there at its close time, closed otherwise.
    /// The freeze is asked FIRST, every time, and the database answers both: it freezes the round only under a lease
    /// taken after the close time, and closes it only under one taken before — so the answer is the same at every turn,
    /// whatever failed in between, and a driver that was not there never rolls dice for a round it found open. False
    /// when neither applied: not yet due on the database's clock, or the lease just lost.
    /// </summary>
    private async Task<bool> CloseOrRefundMissedAsync(TaiXiuLease lease, RoundRecord round, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, round.Sid);
            _metrics.Transition("freeze");
            return true;
        }

        if (await _store.CloseAsync(lease, round.Id, Dice.Roll(_dice), cancellationToken))
        {
            Log.Closed(_logger, round.Sid);
            _metrics.Transition("close");
            return true;
        }

        return false;
    }

    /// <summary>The one step due now, if any; returns how long until the next one.</summary>
    private async Task<TimeSpan> StepAsync(TaiXiuLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: RoundStatus.Voided }:
                return await OpenAsync(lease, stop);

            case { Status: RoundStatus.Settled, ClosedAt: { } closedAt }:
                // This host's clock only says when to ask: the database opens no round inside the last one's paying time.
                var opensAt = closedAt + round.Parameters.Paying;
                return now < opensAt ? opensAt - now : await OpenAsync(lease, stop);

            case { Status: RoundStatus.Open }:
                if (now < round.ClosesAt)
                {
                    return round.ClosesAt - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: RoundStatus.Closed, ClosedAt: { } closed }:
                var settlesAt = closed + SettleDelay;
                if (now < settlesAt)
                {
                    return settlesAt - now;
                }

                // The delay again, for the database to hold on ITS clock: a host whose clock runs ahead is told "not yet".
                if (await _store.SettleAsync(lease, round.Id, SettleDelay, stop))
                {
                    Log.Settled(_logger, round.Sid);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: RoundStatus.Voiding }:
                if (await _store.VoidAsync(lease, round.Id, stop))
                {
                    Log.Voided(_logger, round.Sid);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// Asks the database for the next round. Refused — not yet due on its clock, the lease just lost — the turn comes
    /// back at once. Refused because the game is CLOSED BY ITS SWITCH (the operator's: §4.14), it comes back every
    /// <see cref="PausedPoll"/> for as long as that lasts, and says so once; the round that opens after it says the
    /// game goes on. The rule itself is the statement's: this driver only reads the switch to know which wait it is in,
    /// and what to say.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(TaiXiuLease lease, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, _parameters, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, opened.Sid);
        }

        Log.Opened(_logger, opened.Sid, opened.Id);
        _metrics.Transition("open");
        return TimeSpan.Zero;
    }

    /// <summary>Whether an opening just refused was refused by the game's switch; the first time, said.</summary>
    private async Task<bool> IsPausedAsync(CancellationToken stop)
    {
        if (_switches is null)
        {
            return false;
        }

        var state = await _switches.ReadAsync(_gameId, stop);
        if (state is { Open: true })
        {
            // Something else refused the opening — or the switch was opened this instant: asked again at once.
            return false;
        }

        if (Interlocked.Exchange(ref _paused, 1) == 0)
        {
            if (state is null)
            {
                Log.NoSwitch(_logger, _gameId);
            }
            else
            {
                Log.Paused(_logger, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    /// <summary>
    /// The game stops with nobody to take it: one step towards no round left live, from the round the turn just read.
    /// Returns how long until the next turn — which reads the round again, WHATEVER this step answered: a freeze whose
    /// answer was lost is found done there — and null once no round is live.
    /// <list type="bullet">
    /// <item>An open round is refunded whole — unless the DATABASE holds it due to close: then this driver, which is
    ///   here, closes it. Which of the two is not decided here: each statement carries its own half of the condition
    ///   (the freeze applies only to a round not yet due, the close only to one that is — the store's
    ///   FreezeForVoidAsync), so the order they are asked in, the time each takes to arrive and what a refusal meant
    ///   decide nothing. Refused by both — the round came due between the two, or the lease is gone — the next turn
    ///   asks again. No round is refunded for being due by one clock and not by the other, and none whose lease could
    ///   not have been handed over any more (the store hands no offered lease over past a round's close time).</item>
    /// <item>A frozen one is refunded.</item>
    /// <item>A closed one is settled WHEN IT IS DUE, <see cref="SettleDelay"/> after its close on the database's clock,
    ///   like any settlement — never at once: this host's sockets are open until its drain's participants are done, and
    ///   a client that asks its balance (cmd 310, on being told the close) must not read the winnings before its dice
    ///   are revealed; nor must the lobbies the other colour serves be pushed them (§4.7, V12). This host pushes
    ///   nothing while it drains — its bus has stopped — so a round it settles here is never pushed to its own lobbies
    ///   (the class remarks, Schedule). The drain waits for the settlement, 9 s at most; out of time first, it leaves
    ///   the round closed for the next host, and its last line says so.</item>
    /// </list>
    /// </summary>
    private async Task<TimeSpan?> EndRoundAsync(TaiXiuLease lease, RoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: RoundStatus.Settled or RoundStatus.Voided }:
                return null;

            case { Status: RoundStatus.Open } open:
                if (await CloseOrRefundMissedAsync(lease, open, cancellationToken))
                {
                    return TimeSpan.Zero;
                }

                if (await _store.FreezeForVoidAsync(lease, open.Id, cancellationToken))
                {
                    _metrics.Transition("freeze");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: RoundStatus.Voiding } frozen:
                if (await _store.VoidAsync(lease, frozen.Id, cancellationToken))
                {
                    Log.Voided(_logger, frozen.Sid);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: RoundStatus.Closed, ClosedAt: { } closedAt } closed:
                var due = closedAt + SettleDelay - _time.GetUtcNow();
                if (due > TimeSpan.Zero)
                {
                    return due < HandOverPoll ? due : HandOverPoll;
                }

                // The delay again, for the database to hold on ITS clock, as in the step loop.
                if (await _store.SettleAsync(lease, closed.Id, SettleDelay, cancellationToken))
                {
                    Log.Settled(_logger, closed.Sid);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// What one drain has established so far — each of it from an answer of the database, none from its silence
    /// (<see cref="Unanswered"/>).
    /// </summary>
    private sealed class Draining
    {
        private bool _read;
        private RoundRecord? _round;

        /// <summary>The lease is on offer: an offer the database answered "applied".</summary>
        public bool Offered { get; set; }

        // The wait for a successor so far, what the turns that did not jump made of it, and the turn that last added
        // to it; none before the first, and after WaitAgain.
        private TimeSpan _waited;
        private TimeSpan _waitedWithoutJumps;
        private long? _lastWaitingTurn;

        // The last turn that jumped, and whether the last turn counted more than MostATurnCounts. (WaitAgain leaves the
        // jump where it is: a wait with no jump of its own takes three seconds of the clock at the least — no turn
        // counts more than the time since the one before it — and an older jump is older than that.)
        private long? _jumped;
        private bool _lastTurnWasSlow;

        /// <summary>When the turn under way began: before its first query.</summary>
        public long TurnBegan { get; set; }

        /// <summary>Nobody took the lease for the whole wait: the game is stopping, and the round is this driver's to end.</summary>
        public bool NoSuccessor { get; set; }

        /// <summary>
        /// Since when every turn was answered "not done" by the close of a round due by this host's clock. Null before,
        /// after a close that applied, and after a turn without an answer.
        /// </summary>
        public long? RefusedSince { get; set; }

        /// <summary>The round whose close the drain gave up asking for.</summary>
        public long? GaveUpClosing { get; set; }

        /// <summary>The round as this drain last read it, for a last line that can ask nothing more.</summary>
        public string LastRead => !_read ? "nothing" : _round is null ? "no round" : $"round #{_round.Sid} {_round.Status}";

        public void Read(RoundRecord? round)
        {
            _read = true;
            _round = round;
        }

        /// <summary>
        /// One more turn answered "the lease is still this driver's", on offer, with nothing in a successor's way: true
        /// once such turns add up to <see cref="HandOverWait"/> with no jump in the last <paramref name="successorAsksEvery"/>
        /// — or add up to it without their jumps. A turn adds the time since the one before it, but no more than what
        /// its own queries took — all of them answered, or the turn would not be here — or
        /// <see cref="MostATurnCounts"/>, whichever is longer; the first adds nothing.
        /// </summary>
        /// <remarks>
        /// A JUMP is a turn that counted more than <see cref="MostATurnCounts"/> right after one that did not (review
        /// P5.6 round 5, D5-2): its queries were out for that long — answered slowly, or the host did not run and a
        /// successor on the same machine did not ask. The turns after it must span the successor's period before
        /// "nobody took". A slow turn right after a slow turn is no jump: that is a database answering slowly, and
        /// the span runs on from the first of them. So one long turn is never the whole wait, however long, wherever
        /// in the wait it falls — "nobody took" used to need three turns for that, which held only for the turn after
        /// the one that began the wait. And jumps that keep coming, each less than a period after the last, do not
        /// keep the wait from ending: the other turns are counted by themselves too, and a whole wait of THEM is three
        /// seconds in which this driver ran and asked, whatever the jumps were.
        /// </remarks>
        public bool WaitedOut(TimeProvider time, TimeSpan successorAsksEvery)
        {
            var turn = time.GetTimestamp();
            var slow = false;
            if (_lastWaitingTurn is { } last)
            {
                var since = time.GetElapsedTime(last, turn);
                var worked = time.GetElapsedTime(TurnBegan, turn);
                var most = worked > MostATurnCounts ? worked : MostATurnCounts;
                var counted = since < most ? since : most;
                _waited += counted;
                slow = counted > MostATurnCounts;
                if (slow && !_lastTurnWasSlow)
                {
                    _jumped = turn;
                }
                else
                {
                    _waitedWithoutJumps += counted;
                }
            }

            _lastTurnWasSlow = slow;
            _lastWaitingTurn = turn;
            return _waited >= HandOverWait
                && (_waitedWithoutJumps >= HandOverWait || _jumped is not { } jumped || time.GetElapsedTime(jumped, turn) >= successorAsksEvery);
        }

        /// <summary>The wait for a successor starts again: what it had counted says nothing any more.</summary>
        public void WaitAgain()
        {
            _waited = TimeSpan.Zero;
            _waitedWithoutJumps = TimeSpan.Zero;
            _lastWaitingTurn = null;
        }

        /// <summary>
        /// A turn got no answer. That is neither "still this driver's" nor "refused again": both counts start anew with
        /// the next answer. What was DONE stays done — the offer made, nobody found in a whole wait of answers, a close given up.
        /// </summary>
        public void Unanswered()
        {
            WaitAgain();
            RefusedSince = null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: round #{Sid} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, long sid, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu: game {GameId} has no row in game.game_switch, so the database opens no round for it; migration V012 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: the game's switch is open again; the game goes on with round #{Sid}")]
        public static partial void GoesOn(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: round #{Sid} closed")]
        public static partial void Closed(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: round #{Sid} settled")]
        public static partial void Settled(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: round #{Sid} voided and refunded")]
        public static partial void Voided(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: round #{Sid} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: round #{Sid} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, long sid, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: drain done: lease epoch {Epoch} is another host's now; round #{Sid} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, long epoch, long sid, RoundStatus status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: drain done: lease epoch {Epoch} is another host's now; round #{Sid} was {Status} and its new holder can only refund it: {Why}")]
        public static partial void DrainedToARefund(ILogger logger, long epoch, long sid, RoundStatus status, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: drain done: lease epoch {Epoch} is another host's now; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: drain done: round #{Sid} is {Status}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, long sid, RoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu: drain done with round #{Sid} still {Status}: lease epoch {Epoch} is still this host's and the round was not ended")]
        public static partial void DrainedLive(ILogger logger, long sid, RoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu: drain done, lease epoch {Epoch}; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
