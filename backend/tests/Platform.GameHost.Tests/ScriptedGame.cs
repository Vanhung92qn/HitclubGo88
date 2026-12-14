using Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>One call a round driver made on <see cref="ScriptedGame"/>: when, what, and how it ended.</summary>
/// <param name="At">The hosts' clock when the call was made.</param>
/// <param name="Answered">False when the call threw, or never came back: the database gave no answer.</param>
/// <param name="Applied">What the call did: true for a transition, a renewal, an offer or an acquisition that applied.</param>
/// <param name="Round">The round as the call left it (null before the first).</param>
/// <param name="After">The delay a settlement was asked with.</param>
internal sealed record ScriptedCall(DateTimeOffset At, StoreCall Call, bool Answered, bool Applied, RoundRecord? Round, TimeSpan? After = null);

/// <summary>
/// Tài Xỉu's lease and newest round in memory, held to the conditions the database holds them to
/// (TaiXiuRoundStore: holder + epoch + unexpired for every transition; a close only when due and under a lease taken by
/// the round's close time; an offered lease not handed over while an open round is past its close time; a settlement
/// only its delay after the close; an opening only while the game's switch is open) — on a clock the test moves. For what the round driver DECIDES and in what order,
/// when the database does not answer, loses an answer or answers late: the test says which calls get no answer, and reads
/// back every call with its time. It proves nothing about the database: the store's own tests do, on PostgreSQL.
/// </summary>
internal sealed class ScriptedGame(TimeProvider clock) : ITaiXiuRoundStore, IGameSwitches
{
    private readonly Lock _gate = new();
    private readonly List<ScriptedCall> _calls = [];
    private string? _holderHost;
    private Guid _holder;
    private long _epoch;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;
    private DateTimeOffset _acquiredAt = DateTimeOffset.MinValue;
    private bool _offered;
    private RoundRecord? _round;
    private readonly List<TaskCompletionSource> _dead = [];
    private int _waiting;

    /// <summary>How far the database's clock runs ahead of the hosts' (behind, when negative).</summary>
    public TimeSpan DatabaseAhead { get; set; }

    /// <summary>The game's switch, as its row has it; null for a game without a row. Open, until the test closes it.</summary>
    public GameSwitchRow? Switch { get; set; } = new(TaiXiuClassicGame.GameId, true, DateTimeOffset.UnixEpoch, "the test", null);

    /// <summary>A call this says yes to gets no answer and changes nothing: the database is away (a timeout, at once).</summary>
    public Func<StoreCall, bool> Unanswered { get; set; } = _ => false;

    /// <summary>A call this says yes to changes nothing and never comes back, until its own token ends it.</summary>
    public Func<StoreCall, bool> Hangs { get; set; } = _ => false;

    /// <summary>
    /// A call this says yes to changes nothing and does not come back WHATEVER ITS TOKEN: a connection that died without
    /// a reset, as Npgsql leaves it (LeaseTiming.RenewBudget). It fails, as a timeout, when the test says so
    /// (<see cref="EndTheDead"/>) — a test that uses this ends them before it leaves.
    /// </summary>
    public Func<StoreCall, bool> Dead { get; set; } = _ => false;

    /// <summary>A call this gives an exception fails with it and changes nothing: a failure of the test's choosing.</summary>
    public Func<StoreCall, Exception?> Fails { get; set; } = _ => null;

    /// <summary>How long the answer to a call takes, on the game's clock: a database that answers, late.</summary>
    public Func<StoreCall, TimeSpan> Delays { get; set; } = _ => TimeSpan.Zero;

    /// <summary>A call this says yes to is applied, and its answer is lost.</summary>
    public Func<StoreCall, bool> AnswerLost { get; set; } = _ => false;

    /// <summary>A transition this says yes to is answered "not done" although the lease and the round would allow it.</summary>
    public Func<StoreCall, bool> Refuses { get; set; } = _ => false;

    /// <summary>Run right after each call, before the driver has its answer: what another host does at that very moment.</summary>
    public Action<ScriptedCall>? Then { get; set; }

