using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// A clock whose timers a test fires by hand: the store's budget of a money call is a timer of its
/// <see cref="TimeProvider"/> (<see cref="CardTableStore.MoneyCall"/>), and a test must not wait ten real seconds for it.
/// The time itself is the system's.
/// </summary>
internal sealed class BudgetClock : TimeProvider
{
    private readonly List<HandTimer> _timers = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new HandTimer(callback, state, dueTime);
        lock (_timers)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    /// <summary>The budgets asked for so far, in the order they were started.</summary>
    public IReadOnlyList<TimeSpan> Budgets
    {
        get
        {
            lock (_timers)
            {
                return [.. _timers.Select(timer => timer.DueTime)];
            }
        }
    }

    /// <summary>Every budget running now runs out.</summary>
    public void RunOut()
    {
        HandTimer[] running;
        lock (_timers)
        {
            running = [.. _timers];
        }

        foreach (var timer in running)
        {
            timer.Fire();
        }
    }

    private sealed class HandTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        private int _disposed;

        public TimeSpan DueTime { get; } = dueTime;

        public void Fire()
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                callback(state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// How a round's money call ends when the database does not answer in time (seam 1, "how an answer is told"): a budget
/// or a caller's token that ran out is a VALUE — "unavailable" when this call sent no COMMIT, "unknown" when it was
/// waiting for another attempt that holds its key — and never a refusal while that attempt may still commit.
/// </summary>
public sealed class CardTableBudgetTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A hold stands behind a lock — its table's row is being closed by a transaction that has not ended. Its budget
    /// runs out (or its caller stops waiting): "unavailable", nothing applied — and the same request, sent again once
    /// the lock is gone, is applied.
    /// </summary>
    [Theory]
    [InlineData("the budget runs out")]
    [InlineData("the caller stops waiting")]
    public async Task A_hold_that_cannot_finish_before_its_commit_answers_unavailable_and_applied_nothing(string how)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var clock = new BudgetClock();
        var world = await CardTableWorld.CreateAsync(db, time: clock);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await owner.BeginTransactionAsync(Ct);
        await using (var lockTable = new NpgsqlCommand($"SELECT 1 FROM game.card_table WHERE id = {table} FOR UPDATE", owner, closing))
        {
            await lockTable.ExecuteNonQueryAsync(Ct);
        }

        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var hold = world.Store.HoldAsync(request, caller.Token);
        var waiting = await Backends.WaitForBlockedAsync(db.Admin, owner.ProcessID, atLeast: 1, Ct);
        if (how == "the budget runs out")
        {
            clock.RunOut();
        }
        else
        {
            await caller.CancelAsync();
        }

        var outcome = await hold;
        await closing.RollbackAsync(Ct);

        Assert.True(waiting >= 1, "The hold never waited behind the lock.");
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Unavailable>(outcome);
        Assert.Contains(CardTableStore.MoneyCall, clock.Budgets);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_round"));
        Assert.Equal(0L, await world.CountAsync("game.card_hold_answer"));
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));
    }

    /// <summary>
    /// THE KEY IS CLAIMED FIRST (seam 1, HoldAsync, point 2). An earlier attempt of the hold has passed every check and
    /// not committed; the game is closed meanwhile. A later attempt is NOT refused "game closed" — it would be told that
    /// its id holds nothing, and the earlier attempt then commits — it answers "unknown: the key is held by another
    /// attempt". When that attempt has committed, the request sent again reads what it applied.
    /// </summary>
    [Fact]
    public async Task While_an_earlier_attempt_of_a_hold_may_still_commit_a_later_one_answers_unknown_never_a_refusal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var held = new HeldPosting(LedgerFaultPoint.BeforeCommit);

        var earlier = held.StoreOver(world).HoldAsync(request, Ct);
        var holder = await held.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        await world.SwitchAsync(open: false);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var later = world.Store.HoldAsync(request, patience.Token);
        var waiting = await Backends.WaitForBlockedAsync(db.Admin, holder, atLeast: 1, Ct);
        await patience.CancelAsync();
        var whileHeld = await later;
        held.Release();
        var first = await earlier;
        var afterwards = await world.Store.HoldAsync(request, Ct);

        Assert.True(waiting >= 1, "The later attempt never waited for the earlier one's key.");
        Assert.Equal(UnknownOutcomeCause.KeyHeldByAnotherAttempt, Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Unknown>(whileHeld).Cause);
        Assert.False(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(first).Replayed);
        Assert.True(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(afterwards).Replayed);
        Assert.Equal(1L, await world.CountAsync("game.card_round"));
        Assert.Equal(0L, await world.CountAsync("game.card_hold_answer WHERE NOT applied"));
        Assert.Equal((900_000, 100_000), (await world.MainAsync(ann), await world.StackAsync(ann)));
    }

    /// <summary>
    /// The settlement has COMMITTED and the read of the rows it wrote fails (the call's budget ran out at its COMMIT):
    /// "unavailable" — never "applied" without its rows, never anything that invites a void. The next attempt finds the
    /// key applied, only reads, and answers the rows.
    /// </summary>
    [Fact]
    public async Task A_settlement_that_committed_and_could_not_read_its_rows_back_is_unavailable_and_the_next_attempt_only_reads()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var request = world.SettlementOf(round, 7_000, -7_000, 7_000);
        var clock = new BudgetClock();
        var held = new HeldPosting(LedgerFaultPoint.BeforeCommit);
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = held.InjectAsync;
        var store = new CardTableStore(db.App, ledger, clock, world.Log);

        var settling = store.SettleAsync(request, Ct);
        await held.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        clock.RunOut();
        held.Release();
        var first = await settling;
        var committed = (await world.RoundAsync(round))!.Status;
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var second = await store.SettleAsync(request, Ct);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Unavailable>(first);
        Assert.Equal(CardRoundStatus.Settled, committed);
        var applied = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(second);
        Assert.True(applied.Replayed);
        Assert.Equal([new SettledSeat(0, ann.Id, -7_000, 0, 993_000, 0), new SettledSeat(1, bob.Id, 6_860, 140, 1_006_860, 0)], applied.Value.Seats);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await world.TransactionsOfAsync(round));
    }
}
