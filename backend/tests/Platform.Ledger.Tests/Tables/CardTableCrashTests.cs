using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V6: a round's hold, settlement and void die at EVERY point of their ledger transaction — the session is killed, as a
/// crashed host's or a restarted database's is. Nothing partial is ever there: the round's rows went with the money or
/// not at all. The outcome is told as what it is — "unavailable" before the COMMIT, "unknown" at it — and the SAME
/// request, sent again, is applied exactly once.
/// </summary>
public sealed class CardTableCrashTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, LedgerFaultPoint> EveryTransactionAtEveryFaultPoint
    {
        get
        {
            var cases = new TheoryData<string, LedgerFaultPoint>();
            foreach (var what in new[] { "hold", "settle", "void" })
            {
                foreach (var point in Enum.GetValues<LedgerFaultPoint>())
                {
                    cases.Add(what, point);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(EveryTransactionAtEveryFaultPoint))]
    public async Task A_session_killed_at_any_point_of_a_rounds_transaction_leaves_nothing_of_it_and_the_same_request_then_applies_exactly_once(
        string what, LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var round = await world.RoundIdAsync();
        var hold = world.HoldOf(round, table, ann, bob);
        if (what != "hold")
        {
            Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(hold, Ct));
        }

        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = fault.InjectAsync;
        var store = world.AnotherStore(db.App, ledger);

        // What each call answers, as (the kind of its outcome, whether it was a replay, the cause of an "unknown").
        async Task<(string Outcome, bool Replayed, UnknownOutcomeCause? Cause)> SendAsync() => what switch
        {
            "hold" => Told(await store.HoldAsync(hold, Ct)),
            "settle" => Told(await store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct)),
            _ => Told(await store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct)),
        };

        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var rowsBefore = await RowsAsync(db);

        var killed = await SendAsync();

        Assert.True(fault.Fired && terminated, $"The {what} never reached {point}, or its session outlived it.");
        Assert.Equal(
            point == LedgerFaultPoint.BeforeCommit ? ("Unknown", false, UnknownOutcomeCause.CommitUnanswered) : ("Unavailable", false, null),
            killed);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(rowsBefore, await RowsAsync(db));

        var applied = await SendAsync();
        var replayed = await SendAsync();

        Assert.Equal(("Applied", false, null), applied);
        Assert.Equal(("Applied", true, null), replayed);
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(before.Transactions + 1, after.Transactions);
        Assert.Equal(
            what switch
            {
                "hold" => (CardRoundStatus.Playing, 900_000L, 100_000L),
                "settle" => (CardRoundStatus.Settled, 993_000L, 0L),
                _ => (CardRoundStatus.Voided, 1_000_000L, 0L),
            },
            ((await world.RoundAsync(round))!.Status, await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal(what == "void" ? 2L : 0L, await world.CountAsync("game.player_notice"));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    /// <summary>
    /// A fault nobody expected, thrown in the middle of a round's transaction, is not turned into a value: the call
    /// THROWS it — it says only that this call stopped — and nothing of the transaction is there.
    /// </summary>
    [Theory]
    [InlineData("hold")]
    [InlineData("settle")]
    [InlineData("void")]
    public async Task A_fault_nobody_expected_in_a_rounds_transaction_is_thrown_as_it_is_and_nothing_is_written(string what)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var round = await world.RoundIdAsync();
        var hold = world.HoldOf(round, table, ann, bob);
        if (what != "hold")
        {
            Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(hold, Ct));
        }

        var injected = new InvalidOperationException("Injected into the round's transaction.");
        var fault = new OneShotFault(LedgerFaultPoint.AfterEntriesInserted, (_, _) => Task.FromException(injected));
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = fault.InjectAsync;
        var store = world.AnotherStore(db.App, ledger);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var rowsBefore = await RowsAsync(db);

        var thrown = await Record.ExceptionAsync(() => what switch
        {
            "hold" => store.HoldAsync(hold, Ct),
            "settle" => store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct),
            _ => (Task)store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct),
        });

        Assert.Same(injected, thrown);
        Assert.True(fault.Fired);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(rowsBefore, await RowsAsync(db));
    }

    /// <summary>Everything the card tables hold of rounds, as one line: what "nothing was written" is compared on.</summary>
    private static Task<string> RowsAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT concat_ws(' | ',
                   (SELECT coalesce(string_agg(concat_ws(':', id, status, collected, rake, void_reason, ended_at IS NOT NULL), ',' ORDER BY id), 'no round') FROM game.card_round),
                   (SELECT coalesce(string_agg(concat_ws(':', round_id, seat, coalesce(net::text, 'no result')), ',' ORDER BY round_id, seat), 'no seat') FROM game.card_round_seat),
                   (SELECT coalesce(string_agg(concat_ws(':', round_id, applied), ',' ORDER BY round_id), 'no answer') FROM game.card_hold_answer),
                   (SELECT count(*) FROM game.player_notice),
                   (SELECT count(*) FROM game.card_table WHERE status = 1),
                   (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL))
        """);

    private static (string Outcome, bool Replayed, UnknownOutcomeCause? Cause) Told<TDone, TRefusal>(MoneyOutcome<TDone, TRefusal> outcome) => outcome switch
    {
        MoneyOutcome<TDone, TRefusal>.Applied applied => ("Applied", applied.Replayed, null),
        MoneyOutcome<TDone, TRefusal>.Unknown unknown => ("Unknown", false, unknown.Cause),
        MoneyOutcome<TDone, TRefusal>.Unavailable => ("Unavailable", false, null),
        _ => (outcome.GetType().Name + " " + outcome, false, null),
    };
}