    /// <summary>
    /// Calls that wait now for an answer that does not come (<see cref="Hangs"/>, <see cref="Dead"/>): each is a loop of
    /// the driver that is neither working nor asleep on the clock. A call that hangs stops counting the instant its
    /// token ends it — before its loop has run again — and stops counting ONCE, however its end comes about
    /// (<see cref="Hang{T}"/>).
    /// </summary>
    public int Waiting => Volatile.Read(ref _waiting);

    /// <summary>Every call so far, in order.</summary>
    public IReadOnlyList<ScriptedCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    public RoundRecord? Round
    {
        get
        {
            lock (_gate)
            {
                return _round;
            }
        }
    }

    public string? HolderHost
    {
        get
        {
            lock (_gate)
            {
                return _holderHost;
            }
        }
    }

    public long Epoch
    {
        get
        {
            lock (_gate)
            {
                return _epoch;
            }
        }
    }

    public bool Offered
    {
        get
        {
            lock (_gate)
            {
                return _offered;
            }
        }
    }

    private DateTimeOffset Now => clock.GetUtcNow() + DatabaseAhead;

    /// <summary>The game's newest round, as the test wants it found.</summary>
    public void Show(RoundRecord round)
    {
        lock (_gate)
        {
            _round = round;
        }
    }

    /// <summary>A round taking bets that closes <paramref name="closesIn"/> from now on the database's clock.</summary>
    public RoundRecord ShowOpen(TimeSpan closesIn, RoundParameters parameters)
    {
        var closes = Now + closesIn;
        var round = new RoundRecord(1, 1, RoundStatus.Open, parameters, closes - parameters.Betting, closes, null, null, null, null, null);
        Show(round);
        return round;
    }

    /// <summary>A round closed <paramref name="ago"/> on the database's clock, waiting to be settled.</summary>
    public RoundRecord ShowClosed(TimeSpan ago, RoundParameters parameters)
    {
        var closed = Now - ago;
        var round = new RoundRecord(1, 1, RoundStatus.Closed, parameters, closed - parameters.Betting, closed, closed, null, null, new Dice(2, 5, 6), 0);
        Show(round);
        return round;
    }

    /// <summary>The lease runs out now: its renewals did not get through for a lifetime.</summary>
    public void ExpireLease()
    {
        lock (_gate)
        {
            _expiresAt = Now;
        }
    }

    /// <summary>Every call that was <see cref="Dead"/> fails now: the client's own timeouts, at last.</summary>
    public void EndTheDead()
    {
        lock (_gate)
        {
            Dead = _ => false;
            foreach (var call in _dead)
            {
                Interlocked.Decrement(ref _waiting);
                call.TrySetResult();
            }

            _dead.Clear();
        }
    }

    /// <summary>Another host asks for the lease, as its driver does once a period: taken, or not.</summary>
    public TaiXiuLease? AskAs(string host) => Acquire(host, Guid.NewGuid(), TimeSpan.FromSeconds(10));

    public Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        Answer(StoreCall.TryAcquireLease, () => Acquire(host, holderId, lifetime), lease => lease is not null, cancellationToken);

    public Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
        Answer(
            StoreCall.RenewLease,
            () =>
            {
                if (!Own(lease))
                {
                    return false;
                }

                _expiresAt = Now + lifetime;
                return true;
            },
            cancellationToken);

    public Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken) =>
        Answer(StoreCall.OfferLease, () => Held(lease) && (_offered = true), cancellationToken);

    public Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) =>
        Answer(StoreCall.ReadLatestRound, () => _round, _ => false, cancellationToken);

    public async Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken) =>
        new(await ReadLatestRoundAsync(cancellationToken), Now);

    public Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken) =>
        Answer(
            StoreCall.ReadStanding,
            () => new GameStanding(
                _holderHost is null ? null : new TaiXiuLease(_holderHost, _holder, _epoch), _acquiredAt, _expiresAt, _offered, _round, Now),
            _ => false,
            cancellationToken);

    public Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) =>
        Answer(StoreCall.ReadRound, () => _round?.Id == roundId ? _round : null, _ => false, cancellationToken);

    public Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken) =>
        Answer(
            StoreCall.Open,
            () =>
            {
                var now = Now;
                var free = _round is null
                    || _round.Status == RoundStatus.Voided
                    || (_round.Status == RoundStatus.Settled && now >= _round.ClosedAt + _round.Parameters.Paying);

                // As the store's statement: no round of a game whose switch is closed, or that has none.
                if (!Held(lease) || !free || Switch is not { Open: true })
                {
                    return null;
                }

                var sid = (_round?.Sid ?? 0) + 1;
                return _round = new RoundRecord(sid, sid, RoundStatus.Open, parameters, now, now + parameters.Betting, null, null, null, null, null);
            },
            opened => opened is not null,
            cancellationToken);

    public Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken) =>
        Answer(
            StoreCall.Close,
            () =>
            {
                var now = Now;
                if (_round is not { Status: RoundStatus.Open } open || open.Id != roundId || open.ClosesAt > now || !Held(lease) || _acquiredAt > open.ClosesAt)
                {
                    return false;
                }

                _round = open with { Status = RoundStatus.Closed, ClosedAt = now, Dice = dice, Matched = 0 };
                return true;
            },
            cancellationToken);

    public Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        Answer(StoreCall.FreezeForVoid, () => Freeze(lease, roundId, missed: false), cancellationToken);

    public Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        Answer(StoreCall.FreezeMissedClose, () => Freeze(lease, roundId, missed: true), cancellationToken);

    public Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken) =>
        Answer(
            StoreCall.Settle,
            () =>
            {
                var now = Now;
                if (_round is not { Status: RoundStatus.Closed, ClosedAt: { } closedAt } closed || closed.Id != roundId || !Held(lease) || closedAt + after > now)
                {
                    return false;
                }

                _round = closed with { Status = RoundStatus.Settled, SettledAt = now };
                return true;
            },
            cancellationToken,
            after);

    public Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        Answer(
            StoreCall.Void,
            () =>
            {
                if (_round is not { Status: RoundStatus.Voiding } voiding || voiding.Id != roundId || !Held(lease))
                {
                    return false;
                }

                _round = voiding with { Status = RoundStatus.Voided, VoidedAt = Now };
                return true;
            },
            cancellationToken);

    public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken) =>
        Answer(StoreCall.ReadSwitch, () => gameId == TaiXiuClassicGame.GameId ? Switch : null, _ => false, cancellationToken);

    public Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>The lease row names this holder and this epoch — expired or not (the store's OwnLeaseRow).</summary>
    private bool Own(TaiXiuLease lease) => _holder == lease.HolderId && _epoch == lease.Epoch;

    /// <summary>And it has not expired: what every transition and an offer require (the store's HeldBy).</summary>
    private bool Held(TaiXiuLease lease) => Own(lease) && _expiresAt > Now;

    private TaiXiuLease? Acquire(string host, Guid holderId, TimeSpan lifetime)
    {
        lock (_gate)
        {
            var now = Now;
            // An offered lease is not handed over while an open round is past its close time (the store's NoCloseOverdue);
            // up to that time it is, the last seconds of betting included.
            var closeOverdue = _round is { Status: RoundStatus.Open } open && open.ClosesAt < now;
            if (!(_expiresAt <= now || _holderHost == host || (_offered && !closeOverdue)))
            {
                return null;
            }

            // As the store's statement: asked again by the holder the row still names — expired or not — the lease keeps
            // the time it was first taken; every other acquisition stamps it anew.
            if (_holder != holderId)
            {
                _acquiredAt = now;
            }

            _holderHost = host;
            _holder = holderId;
            _epoch++;
            _expiresAt = now + lifetime;
            _offered = false;
            return new TaiXiuLease(host, holderId, _epoch);
        }
    }

    private bool Freeze(TaiXiuLease lease, long roundId, bool missed)
    {
        var now = Now;
        // As the store's two freezes: a missed close under a lease taken after the close time; a stop's refund only while
        // the round is not yet due (FreezeForVoidAsync's own condition).
        if (_round is not { Status: RoundStatus.Open } open || open.Id != roundId || !Held(lease)
            || (missed ? _acquiredAt <= open.ClosesAt : open.ClosesAt <= now))
        {
            return false;
        }

        _round = open with { Status = RoundStatus.Voiding, ClosedAt = now };
        return true;
    }

    private Task<bool> Answer(StoreCall call, Func<bool> apply, CancellationToken cancellationToken, TimeSpan? after = null) =>
        Answer(call, apply, applied => applied, cancellationToken, after);

    /// <summary>
    /// One call: no answer (nothing applied, at once or never), a failure the test chose, an answer lost (applied, then
    /// thrown), a refusal the test asked for, or what the lease and the round make of it — recorded whichever it was.
    /// </summary>
    private async Task<T> Answer<T>(StoreCall call, Func<T> apply, Func<T, bool> applied, CancellationToken cancellationToken, TimeSpan? after = null)
    {
        if (Delays(call) is var delay && delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, clock, cancellationToken);
        }

        return await AnswerNow(call, apply, applied, after, cancellationToken);
    }

    private Task<T> AnswerNow<T>(StoreCall call, Func<T> apply, Func<T, bool> applied, TimeSpan? after, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (Dead(call))
            {
                _calls.Add(new ScriptedCall(clock.GetUtcNow(), call, Answered: false, Applied: false, _round, after));
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _dead.Add(ended);
                Interlocked.Increment(ref _waiting);
                return DeadAsync<T>(ended.Task, call);
            }

            if (Hangs(call))
            {
                _calls.Add(new ScriptedCall(clock.GetUtcNow(), call, Answered: false, Applied: false, _round, after));
                return Hang<T>(cancellationToken);
            }

            if (Unanswered(call))
            {
                _calls.Add(new ScriptedCall(clock.GetUtcNow(), call, Answered: false, Applied: false, _round, after));
                return Task.FromException<T>(new TimeoutException($"the database gave no answer to {call}"));
            }

            if (Fails(call) is { } failure)
            {
                _calls.Add(new ScriptedCall(clock.GetUtcNow(), call, Answered: false, Applied: false, _round, after));
                return Task.FromException<T>(failure);
            }

            var result = Refuses(call) ? default! : apply();
            var lost = AnswerLost(call);
            var made = new ScriptedCall(clock.GetUtcNow(), call, Answered: !lost, applied(result), _round, after);
            _calls.Add(made);
            Then?.Invoke(made);
            return lost
                ? Task.FromException<T>(new TimeoutException($"the answer to {call} was lost"))
                : Task.FromResult(result);
        }
    }

    private static async Task<T> DeadAsync<T>(Task ended, StoreCall call)
    {
        await ended;
        throw new TimeoutException($"{call} was sent on a connection that had died");
    }

    /// <summary>Never an answer: only the call's own token ends the wait — a server that is there to cancel the query.</summary>
    /// <remarks>
    /// Counted as waiting until the token ends it, and counted out by whichever of two gets there first: the token's
    /// own callback — the cancelling thread, before the loop has run again — or the end of the wait itself. Not by the
    /// callback alone: the wait's end is a continuation on the thread pool, it may run on another thread before the
    /// cancelling one has reached the callback, and disposing the registration then takes the callback away unrun
    /// (callbacks run last-registered first: the delay's comes before this one). The call stayed counted for good, and
    /// the stage waited for a rest that could not come — "2 asleep, 1 in a call". So the end counts the call out
    /// BEFORE it gives the registration up: by the time a cancellation returns the call no longer counts, whoever ran.
    /// </remarks>
    private async Task<T> Hang<T>(CancellationToken cancellationToken)
    {
        var waiting = new Wait(this);
        var registration = cancellationToken.UnsafeRegister(static wait => ((Wait)wait!).Over(), waiting);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        finally
        {
            waiting.Over();
            await registration.DisposeAsync();
        }

        throw new InvalidOperationException("An endless wait ended.");
    }

    /// <summary>One call that hangs: counted in when it begins, and out once.</summary>
    private sealed class Wait
    {
        private readonly ScriptedGame _game;
        private int _over;

        public Wait(ScriptedGame game)
        {
            _game = game;
            Interlocked.Increment(ref game._waiting);
        }

        public void Over()
        {
            if (Interlocked.Exchange(ref _over, 1) == 0)
            {
                Interlocked.Decrement(ref _game._waiting);
            }
        }
    }
}
