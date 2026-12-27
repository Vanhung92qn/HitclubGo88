using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The balance reader (docs/THIET-KE-P4.md §4.3, §4.6): the asks that wait together read in one statement, an ask on an idle
/// reader read at once, two reads in flight at most with a permit each — and, before all, never an answer older than its
/// ask. The ledger is replaced by one the test holds: each read is recorded as it STARTS, with what the ledger held then
/// (a statement's snapshot), and answers when the test lets it. Every interleaving is set up, not hoped for; the clock
/// moves only when a test moves it.
/// </summary>
public sealed class BalanceReaderTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>The balances' lanes: every test of "every lane" follows the reader's own number.</summary>
    private const int Lanes = BalanceReader.ReadsInFlight;

    /// <summary>What a lane gives one statement before it leaves it behind.</summary>
    private static readonly TimeSpan ReadBudget = CoalescedRead.Budget;

    /// <summary>Commands the balances' reader may have left behind at once.</summary>
    private const int LeftAtMost = CoalescedRead.LeftBehindALane * Lanes;

    /// <summary>The line of a read of one player that a lane waited for, and that ended without an answer.</summary>
    private const string NotReadInTime =
        "Balances of 1 key(s) not read: the database is unavailable (no answer within the database budget); their asks go unanswered";

    /// <summary>The line of asks that waited out their budget with no failed read to say so.</summary>
    private static string WentUnanswered(int asks) =>
        $"Balances: {asks} ask(s) went unanswered since the last line like this one: each waited out the database budget before a read answered it";

    /// <summary>The line of reads left behind at a read's budget.</summary>
    private static string LeftBehind(int reads, int keys) =>
        $"Balances: {reads} read(s) of {keys} key(s) did not come back within {ReadBudget.TotalMilliseconds:0} ms since the last line like this one: "
        + "each is left behind with its place at the database door, and its asks go in the next read";

    /// <summary>The line of commands left behind that came back with a failure other than the database being away.</summary>
    private static string LeftBehindFailed(int reads) =>
        $"Balances: {reads} read(s) left behind at a read's budget came back failed, for a reason other than the database being unavailable, "
        + "since the last line like this one: nobody waited for them — their asks went in the next read";

    /// <summary>What the driver ends a command with when it gives it up, on a connection dead without a reset.</summary>
    private static NpgsqlException GaveUp() => new("Exception while reading from stream", new TimeoutException());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ask_that_finds_a_read_free_is_read_at_once_alone_with_no_window_to_wait_out()
    {
        await using var h = await Harness.StartedAsync();

        var ask = h.Reader.AskAsync(7, Ct);

        // The clock never moved: no timer stands between an ask and its read.
        var read = await h.Ledger.ReadAsync(0);
        Assert.Equal([7L], read.Players);
        read.Release();
        Assert.Equal(new PlayerBalances(7, Gold: 1_000, GoldSeq: 1, Safe: 0, SafeSeq: 0), await ask.WaitAsync(Patience, Ct));
        Assert.Single(h.Ledger.Reads);
    }

    [Fact]
    public async Task Asks_that_arrive_while_every_read_is_in_flight_go_together_in_one_statement_of_the_next_read()
    {
        await using var h = await Harness.StartedAsync();
        var (first, firstReads) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);

        // Every read in flight: the lobbies that ask now — a new round — wait together.
        var herd = Enumerable.Range(Lanes + 1, 500).Select(player => h.Reader.AskAsync(player, Ct)).ToList();
        firstReads[0].Release();

        var next = await h.Ledger.ReadAsync(Lanes);
        Assert.Equal(Enumerable.Range(Lanes + 1, 500).Select(player => (long)player), next.Players);
        foreach (var read in firstReads)
        {
            read.Release();
        }

        next.Release();
        var answers = await Task.WhenAll(first.Concat(herd)).WaitAsync(Patience, Ct);
        Assert.Equal(Enumerable.Range(1, Lanes + 500).Select(player => (long)player), answers.Select(balances => balances.PlayerId));
        // A lane's worth of single asks and 500 more, one statement more than lanes — and a number that shows it: one
        // player a read is one read an ask.
        Assert.Equal(Lanes + 1, h.Ledger.Reads.Count);
        await CountedAsync(h.Numbers, asks: Lanes + 500);
        Assert.Equal([.. Enumerable.Repeat(1.0, Lanes), 500.0], h.Numbers.Values("realtime.balance.read.players"));
        Assert.Equal(Lanes + 500, h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered));
        // Each ask timed from the moment it was made — on the clock the test holds still.
        Assert.Equal(Enumerable.Repeat(0.0, Lanes + 500), h.Numbers.Values("realtime.balance.ask.duration"));
    }

    [Fact]
    public async Task Four_reads_are_in_flight_at_most_each_of_a_thousand_players_at_most_on_one_permit_each()
    {
        // Pinned by hand: the two numbers the balances' share of the door is reasoned from (BalanceReader's remarks).
        Assert.Equal((4, 1_000), (BalanceReader.ReadsInFlight, BalanceReader.PlayersPerRead));
        await using var h = Harness.NotStarted();
        // Queued before the reader starts: each of its loops takes what waits as it starts, with nothing left to chance.
        var asks = Enumerable.Range(1, 4_500).Select(player => h.Reader.AskAsync(player, Ct)).ToList();

        await h.Reader.StartAsync(Ct);

        // 4 reads of 1,000 players, 4 of the door's 24 permits for 4,000 asks, 500 left waiting.
        Assert.Equal([1_000, 1_000, 1_000, 1_000], h.Ledger.Reads.Select(read => read.Players.Count));
        Assert.Equal(4, h.Gate.InUse);
        for (var lane = 0; lane < 4; lane++)
        {
            Assert.Equal(Enumerable.Range((lane * 1_000) + 1, 1_000).Select(player => (long)player), h.Ledger.Reads[lane].Players);
        }

        h.Ledger.Reads[0].Release();
        var fifth = await h.Ledger.ReadAsync(4);
        Assert.Equal(Enumerable.Range(4_001, 500).Select(player => (long)player), fifth.Players);
        Assert.Equal(4, h.Ledger.MostInFlight);
        foreach (var read in h.Ledger.Reads)
        {
            read.Release();
        }

        var answers = await Task.WhenAll(asks).WaitAsync(Patience, Ct);
        Assert.Equal(Enumerable.Range(1, 4_500).Select(player => (long)player), answers.Select(balances => balances.PlayerId));
        Assert.Equal(0, h.Gate.InUse);
    }

    /// <summary>
    /// An ask that finds a lane idle is on its way to the database when the call that made it returns: the lane takes
    /// it on the asker's own thread. Woken through the thread pool, the lane started behind everything the pool had
    /// queued — at a herd, the herd's own frames (measured in the benchmark's regime of a herd).
    /// </summary>
    [Fact]
    public async Task An_ask_that_finds_a_lane_idle_has_its_statement_sent_before_the_ask_returns_to_its_caller()
    {
        await using var h = await Harness.StartedAsync();

        var ask = h.Reader.AskAsync(7, Ct);

        // No await between the two lines above and this one: nothing but the asker's own thread can have started it.
        var read = Assert.Single(h.Ledger.Reads);
        Assert.Equal([7L], read.Players);
        read.Release();
        Assert.Equal(7, (await ask.WaitAsync(Patience, Ct)).PlayerId);
    }

    /// <summary>
    /// The rule the reader exists under (docs/THIET-KE-P4.md §4.6): a player who just bet is never shown the balance of
    /// before its bet. The bet commits while a read of that very player is in flight; the ask that follows the commit
    /// must wait for a read that starts after it — joined to the one in flight, it would be answered 1,000.
    /// </summary>
    [Fact]
    public async Task An_ask_made_while_a_read_of_its_player_is_in_flight_is_answered_by_a_read_that_started_after_it()
    {
        await using var h = await Harness.StartedAsync();
        // Every other lane is busy: an ask that comes now waits.
        var others = new List<Task<PlayerBalances>>();
        for (var lane = 0; lane < Lanes - 1; lane++)
        {
            others.Add(h.Reader.AskAsync(90 + lane, Ct));
            await h.Ledger.ReadAsync(lane);
        }

        var before = h.Reader.AskAsync(7, Ct);
        var inFlight = await h.Ledger.ReadAsync(Lanes - 1);

        h.Ledger.Hold(new PlayerBalances(7, Gold: 400, GoldSeq: 2, Safe: 0, SafeSeq: 0));
        var after = h.Reader.AskAsync(7, Ct);
        inFlight.Release();

        Assert.Equal(1_000, (await before.WaitAsync(Patience, Ct)).Gold);
        var fresh = await h.Ledger.ReadAsync(Lanes);
        Assert.Equal([7L], fresh.Players);
        fresh.Release();
        Assert.Equal(new PlayerBalances(7, Gold: 400, GoldSeq: 2, Safe: 0, SafeSeq: 0), await after.WaitAsync(Patience, Ct));
        for (var lane = 0; lane < Lanes - 1; lane++)
        {
            h.Ledger.Reads[lane].Release();
        }

        await Task.WhenAll(others).WaitAsync(Patience, Ct);
    }

    [Fact]
    public async Task Two_asks_for_one_player_that_wait_together_are_one_key_of_the_statement_and_both_are_answered()
    {
        await using var h = Harness.NotStarted();
        h.Ledger.Free = true;
        // Two tabs of player 5, and player 6.
        var asks = new[] { h.Reader.AskAsync(5, Ct), h.Reader.AskAsync(6, Ct), h.Reader.AskAsync(5, Ct) };
        // Each ask holds a timer for its budget while it waits.
        Assert.Equal(3, h.Timers.Live);

        await h.Reader.StartAsync(Ct);

        Assert.Equal([5L, 6L, 5L], (await Task.WhenAll(asks).WaitAsync(Patience, Ct)).Select(balances => balances.PlayerId));
        Assert.Equal([5L, 6L], Assert.Single(h.Ledger.Reads).Players);
        // Answered, none of them leaves a timer behind — nor does the read, for its budget at the door and for its lane's.
        Assert.Equal((5, 0), (h.Timers.Made, h.Timers.Live));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_that_fails_fails_its_own_asks_with_its_failure_and_no_other_and_is_told_once(bool unavailable)
    {
        await using var h = Harness.NotStarted();
        var failed = new[] { h.Reader.AskAsync(1, Ct), h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };
        await h.Reader.StartAsync(Ct);
        var spared = h.Reader.AskAsync(4, Ct);
        var sparedRead = await h.Ledger.ReadAsync(1);
        Exception failure = unavailable
            ? new NpgsqlException("Failed to connect to 10.0.0.2:5432", new SocketException((int)SocketError.ConnectionRefused))
            : new PostgresException("relation \"ledger.account\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);

        h.Ledger.Reads[0].Fail(failure);
        sparedRead.Release();

        foreach (var ask in failed)
        {
            // The read's own failure, so that a caller tells a database that is away from one that is broken as before.
            var thrown = await Assert.ThrowsAnyAsync<NpgsqlException>(() => ask.WaitAsync(Patience, Ct));
            Assert.Same(failure, thrown);
            Assert.Equal(unavailable, DatabaseWork.IsTransient(thrown));
        }

        Assert.Equal(4, (await spared.WaitAsync(Patience, Ct)).PlayerId);
        // One line for the read — not one for each of its three asks: a storm of them buried the real errors (review round 5).
        // It is written AFTER the asks have their failure, and they are counted after it is set: both are waited for.
        var told = unavailable
            ? "Balances of 3 key(s) not read: the database is unavailable (NpgsqlException: Failed to connect to 10.0.0.2:5432 (SocketException: "
            : "Balances of 3 key(s) not read, for a reason other than the database being unavailable; their asks go unanswered";
        await h.Log.WaitForAsync(written => written.StartsWith(told, StringComparison.Ordinal));
        await CountedAsync(h.Numbers, asks: 4);
        var (level, line) = Assert.Single(h.Log.Written);
        Assert.Equal(unavailable ? LogLevel.Warning : LogLevel.Error, level);
        Assert.StartsWith(told, line, StringComparison.Ordinal);
        Assert.Equal(3, h.Numbers.Sum("realtime.balance.asks", AskOutcome.Failed));
        Assert.Equal(1, h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered));
    }

    [Fact]
    public async Task An_ask_cancelled_while_its_read_is_in_flight_ends_at_once_and_the_read_goes_on_for_the_others()
    {
        await using var h = Harness.NotStarted();
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var gone = h.Reader.AskAsync(1, closing.Token);
        var others = new[] { h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };
        await h.Reader.StartAsync(Ct);
        var read = Assert.Single(h.Ledger.Reads);

        // Its socket closed.
        await closing.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone.WaitAsync(Patience, Ct));
        Assert.False(read.Token.IsCancellationRequested, "one ask's end cancelled the read of the others");
        read.Release();
        Assert.Equal([2L, 3L], (await Task.WhenAll(others).WaitAsync(Patience, Ct)).Select(balances => balances.PlayerId));
    }

    [Fact]
    public async Task An_ask_given_up_before_a_read_took_it_costs_no_read()
    {
        await using var h = await Harness.StartedAsync();
        var (first, firstReads) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var gone = h.Reader.AskAsync(300, closing.Token);
        var waiting = h.Reader.AskAsync(400, Ct);

        await closing.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone.WaitAsync(Patience, Ct));
        firstReads[0].Release();

        // The next read passes it: nobody waits for player 300 any more.
        var next = await h.Ledger.ReadAsync(Lanes);
        Assert.Equal([400L], next.Players);
        foreach (var read in firstReads)
        {
            read.Release();
        }

        next.Release();
        await Task.WhenAll(first.Append(waiting)).WaitAsync(Patience, Ct);
        // Its socket ended: no ask of anybody went unanswered, and no line says one did.
        Assert.Empty(h.Log.Written);
    }

    /// <summary>
    /// An ask whose every statement hangs is read again each read's budget — and ends at ITS OWN budget, as a database that
    /// did not answer, as it did when one statement held it for all of it: however many statements carried it, it never
    /// outlives its five seconds, and it is counted and timed once.
    /// </summary>
    [Fact]
    public async Task An_ask_whose_every_statement_hangs_is_read_again_each_reads_budget_and_ends_at_its_own_budget_counted_once()
    {
        await using var h = await Harness.StartedAsync();
        var ask = h.Reader.AskAsync(1, Ct);
        var first = await h.Ledger.ReadAsync(0);

        // A statement each read's budget, of the same ask alone: the fifth is sent a read's budget before the ask's own ends.
        var statements = (int)(DatabaseWork.DatabaseBudget / ReadBudget);
        for (var sent = 1; sent < statements; sent++)
        {
            h.Clock.Advance(ReadBudget);
            Assert.Equal([1L], (await h.Ledger.ReadAsync(sent)).Players);
            Assert.False(ask.IsCompleted, $"the ask ended {sent} read budget(s) after it was made");
        }

        h.Clock.Advance(ReadBudget);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        Assert.True(DatabaseWork.IsTransient(thrown));
        Assert.Equal("no answer within the database budget", DatabaseWork.Describe(thrown));
        // Each statement is still cut by its own budget at the door: the first, five seconds after it was sent.
        Assert.True(first.Token.IsCancellationRequested, "the first statement outlived its budget at the door");
        // The ask is not read a sixth time: its lane found it ended, and said so — one line for the reads left behind (the
        // first; the others are held back for the next), one for the ask.
        await h.Log.WaitForAsync(WentUnanswered(1));
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1)), (LogLevel.Warning, WentUnanswered(1))], h.Log.Written);
        Assert.Equal(statements, h.Ledger.Reads.Count);
        // Counted once, timed once: its budget.
        await CountedAsync(h.Numbers, asks: 1);
        Assert.Equal((1.0, 1.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Late)));
        Assert.Equal([DatabaseWork.DatabaseBudget.TotalMilliseconds], h.Numbers.Values("realtime.balance.ask.duration"));
        Assert.Equal(statements, h.Numbers.Sum("realtime.balance.reads.left"));
    }

    /// <summary>
    /// The review's B-1 and B2-1. A connection dead without a reset never answers, and never hears the cancellation of its
    /// budget: the driver gives such a command up 8 s after it started (45 s before the statements were bounded). It costs
    /// its lane a read's budget and its ask that time, no more: the command is left behind with its permit, and the ask it
    /// carried goes in the lane's next statement — while the other lanes serve as if nothing had happened.
    /// </summary>
    [Fact]
    public async Task A_read_that_does_not_come_back_is_left_behind_at_a_reads_budget_and_its_ask_goes_in_its_lanes_next_statement()
    {
        await using var h = await Harness.StartedAsync();
        h.Ledger.Deaf = true;
        var carried = h.Reader.AskAsync(1, Ct);
        var dead = await h.Ledger.ReadAsync(0);
        h.Ledger.Deaf = false;
        // Another lane, in the same instant, on a connection that lives: served at once.
        var beside = h.Reader.AskAsync(2, Ct);
        (await h.Ledger.ReadAsync(1)).Release();
        Assert.Equal(2, (await beside.WaitAsync(Patience, Ct)).PlayerId);

        h.Clock.Advance(ReadBudget);

        // The lane is handed back with the ask it carried: read again, while the command is still out.
        var again = await h.Ledger.ReadAsync(2);
        Assert.Equal([1L], again.Players);
        Assert.False(dead.Released.IsCompleted);
        Assert.False(carried.IsCompleted);
        // Every command holds a permit of its own: the one left behind, and the statement that goes on.
        Assert.Equal((1, 2), (h.Reader.LeftBehind, h.Gate.InUse));
        again.Release();
        Assert.Equal(1, (await carried.WaitAsync(Patience, Ct)).PlayerId);
        // Told once, as a read left behind: nobody went unanswered.
        await CountedAsync(h.Numbers, asks: 2);
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);
        Assert.Equal((2.0, 2.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered)));
        // The ask that met the dead connection waited a read's budget; the other, nothing.
        Assert.Equal([0.0, ReadBudget.TotalMilliseconds], h.Numbers.Values("realtime.balance.ask.duration"));
        Assert.Equal(1, h.Numbers.Sum("realtime.balance.reads.left"));

        // The driver gives the command up at last: its permit comes back, and nothing more is said of it — no ask is its.
        dead.Fail(GaveUp());
        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
        Assert.Single(h.Log.Written);
        Assert.Equal(2, h.Numbers.Sum("realtime.balance.asks"));
    }

    /// <summary>
    /// A command left behind fails nobody when it comes back with a failure: its asks are another statement's by then. When
    /// the driver gave it up, or its own budget cancelled it, the line of the reads left behind has said all there is.
    /// But a failure that is NOT the database being away — what it holds is broken, a table is missing — and that took
    /// longer than a read's budget to come would be told by nothing: a broken read hid behind its own slowness, its asks
    /// answered by luck or ending "late", as if the database were merely slow. It is told: an Error, once in ten seconds,
    /// with the number since the last.
    /// </summary>
    [Fact]
    public async Task A_command_left_behind_that_fails_for_a_reason_other_than_the_database_being_away_is_told_and_fails_nobody()
    {
        await using var h = await Harness.StartedAsync();
        var broken = new InvalidOperationException("what the database holds is broken");
        // Three asks, a lane each, each on a statement that takes longer than a read's budget; those after them answer.
        h.Ledger.HangFirst = 3;
        h.Ledger.Free = true;
        var asks = Enumerable.Range(1, 3).Select(player => h.Reader.AskAsync(player, Ct)).ToList();
        await h.Ledger.ReadAsync(2);

        h.Clock.Advance(ReadBudget);

        // Each is read again and answered: nobody waits for the three commands left behind.
        Assert.Equal([1L, 2L, 3L], (await Task.WhenAll(asks).WaitAsync(Patience, Ct)).Select(balances => balances.PlayerId));
        Assert.Equal(3, h.Reader.LeftBehind);
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);

        // One comes back as the driver gives it up: nothing more is said of it.
        h.Ledger.Reads[0].Fail(GaveUp());
        await EventuallyAsync(() => h.Reader.LeftBehind == 2);
        Assert.Single(h.Log.Written);
        // One with a failure that is not the database being away: an Error, though it fails nobody.
        h.Ledger.Reads[1].Fail(broken);
        await h.Log.WaitForAsync(LeftBehindFailed(1));
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1)), (LogLevel.Error, LeftBehindFailed(1))], h.Log.Written);
        // The next, within the ten seconds: held back …
        h.Ledger.Reads[2].Fail(broken);
        await EventuallyAsync(() => h.Reader.LeftBehind == 0);
        Assert.Equal(2, h.Log.Written.Count);
        await CountedAsync(h.Numbers, asks: 3);
        Assert.Equal((3.0, 3.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered)));

        // … and counted in the line of the one after it, ten seconds on. That one fails while the ask it carried still
        // has no answer — the statement its lane sent next is on its way: the ask is that statement's, and not failed.
        h.Clock.Advance(TimeSpan.FromSeconds(10));
        h.Ledger.HangFirst = h.Ledger.Reads.Count + 1;
        h.Ledger.Free = false;
        var later = h.Reader.AskAsync(9, Ct);
        var slow = await h.Ledger.ReadAsync(h.Ledger.HangFirst - 1);
        h.Clock.Advance(ReadBudget);
        var next = await h.Ledger.ReadAsync(h.Ledger.HangFirst);
        slow.Fail(broken);
        await h.Log.WaitForAsync(LeftBehindFailed(2));
        await EventuallyAsync(() => h.Reader.LeftBehind == 0);
        Assert.False(later.IsCompleted);
        Assert.Equal(
            [
                (LogLevel.Warning, LeftBehind(1, 1)), (LogLevel.Error, LeftBehindFailed(1)), (LogLevel.Warning, LeftBehind(3, 3)),
                (LogLevel.Error, LeftBehindFailed(2)),
            ],
            h.Log.Written);
        next.Release();
        Assert.Equal(9, (await later.WaitAsync(Patience, Ct)).PlayerId);
        await CountedAsync(h.Numbers, asks: 4);
        Assert.Equal((4.0, 4.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered)));
    }

    /// <summary>
    /// The review's B2-1, the half of B-1 its patch did not answer: a lane handed back at an ask's own budget finds no ask
    /// of that herd alive — four connections dead without a reset were every ask's failure, for a budget every four of
    /// them, where a read an ask lost one ask a dead connection. Here every lane draws a connection that never answers,
    /// and so does each lane's next read; the driver gives a command up 8 s after it started. A herd of 100 asks is made
    /// in the same instant as the first reads. Not one may fail: a statement that hangs costs its lane a read's budget,
    /// and its asks nothing but that time.
    /// </summary>
    [Fact]
    public async Task A_herd_that_meets_a_dead_connection_on_every_lane_and_on_each_lanes_next_read_is_answered_within_its_budget()
    {
        await using var h = await Harness.StartedAsync();
        // The first read of every lane hangs, and the next of every lane: the connections drawn after those live.
        h.Ledger.HangFirst = 2 * Lanes;
        h.Ledger.Free = true;
        // The herd, in one instant: its first asks find the lanes idle and go alone — onto the dead connections.
        var herd = Enumerable.Range(1, 100).Select(player => h.Reader.AskAsync(player, Ct)).ToList();
        await h.Ledger.ReadAsync(Lanes - 1);
        Assert.Equal(Lanes, h.Ledger.Reads.Count);

        // A read's budget later each lane has left its command behind and reads again — the herd with it — on a connection as
        // dead as the first.
        h.Clock.Advance(ReadBudget);
        await EventuallyAsync(() => h.Ledger.Reads.Count == 2 * Lanes);
        // Another, and the connections drawn live: the herd is answered.
        h.Clock.Advance(ReadBudget);
        await CountedAsync(h.Numbers, asks: 100);
        var waited = h.Numbers.Values("realtime.balance.ask.duration");
        var (left, permits) = (h.Reader.LeftBehind, h.Gate.InUse);
        // Whatever has no answer by now gets none: the rest of an ask's budget.
        h.Clock.Advance(DatabaseWork.DatabaseBudget);

        var answers = await Task.WhenAll(herd.Select(async ask =>
        {
            try
            {
                return (await ask.WaitAsync(Patience, Ct)).PlayerId;
            }
            catch (OperationCanceledException)
            {
                return -1L;
            }
        }));
        Assert.True(answers.All(answer => answer > 0), $"{answers.Count(answer => answer < 0)} of {answers.Length} asks of the herd failed");
        Assert.Equal(Enumerable.Range(1, 100).Select(player => (long)player), answers);
        Assert.Equal(
            (100.0, 0.0, 0.0),
            (h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Failed),
                h.Numbers.Sum("realtime.balance.asks", AskOutcome.Late)));
        // Two reads' budgets after it asked, each: inside its own.
        Assert.Equal(Enumerable.Repeat(2 * ReadBudget.TotalMilliseconds, 100), waited);
        Assert.True(2 * ReadBudget < DatabaseWork.DatabaseBudget);
        // The statements that hung were out then, each with its permit of the door and nothing else of the reader's.
        Assert.Equal((2 * Lanes, 2 * Lanes), (left, permits));

        // The driver gives each command up 8 s after it started (main's bounded statements): the permits come back, and no
        // ask hears of it.
        var gaveUp = new NpgsqlException("Exception while reading from stream", new TimeoutException());
        foreach (var read in h.Ledger.Reads.Take(2 * Lanes))
        {
            read.Fail(gaveUp);
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
        Assert.Equal(100, h.Numbers.Sum("realtime.balance.asks"));
        // One line, of the first read left behind: the seven after it are held back for the next. Nothing else was said.
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);
        Assert.Equal(2 * Lanes, h.Numbers.Sum("realtime.balance.reads.left"));
    }

    /// <summary>
    /// The same on every lane at once — a network event kills the pool's idle connections together — with an ask that waits
    /// behind them all, made in the same instant: the clock has not moved. A read's budget later every lane reads again,
    /// and that ask with one of them; nobody is failed.
    /// </summary>
    [Fact]
    public async Task With_a_read_that_does_not_come_back_on_every_lane_an_ask_that_waits_is_served_a_reads_budget_later_and_so_are_theirs()
    {
        await using var h = await Harness.StartedAsync();
        h.Ledger.Deaf = true;
        var (stuck, hung) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        h.Ledger.Deaf = false;
        var waiting = h.Reader.AskAsync(100, Ct);

        h.Clock.Advance(ReadBudget);

        // Each lane with the ask it carried; the one that waited with the first lane back.
        await EventuallyAsync(() => h.Ledger.Reads.Count == 2 * Lanes);
        var again = h.Ledger.Reads.Skip(Lanes).ToList();
        Assert.Equal(Lanes, again.Count);
        Assert.Equal(Enumerable.Range(1, Lanes).Select(player => (long)player).Append(100L), again.SelectMany(read => read.Players).Order());
        Assert.Equal((Lanes, 2 * Lanes), (h.Reader.LeftBehind, h.Gate.InUse));
        foreach (var read in again)
        {
            read.Release();
        }

        Assert.Equal(
            Enumerable.Range(1, Lanes).Select(player => (long)player).Append(100L),
            (await Task.WhenAll(stuck.Append(waiting)).WaitAsync(Patience, Ct)).Select(balances => balances.PlayerId));
        await CountedAsync(h.Numbers, asks: Lanes + 1);
        Assert.Equal(Enumerable.Repeat(ReadBudget.TotalMilliseconds, Lanes + 1), h.Numbers.Values("realtime.balance.ask.duration"));
        // One line for the reads left behind — the first, the others held back for the next: one a read buried the rest.
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);
        foreach (var read in hung)
        {
            read.Fail(GaveUp());
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
        Assert.Single(h.Log.Written);
    }

    /// <summary>
    /// Freshness, with an ask read again (review B2-1, i). Two statements carry such an ask, both sent after it was made:
    /// the first one back answers it, once — whichever it is. An ask made SINCE the first statement was sent is in the
    /// later one alone: what the earlier statement brings back never reaches it, though it comes back first and names the
    /// same player — here with the balance of before that player's bet.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ask_read_again_takes_the_first_statement_back_once_and_an_ask_made_since_only_the_later_statement(bool earlierBackFirst)
    {
        await using var h = await Harness.StartedAsync();
        // Every lane in a statement, player 1's among them: sent while the ledger holds 1,000 for each.
        var (asked, earlier) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        // Player 1 bets; then another of its zones asks — after the bet, so nothing read before it may answer.
        var afterTheBet = new PlayerBalances(1, Gold: 900, GoldSeq: 2, Safe: 0, SafeSeq: 0);
        h.Ledger.Hold(afterTheBet);
        var since = h.Reader.AskAsync(1, Ct);

        // A read's budget later every lane has left its statement and reads again: player 1 is read again, for both asks.
        h.Clock.Advance(ReadBudget);
        await EventuallyAsync(() => h.Ledger.Reads.Count == 2 * Lanes);
        var later = h.Ledger.Reads.Skip(Lanes).ToList();
        Assert.Equal(Lanes, later.Count);
        Assert.Equal(Lanes, h.Reader.LeftBehind);

        var beforeTheBet = new PlayerBalances(1, Gold: 1_000, GoldSeq: 1, Safe: 0, SafeSeq: 0);
        if (earlierBackFirst)
        {
            // The earlier statements come back first, every one — slow, not dead — with what they read before the bet.
            foreach (var read in earlier)
            {
                read.Release();
            }

            // The ask each was built from takes it: it was sent after that ask was made.
            Assert.Equal(beforeTheBet, await asked[0].WaitAsync(Patience, Ct));
            await Task.WhenAll(asked).WaitAsync(Patience, Ct);
            // The ask made since was in none of them, whichever lane carries it now: once those commands are done with, it
            // still waits — not answered with the balance of before the bet, and not failed as a key a statement left out.
            await EventuallyAsync(() => h.Reader.LeftBehind == 0);
            Assert.Equal(0, h.Reader.LeftBehind);
            Assert.False(since.IsCompleted, "an ask was ended by a statement sent before it was made");
        }

        foreach (var read in later)
        {
            read.Release();
        }

        // The later statements read after the bet.
        Assert.Equal(afterTheBet, await since.WaitAsync(Patience, Ct));
        Assert.Equal(earlierBackFirst ? beforeTheBet : afterTheBet, await asked[0].WaitAsync(Patience, Ct));
        foreach (var read in earlier)
        {
            read.Release();
        }

        // Every command is back and done with: what the earlier statements brought changed no answer, and each ask was
        // answered once.
        await EventuallyAsync(() => h.Reader.LeftBehind == 0);
        Assert.Equal(0, h.Reader.LeftBehind);
        Assert.Equal(earlierBackFirst ? beforeTheBet : afterTheBet, await asked[0]);
        Assert.Equal(afterTheBet, await since);
        await Task.WhenAll(asked).WaitAsync(Patience, Ct);
        await CountedAsync(h.Numbers, asks: Lanes + 1);
        Assert.Equal((Lanes + 1.0, Lanes + 1.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered)));
        Assert.Equal(Lanes + 1, h.Numbers.Values("realtime.balance.ask.duration").Count);
    }

    /// <summary>
    /// Why a command left behind may still answer. A database that answers each statement in two seconds answers its
    /// asks in two seconds — as it did when a statement had all of an ask's budget. Were the result of a statement left
    /// behind dropped, every statement would be left at one second and its successor at two: nobody would be answered
    /// by a database that works.
    /// </summary>
    [Fact]
    public async Task A_statement_slower_than_a_reads_budget_that_does_come_back_answers_its_asks()
    {
        await using var h = await Harness.StartedAsync();
        var ask = h.Reader.AskAsync(1, Ct);
        var first = await h.Ledger.ReadAsync(0);
        h.Clock.Advance(ReadBudget);
        await h.Ledger.ReadAsync(1);
        h.Clock.Advance(ReadBudget);
        await h.Ledger.ReadAsync(2);
        Assert.False(ask.IsCompleted);

        // Two seconds after it was sent, the first statement comes back.
        first.Release();

        Assert.Equal(1, (await ask.WaitAsync(Patience, Ct)).PlayerId);
        await CountedAsync(h.Numbers, asks: 1);
        Assert.Equal([2 * ReadBudget.TotalMilliseconds], h.Numbers.Values("realtime.balance.ask.duration"));
        Assert.Equal(1, h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered));
        // The statements sent since find nobody to answer: nothing more is counted, and no ask went unanswered.
        foreach (var read in h.Ledger.Reads)
        {
            read.Release();
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal(1, h.Numbers.Sum("realtime.balance.asks"));
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);
    }

    /// <summary>
    /// Two commands may be left behind for each lane, no more: each holds a permit of the door, and the reader's share of
    /// it stays bounded — three permits a lane at the very worst. Past that a lane waits for its statement, as every lane
    /// did before any was left; the asks it carries, and an ask that waits behind such lanes, end at their own budgets as
    /// a query that timed out — each counted and timed once, whatever carried it — and are not read again.
    /// </summary>
    [Fact]
    public async Task No_more_commands_are_left_behind_than_two_for_each_lane_past_that_a_lane_waits_for_its_statement()
    {
        await using var h = await Harness.StartedAsync();
        var (carried, statements) = await EveryLaneOutOfRoomAsync(h, firstPlayer: 1, firstRead: 0);
        var queued = h.Reader.AskAsync(500, Ct);

        // The budget of the asks the lanes carry — the lanes wait, a read's budget into their third statements — and then
        // that of the ask in the queue, made two read budgets after them.
        h.Clock.Advance(DatabaseWork.DatabaseBudget - (CoalescedRead.LeftBehindALane * ReadBudget));
        foreach (var ask in carried)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        await CountedAsync(h.Numbers, asks: Lanes);
        h.Clock.Advance(CoalescedRead.LeftBehindALane * ReadBudget);

        // The wait counts against the budget, in the queue as at the door (docs/THIET-KE-P4.md §4.3): no read of its own ran.
        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(Patience, Ct));
        Assert.True(DatabaseWork.IsTransient(thrown));
        Assert.Equal("no answer within the database budget", DatabaseWork.Describe(thrown));

        // Three statements a lane, and not one more: two left behind, one waited for — each on its own permit.
        Assert.Equal((CoalescedRead.LeftBehindALane + 1) * Lanes, h.Ledger.Reads.Count);
        Assert.Equal((LeftAtMost, LeftAtMost + Lanes), (h.Reader.LeftBehind, h.Gate.InUse));
        Assert.Equal(CoalescedRead.PermitsAtWorst(Lanes), h.Gate.InUse);
        // Counted and timed — the budget, which each waited out, once: the asks carried by three statements as the one that
        // was in none.
        await CountedAsync(h.Numbers, asks: Lanes + 1);
        Assert.Equal((Lanes + 1.0, Lanes + 1.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Late)));
        Assert.Equal(Enumerable.Repeat(DatabaseWork.DatabaseBudget.TotalMilliseconds, Lanes + 1), h.Numbers.Values("realtime.balance.ask.duration"));
        // Told so far: the reads left behind, in one line. Nothing yet of the asks — no lane has passed one, and no
        // statement came back.
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);

        // A statement a lane waited for comes back at last, with what it read: its ask had ended inside it, and is told
        // (review B2-4). The lane takes what waits; the ask given up in the queue is passed by — the next read is of the
        // next ask alone.
        h.Ledger.Deaf = false;
        var later = h.Reader.AskAsync(900, Ct);
        statements[LeftAtMost].Release();
        var next = await h.Ledger.ReadAsync(statements.Count);
        Assert.Equal([900L], next.Players);
        next.Release();
        Assert.Equal(900, (await later.WaitAsync(Patience, Ct)).PlayerId);
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1)), (LogLevel.Warning, WentUnanswered(1))], h.Log.Written);
        await CountedAsync(h.Numbers, asks: Lanes + 2);
        Assert.Equal(Lanes + 2, h.Numbers.Sum("realtime.balance.asks"));
    }

    /// <summary>
    /// The review's B2-4: an ask that ends "late" INSIDE a statement that then comes back wrote no line — no read failed,
    /// and no lane passed it in the queue: lanes that take seconds a read said nothing at Warning while their asks went
    /// unanswered. It is told by the same line, and once: here three statements carried each ask, and all come back.
    /// </summary>
    [Fact]
    public async Task An_ask_that_ends_inside_a_statement_that_then_comes_back_is_told_by_the_line_once_whatever_carried_it()
    {
        await using var h = await Harness.StartedAsync();
        var (carried, statements) = await EveryLaneOutOfRoomAsync(h, firstPlayer: 1, firstRead: 0);
        h.Clock.Advance(DatabaseWork.DatabaseBudget);
        foreach (var ask in carried)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        // Nothing told of them yet: no statement came back, and no lane passed an ask.
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);

        // One of the statements a lane waits for comes back, with what it read: its ask had ended inside it — told.
        statements[LeftAtMost].Release();
        await h.Log.WaitForAsync(WentUnanswered(1));
        // Every other statement comes back as well, three for each ask — to its lane, or left behind: the three asks not
        // told yet are counted, once each, and held back for the next line.
        foreach (var read in statements)
        {
            read.Release();
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));

        // Ten seconds on one more ask goes unanswered — every statement of it hangs: the line says four, the three held
        // back and this one. An ask told once for each statement that carried it would make it ten.
        h.Clock.Advance(TimeSpan.FromSeconds(10));
        var one = h.Reader.AskAsync(50, Ct);
        for (var sent = 0; sent < (int)(DatabaseWork.DatabaseBudget / ReadBudget); sent++)
        {
            Assert.Equal([50L], (await h.Ledger.ReadAsync(statements.Count + sent)).Players);
            h.Clock.Advance(ReadBudget);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one.WaitAsync(Patience, Ct));
        await h.Log.WaitForAsync(WentUnanswered(4));
        Assert.Equal(
            [WentUnanswered(1), WentUnanswered(4)],
            h.Log.Written.Select(line => line.Message).Where(line => line.Contains("went unanswered", StringComparison.Ordinal)));
        Assert.All(h.Log.Written, line => Assert.Equal(LogLevel.Warning, line.Level));
        // Each ask counted once in the numbers too: late.
        await CountedAsync(h.Numbers, asks: Lanes + 1);
        Assert.Equal((Lanes + 1.0, Lanes + 1.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Late)));
    }

    /// <summary>
    /// The readers' share of the database door, as the door's own text gives it (<see cref="DatabaseGate"/>): three
    /// permits a lane at the very worst — pinned by hand, with what is left for the door's other users: the standing reads'
    /// lanes, and 2 then for the admission and a LogIn's authentication. The two readers are every coalescing reader there
    /// is: one more would hold permits the sum does not count — the lobby's badges are read on the background lane, whose
    /// 2 permits are not the door's (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4).
    /// </summary>
    [Fact]
    public void The_two_readers_hold_eighteen_of_the_doors_twenty_four_permits_at_the_very_worst()
    {
        Assert.Equal((2, 3), (CoalescedRead.LeftBehindALane, CoalescedRead.PermitsAtWorst(1)));
        Assert.Equal(12, CoalescedRead.PermitsAtWorst(BalanceReader.ReadsInFlight));
        Assert.Equal(6, CoalescedRead.PermitsAtWorst(Platform.GameHost.Games.TaiXiu.TaiXiuPositionReader.ReadsInFlight));
        Assert.Equal((18, 6), (DatabaseGate.ReadersAtWorst, DatabaseGate.Permits - DatabaseGate.ReadersAtWorst));
        Assert.Equal((4, 2), (DatabaseGate.StandingPermits, DatabaseGate.Permits - DatabaseGate.ReadersAtWorst - DatabaseGate.StandingPermits));
        Assert.Equal(2, DatabaseGate.BackgroundPermits);
        Assert.Equal(
            ["BalanceReader", "TaiXiuPositionReader"],
            typeof(DatabaseGate).Assembly.GetTypes().Where(type => !type.IsAbstract && IsCoalescingReader(type)).Select(type => type.Name).Order());
        // A read's budget is a fifth of an ask's: a lane may meet a dead connection four times before the asks it carries end.
        Assert.Equal((TimeSpan.FromSeconds(1), 5.0), (CoalescedRead.Budget, DatabaseWork.DatabaseBudget / CoalescedRead.Budget));
    }

    /// <summary>
    /// Asks that wait out their budget in the queue are told by a line (review B-4: a host whose lanes work, too slowly
    /// for the asks behind them, wrote nothing at Warning — only a counter moved): one line at most in ten seconds, with
    /// the number of them since the last. Here before the reader has started; then behind lanes that wait for their
    /// statements, each time the driver gives one of those up.
    /// </summary>
    [Fact]
    public async Task Asks_that_wait_out_their_budget_in_the_queue_are_told_once_in_ten_seconds_with_their_number_since_the_last_line()
    {
        await using var h = Harness.NotStarted();
        var early = new[] { h.Reader.AskAsync(1, Ct), h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };
        h.Clock.Advance(DatabaseWork.DatabaseBudget);
        foreach (var ask in early)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        // The lanes pass them as they start: three asks nobody read, one line.
        await h.Reader.StartAsync(Ct);
        Assert.Equal([(LogLevel.Warning, WentUnanswered(3))], h.Log.Written);
        Assert.Empty(h.Ledger.Reads);

        // Every lane out of room, each waiting for a statement on a dead connection: asks queue behind them.
        var (carried, statements) = await EveryLaneOutOfRoomAsync(h, firstPlayer: 10, firstRead: 0);
        var queued = new[] { h.Reader.AskAsync(30, Ct), h.Reader.AskAsync(31, Ct) };
        h.Clock.Advance(DatabaseWork.DatabaseBudget);
        foreach (var ask in queued.Concat(carried))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        // Ten seconds after the first line the driver gives up the statement one lane waits for: that read is told as a
        // read that failed, the lane passes the two — a second line, of two. The lane then hangs on the next ask, and waits.
        // (What is left of the line's ten seconds: five went by with the queued asks, and the read budgets before them.)
        h.Clock.Advance(TimeSpan.FromSeconds(10) - DatabaseWork.DatabaseBudget - (CoalescedRead.LeftBehindALane * ReadBudget));
        var hanging = h.Reader.AskAsync(40, Ct);
        statements[LeftAtMost].Fail(new OperationCanceledException());
        var third = await h.Ledger.ReadAsync(statements.Count);
        Assert.Equal([40L], third.Players);
        (LogLevel, string)[] told =
        [
            (LogLevel.Warning, WentUnanswered(3)), (LogLevel.Warning, LeftBehind(1, 1)), (LogLevel.Warning, NotReadInTime), (LogLevel.Warning, WentUnanswered(2)),
        ];
        Assert.Equal(told, h.Log.Written);

        // Five seconds later three more waited out their budget behind it: passed, counted — and held back, no line of theirs.
        var more = new[] { h.Reader.AskAsync(50, Ct), h.Reader.AskAsync(51, Ct), h.Reader.AskAsync(52, Ct) };
        h.Clock.Advance(DatabaseWork.DatabaseBudget);
        foreach (var ask in more.Append(hanging))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        var hangingAgain = h.Reader.AskAsync(60, Ct);
        third.Fail(new OperationCanceledException());
        var fourth = await h.Ledger.ReadAsync(statements.Count + 1);
        Assert.Equal([60L], fourth.Players);
        told = [.. told, (LogLevel.Warning, NotReadInTime)];
        Assert.Equal(told, h.Log.Written);

        // Five seconds more, one more ask: the window is over — a line, of the three held back and this one.
        var last = h.Reader.AskAsync(70, Ct);
        h.Clock.Advance(DatabaseWork.DatabaseBudget);
        foreach (var ask in new[] { last, hangingAgain })
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        h.Ledger.Deaf = false;
        var served = h.Reader.AskAsync(80, Ct);
        fourth.Fail(new OperationCanceledException());
        var fifth = await h.Ledger.ReadAsync(statements.Count + 2);
        Assert.Equal([80L], fifth.Players);
        Assert.Equal([.. told, (LogLevel.Warning, NotReadInTime), (LogLevel.Warning, WentUnanswered(4))], h.Log.Written);
        fifth.Release();
        Assert.Equal(80, (await served.WaitAsync(Patience, Ct)).PlayerId);
    }

    /// <summary>
    /// A command left behind that comes back makes room: the next statement that hangs is left behind in its turn. Here
    /// every lane is out of room, with an ask that waits since the first instant; the driver gives the commands up, and
    /// the statements the lanes are in — as dead — can be left: the asks are answered a read's budget later.
    /// </summary>
    [Fact]
    public async Task A_command_left_behind_that_comes_back_makes_room_for_the_next_statement_that_hangs()
    {
        await using var h = await Harness.StartedAsync();
        h.Ledger.Deaf = true;
        var (stuck, _) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        // In the same instant as the first statements: it waits behind them, and rides with one of them from then on.
        var waiting = h.Reader.AskAsync(900, Ct);
        for (var wave = 2; wave <= CoalescedRead.LeftBehindALane + 1; wave++)
        {
            var sent = wave * Lanes;
            h.Clock.Advance(ReadBudget);
            await EventuallyAsync(() => h.Ledger.Reads.Count == sent);
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == LeftAtMost);
        Assert.Equal((LeftAtMost, LeftAtMost + Lanes), (h.Reader.LeftBehind, h.Gate.InUse));

        // The driver gives up every command that is out: room for as many again.
        foreach (var read in h.Ledger.Reads.Take(LeftAtMost))
        {
            read.Fail(GaveUp());
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0);
        Assert.Equal((0, Lanes), (h.Reader.LeftBehind, h.Gate.InUse));
        // The connections drawn from now on live.
        h.Ledger.Deaf = false;
        h.Ledger.Free = true;

        h.Clock.Advance(ReadBudget);

        Assert.Equal(
            Enumerable.Range(1, Lanes).Select(player => (long)player).Append(900L),
            (await Task.WhenAll(stuck.Append(waiting)).WaitAsync(Patience, Ct)).Select(balances => balances.PlayerId));
        await CountedAsync(h.Numbers, asks: Lanes + 1);
        Assert.Equal(
            Enumerable.Repeat((CoalescedRead.LeftBehindALane + 1) * ReadBudget.TotalMilliseconds, Lanes + 1), h.Numbers.Values("realtime.balance.ask.duration"));
        Assert.Equal(Lanes, h.Reader.LeftBehind);
        // The commands given up said nothing: no ask was theirs any more.
        Assert.Equal([(LogLevel.Warning, LeftBehind(1, 1))], h.Log.Written);
        foreach (var read in h.Ledger.Reads.Skip(LeftAtMost).Take(Lanes))
        {
            read.Fail(GaveUp());
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == 0 && h.Gate.InUse == 0);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
    }

    /// <summary>
    /// A lane out of room waits for its statement — or for room: as soon as one of the commands that are out comes back,
    /// a lane that waits leaves its statement behind and serves what it carries and what waits, on a connection that lives.
    /// </summary>
    [Fact]
    public async Task A_lane_that_waits_out_of_room_leaves_its_statement_as_soon_as_a_command_comes_back()
    {
        await using var h = await Harness.StartedAsync();
        var (carried, statements) = await EveryLaneOutOfRoomAsync(h, firstPlayer: 1, firstRead: 0);
        // A read's budget on, every lane is past it on its third statement, out of room: each waits.
        h.Clock.Advance(ReadBudget);
        var waiting = h.Reader.AskAsync(900, Ct);
        h.Ledger.Deaf = false;
        h.Ledger.Free = true;
        Assert.Equal((statements.Count, LeftAtMost), (h.Ledger.Reads.Count, h.Reader.LeftBehind));

        // The driver gives ONE command up: room for one.
        statements[0].Fail(GaveUp());

        // One lane leaves its statement and reads again, on a connection that lives: the ask it carried — two seconds of
        // its budget are left — and the ask that waited.
        Assert.Equal(900, (await waiting.WaitAsync(Patience, Ct)).PlayerId);
        var served = await h.Ledger.ReadAsync(statements.Count);
        Assert.Equal(2, served.Players.Count);
        Assert.Contains(900L, served.Players);
        var answered = await Task.WhenAny(carried).WaitAsync(Patience, Ct);
        Assert.Contains((await answered).PlayerId, served.Players);
        await CountedAsync(h.Numbers, asks: 2);
        // Its lane's ask, and no other lane's: those wait still.
        _ = Assert.Single(carried, ask => ask.IsCompleted);
        Assert.Equal((2.0, 2.0), (h.Numbers.Sum("realtime.balance.asks"), h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered)));
        // As many commands out as before — the one given up made room for the statement that lane was in — and one
        // statement more was sent, no other: the other lanes wait still.
        await EventuallyAsync(() => h.Reader.LeftBehind == LeftAtMost);
        Assert.Equal((statements.Count + 1, LeftAtMost), (h.Ledger.Reads.Count, h.Reader.LeftBehind));
    }

    /// <summary>
    /// A cmd 310 is timed when its answer is QUEUED for sending (realtime.refresh.duration), and only then: an answer the
    /// socket's send queue refused — the client stopped reading — is no answer, and its socket closes. The guard that
    /// keeps such a refresh out of the timing was held by no test (review B2-5).
    /// </summary>
    [Fact]
    public async Task A_refresh_whose_answer_the_send_queue_refuses_is_not_timed_and_closes_its_socket()
    {
        await using var h = await Harness.StartedAsync();
        h.Ledger.Free = true;
        var command = new RefreshMoneyCommand(h.Reader, h.Metrics, h.Timers);
        using var lobby = new LobbyDirectory().Join(7, new NoListener());

        ZoneRequest From(SocketConnection connection) => new(
            new Session(7, LoginId: 1, "player7", "Player 7"), [], WebSocketMessageType.Binary, connection, NullLogger.Instance, lobby,
            ReadAt: h.Timers.GetTimestamp());

        // A socket nobody sends for: what is queued stays queued. Filled to the brim — its client stopped reading.
        var full = new SocketConnection(null!, h.Timers, NullLogger.Instance, h.Metrics, SunwinSocketDialect.Instance);
        var frame = SocketConnection.Encode(WebSocketMessageType.Binary, ServerFrames.RefreshMoney(1, 0));
        for (var queued = 0; queued < SocketConnection.SendQueueCapacity; queued++)
        {
            Assert.Null(full.Enqueue(frame));
        }

        Assert.Equal(Closing.TooSlow, await command.HandleAsync(From(full), Ct));
        // Read, counted as an answer of the reader's — and not timed as a refresh the socket has.
        await CountedAsync(h.Numbers, asks: 1);
        Assert.Equal(1, h.Numbers.Sum("realtime.balance.asks", AskOutcome.Answered));
        Assert.Empty(h.Numbers.Values("realtime.refresh.duration"));

        // The same refresh on a socket with room: answered, and timed.
        var open = new SocketConnection(null!, h.Timers, NullLogger.Instance, h.Metrics, SunwinSocketDialect.Instance);
        Assert.Null(await command.HandleAsync(From(open), Ct));
        Assert.Equal([0.0], h.Numbers.Values("realtime.refresh.duration"));
    }

    /// <summary>
    /// The disposal waits for the commands left behind as it waits for a lane's own read: each holds a permit of the door,
    /// which the container disposes after the reader.
    /// </summary>
    [Fact]
    public async Task Disposing_waits_for_the_commands_left_behind_none_holds_a_permit_once_it_is_over()
    {
        var h = await Harness.StartedAsync();
        h.Ledger.Deaf = true;
        var (stuck, hung) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        // The statements sent from now on hear their cancellation: those the lanes are in end with the stop.
        h.Ledger.Deaf = false;
        h.Clock.Advance(ReadBudget);
        await EventuallyAsync(() => h.Ledger.Reads.Count == 2 * Lanes);
        Assert.Equal(Lanes, h.Reader.LeftBehind);
        var running = h.Reader.ExecuteTask!;

        var disposing = h.Reader.DisposeAsync().AsTask();

        // Its loops end at once — no lane holds a statement any more — and the disposal is not over: the commands are out.
        await EndedWithoutFaultAsync(running);
        Assert.False(disposing.IsCompleted, "the reader was disposed while commands it left behind held their permits");
        foreach (var read in hung)
        {
            read.Release();
        }

        await disposing.WaitAsync(Patience, Ct);
        Assert.Equal((0, 0), (h.Reader.LeftBehind, h.Gate.InUse));
        foreach (var ask in stuck)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        await h.DisposeAsync();
    }

    [Fact]
    public async Task A_reader_whose_waiting_asks_were_all_given_up_reads_nothing()
    {
        await using var h = Harness.NotStarted();
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var gone = new[] { h.Reader.AskAsync(1, closing.Token), h.Reader.AskAsync(2, closing.Token) };
        await closing.CancelAsync();
        foreach (var ask in gone)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        }

        await h.Reader.StartAsync(Ct);

        // Its loops passed them as they started: no statement for nobody, no permit, nothing counted as a read.
        Assert.Empty(h.Ledger.Reads);
        Assert.Equal(0, h.Gate.InUse);
        Assert.Empty(h.Numbers.Values("realtime.balance.read.players"));
    }

    /// <summary>
    /// SIGTERM: the host stops its services — and drains its sockets for up to a minute more, which still log in and ask
    /// for their balance (docs/THIET-KE-P4.md §4.7.1). The reader ends with the host's disposal, not with its stop.
    /// </summary>
    [Fact]
    public async Task The_reader_goes_on_reading_after_the_hosts_stop_until_it_is_disposed()
    {
        await using var h = await Harness.StartedAsync();
        h.Ledger.Free = true;

        await h.Reader.StopAsync(Ct);

        Assert.Equal(7, (await h.Reader.AskAsync(7, Ct).WaitAsync(Patience, Ct)).PlayerId);
    }

    [Fact]
    public async Task A_player_without_accounts_fails_its_own_ask_and_the_players_read_with_it_are_answered()
    {
        await using var h = Harness.NotStarted();
        h.Ledger.Free = true;
        h.Ledger.Missing.Add(2);
        var asks = new[] { h.Reader.AskAsync(1, Ct), h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };

        await h.Reader.StartAsync(Ct);

        Assert.Equal(1, (await asks[0].WaitAsync(Patience, Ct)).PlayerId);
        Assert.Equal(3, (await asks[2].WaitAsync(Patience, Ct)).PlayerId);
        // A broken invariant, never a 0 (CLAUDE.md rule 20) — and not a slow database: a LogIn must not try it again.
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => asks[1].WaitAsync(Patience, Ct));
        Assert.Equal("Player 2 has no ledger accounts.", thrown.Message);
        Assert.False(DatabaseWork.IsTransient(thrown));
        await h.Log.WaitForAsync("Balances: the read answered nothing for the key of 1 of its 3 ask(s); those go unanswered");
        Assert.Equal(LogLevel.Error, Assert.Single(h.Log.Written).Level);
    }

    /// <summary>
    /// A player with one account of its two fails the ledger's whole statement. Read alone, as every ask was, it failed
    /// its own LogIn; read with 999 others, it must not fail theirs — closing their sockets with 1011 at every herd.
    /// </summary>
    [Fact]
    public async Task A_player_whose_accounts_are_broken_fails_its_own_ask_and_the_players_read_with_it_are_read_again_by_halves()
    {
        await using var h = Harness.NotStarted();
        h.Ledger.Free = true;
        h.Ledger.Broken = 2;
        var asks = new[] { h.Reader.AskAsync(1, Ct), h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };

        await h.Reader.StartAsync(Ct);

        Assert.Equal(1, (await asks[0].WaitAsync(Patience, Ct)).PlayerId);
        Assert.Equal(3, (await asks[2].WaitAsync(Patience, Ct)).PlayerId);
        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => asks[1].WaitAsync(Patience, Ct));
        // The three, which player 2 fails; then the halves — player 1, and players 2 and 3, which fail again: each alone.
        Assert.Equal(new long[][] { [1, 2, 3], [1], [2, 3], [2], [3] }, h.Ledger.Reads.Select(read => read.Players.ToArray()));
        await h.Log.WaitForAsync("Balances of 1 key(s) not read, for a reason other than the database being unavailable; their asks go unanswered");
        Assert.Equal(
            [
                (LogLevel.Error, "Balances of 3 key(s) not read in one statement: what the database holds for one of them is broken (LedgerInvariantViolationException: Player 2 has a main account but no safe account.); they are read again by halves"),
                (LogLevel.Error, "Balances of 1 key(s) not read, for a reason other than the database being unavailable; their asks go unanswered"),
            ],
            h.Log.Written);
    }

    /// <summary>
    /// One broken player in a herd's read of a thousand (review B-5): read again key by key it was a thousand statements
    /// through the door on one lane — the 310s behind it past any bound, the LogIns timing out. By halves it is twenty.
    /// </summary>
    [Fact]
    public async Task One_broken_player_among_a_thousand_costs_some_twenty_statements_not_a_thousand()
    {
        await using var h = Harness.NotStarted();
        h.Ledger.Free = true;
        h.Ledger.Broken = 517;
        var asks = Enumerable.Range(1, BalanceReader.PlayersPerRead).Select(player => h.Reader.AskAsync(player, Ct)).ToList();

        await h.Reader.StartAsync(Ct);

        foreach (var player in Enumerable.Range(1, BalanceReader.PlayersPerRead))
        {
            var ask = asks[player - 1].WaitAsync(Patience, Ct);
            if (player == 517)
            {
                await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => ask);
            }
            else
            {
                Assert.Equal(player, (await ask).PlayerId);
            }
        }

        Assert.Equal(21, h.Ledger.Reads.Count);
        // The thousand; the half without player 517, read; the half with it, down to the player alone — then each
        // healthy half left on the way back up.
        Assert.Equal(
            [1_000, 500, 500, 250, 125, 62, 31, 15, 16, 8, 4, 2, 1, 1, 2, 4, 8, 31, 63, 125, 250],
            h.Ledger.Reads.Select(read => read.Players.Count));
        // Told twice in all: the statement that failed first, and the player that is broken.
        await h.Log.WaitForAsync("Balances of 1 key(s) not read, for a reason other than the database being unavailable; their asks go unanswered");
        Assert.Equal(2, h.Log.Written.Count);
        Assert.StartsWith("Balances of 1000 key(s) not read in one statement: what the database holds for one of them is broken", h.Log.Written[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ask_given_up_while_its_statement_failed_for_anothers_key_is_not_read_again_with_the_halves()
    {
        await using var h = Harness.NotStarted();
        h.Ledger.Broken = 2;
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var one = h.Reader.AskAsync(1, Ct);
        var two = h.Reader.AskAsync(2, Ct);
        var gone = h.Reader.AskAsync(3, closing.Token);
        await h.Reader.StartAsync(Ct);
        var shared = Assert.Single(h.Ledger.Reads);

        // Its socket closes while the statement of the three is in flight — which player 2 then fails.
        await closing.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone.WaitAsync(Patience, Ct));
        h.Ledger.Free = true;
        shared.Release();

        Assert.Equal(1, (await one.WaitAsync(Patience, Ct)).PlayerId);
        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => two.WaitAsync(Patience, Ct));
        // Player 1, then player 2 alone: nobody waits for player 3 any more.
        Assert.Equal(new long[][] { [1, 2, 3], [1], [2] }, h.Ledger.Reads.Select(read => read.Players.ToArray()));
    }

    [Fact]
    public async Task Disposing_ends_every_ask_read_or_waiting_never_throws_and_leaves_nothing_reading()
    {
        var h = await Harness.StartedAsync();
        var (inFlight, _) = await EveryLaneTakenAsync(h, firstPlayer: 1, firstRead: 0);
        var waiting = new[] { h.Reader.AskAsync(300, Ct), h.Reader.AskAsync(400, Ct) };
        var running = h.Reader.ExecuteTask!;

        await h.Reader.DisposeAsync();

        // Each ask ends — cancelled, though its own token is not: the host is gone — and none is left unobserved or waiting.
        foreach (var ask in waiting.Concat(inFlight))
        {
            var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
            Assert.Equal("Balances: the reader stopped with its host.", thrown.Message);
        }

        // Its loops ended as loops that were stopped do: no fault told to the host, no read left in flight, no line.
        await EndedWithoutFaultAsync(running);
        Assert.Equal(Lanes, h.Ledger.Reads.Count);
        Assert.All(h.Ledger.Reads, read => Assert.True(read.Token.IsCancellationRequested));
        Assert.Equal(0, h.Gate.InUse);
        Assert.Empty(h.Log.Written);
        // The container disposes it under both its registrations: the second time does nothing, and says nothing. And an
        // ask that still comes ends at once.
        await h.Reader.DisposeAsync();
        Assert.Empty(h.Log.Written);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Reader.AskAsync(5, Ct).WaitAsync(Patience, Ct));
        await h.DisposeAsync();
    }

    /// <summary>
    /// The stop reaches a read whose cancellation callback throws — another's code: the database driver's, a query's. Thrown
    /// on from the disposal, it stopped the container disposing the services after the reader (docs/THIET-KE-P4.md §4.5.4).
    /// </summary>
    [Fact]
    public async Task Disposing_never_throws_when_a_cancellation_callback_of_a_read_in_flight_throws_and_tells_it()
    {
        var h = await Harness.StartedAsync();
        h.Ledger.OnRead = token => token.Register(static () => throw new InvalidOperationException("a cancellation callback that throws"));
        var ask = h.Reader.AskAsync(1, Ct);
        await h.Ledger.ReadAsync(0);

        await h.Reader.DisposeAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        Assert.Equal(
            [(LogLevel.Error, "Balances: a cancellation callback threw as the reader stopped; the reader stopped all the same")],
            h.Log.Written);
        await h.DisposeAsync();
    }

    /// <summary>
    /// The same — and the line that tells it throws too (review B-6: "never throws" had a line outside any catch). A line
    /// that throws is the fault to design for (docs/THIET-KE-P4.md §4.5.4): the disposal still does not throw.
    /// </summary>
    [Fact]
    public async Task Disposing_never_throws_when_the_line_about_a_callback_that_threw_throws_as_well()
    {
        var h = await Harness.StartedAsync();
        h.Ledger.OnRead = token => token.Register(static () => throw new InvalidOperationException("a cancellation callback that throws"));
        h.Log.ThrowOn = "a cancellation callback threw";
        var ask = h.Reader.AskAsync(1, Ct);
        await h.Ledger.ReadAsync(0);

        await h.Reader.DisposeAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask.WaitAsync(Patience, Ct));
        Assert.Empty(h.Log.Written);
        Assert.Equal(0, h.Gate.InUse);
        await h.DisposeAsync();
    }

    /// <summary>
    /// Disposing an idle reader tells its host no fault, whichever a loop notices first, the queue closed or the stop:
    /// closed first, a loop woke on a closed queue before the stop was set and took that for a fault (the bet writer's,
    /// 2026-10-09). A race of a few instructions: the order is right by construction — the stop is set before the queue
    /// closes — and this repeats it, on eight loops, watching the supervised loops themselves: the host's task around
    /// them ends cancelled, whatever they did, when the reader is disposed before that task ran.
    /// </summary>
    [Fact]
    public async Task Disposing_an_idle_reader_tells_its_host_no_fault_whichever_its_loops_notice_first()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var database = new DatabaseWork(new NoLedger(), TimeProvider.System, gate);
        for (var i = 0; i < 2_000; i++)
        {
            var reader = new PositionReader(database, keysPerRead: 3, readsInFlight: 8, _ => null);
            await reader.StartAsync(Ct);
            var supervised = reader.Supervised;

            await reader.DisposeAsync();

            await Task.WhenAny(supervised, Task.Delay(Patience, Ct));
            Assert.True(supervised.IsCompletedSuccessfully, $"disposal {i}: the loops ended {supervised.Status}: {supervised.Exception?.GetBaseException()}");
        }
    }

    /// <summary>
    /// The mechanism is not the balances': another read by key — the shape of "my position in this round", which a game
    /// reads for every zone that subscribes (docs/THIET-KE-P5.md §4.9) — is a reader of its own with a key of two parts,
    /// bounds of its own, and "nothing there" as an answer its read gives, where the balances' is a failure.
    /// </summary>
    [Fact]
    public async Task Another_read_by_key_is_the_same_mechanism_with_its_own_key_its_own_bounds_and_nothing_there_as_an_answer()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        await using var reader = new PositionReader(
            new DatabaseWork(new NoLedger(), TimeProvider.System, gate), keysPerRead: 3, readsInFlight: 1,
            key => key.Player % 2 == 0 ? $"{key.Round}:{key.Player}" : null);
        var asks = Enumerable.Range(1, 5).Select(player => reader.AskAsync((41, player), Ct)).ToList();

        await reader.StartAsync(Ct);

        // Players 1, 3 and 5 hold nothing in round 41: an answer, not a failure.
        Assert.Equal([null, "41:2", null, "41:4", null], await Task.WhenAll(asks).WaitAsync(Patience, Ct));
        // Five asks, three keys a read, one read at a time.
        Assert.Equal([3, 2], reader.Reads.Select(keys => keys.Length));
    }

    /// <summary>
    /// What telling an answer throws — here the reader's own numbers, on the first ask told — is the fault of the loop
    /// whose read it was: the host is told, and no ask of that read is left waiting.
    /// </summary>
    [Fact]
    public async Task What_telling_an_answer_throws_ends_the_loop_tells_the_host_and_leaves_no_ask_of_that_read_waiting()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var reader = new PositionReader(
            new DatabaseWork(new NoLedger(), TimeProvider.System, gate), keysPerRead: 1_000, readsInFlight: 1, key => $"{key.Round}:{key.Player}");
        var thrown = 0;
        reader.Told = () =>
        {
            if (Interlocked.Exchange(ref thrown, 1) == 0)
            {
                throw new InvalidOperationException("the numbers threw");
            }
        };
        var asks = Enumerable.Range(1, 250).Select(player => reader.AskAsync((41, player), Ct)).ToList();

        await reader.StartAsync(Ct);

        var supervised = reader.Supervised;
        await Task.WhenAny(supervised, Task.Delay(Patience, Ct));
        Assert.True(supervised.IsFaulted, $"the loops are {supervised.Status}, not failed");
        Assert.Equal("the numbers threw", supervised.Exception!.GetBaseException().Message);
        // The ask being told when it threw has its answer; the 249 behind it in that read end with the fault.
        var ended = await Task.WhenAll(asks.Select(async ask =>
        {
            try
            {
                return await ask.WaitAsync(Patience, Ct);
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
        }));
        Assert.Equal("41:1", ended[0]);
        Assert.All(ended.Skip(1), answer => Assert.Equal("the numbers threw", answer));
        await reader.DisposeAsync();
    }

    /// <summary>
    /// What telling throws when the answers are those of a command left behind — no lane is in it — ends the reader all the
    /// same, and the host is told: as a lane's fault does.
    /// </summary>
    [Fact]
    public async Task What_telling_the_answers_of_a_command_left_behind_throws_ends_the_reader_and_tells_the_host()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, clock);
        var reader = new PositionReader(
            new DatabaseWork(new NoLedger(), clock, gate), keysPerRead: 1_000, readsInFlight: 1, key => $"{key.Round}:{key.Player}", clock);
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.Before = place => place == 0 ? first.Task : again.Task;
        await reader.StartAsync(Ct);
        var ask = reader.AskAsync((41, 1), Ct);
        clock.Advance(CoalescedRead.Budget);
        await EventuallyAsync(() => reader.Reads.Count == 2);
        Assert.Equal((2, 1), (reader.Reads.Count, reader.LeftBehind));
        reader.Told = () => throw new InvalidOperationException("the numbers threw");

        // The statement left behind comes back: its ask takes the answer, and counting it throws.
        first.SetResult();

        var supervised = reader.Supervised;
        await Task.WhenAny(supervised, Task.Delay(Patience, Ct));
        Assert.True(supervised.IsFaulted, $"the loops are {supervised.Status}, not failed");
        Assert.Equal("the numbers threw", supervised.Exception!.GetBaseException().Message);
        Assert.Equal("41:1", await ask.WaitAsync(Patience, Ct));
        again.SetResult();
        await reader.DisposeAsync();
    }

    /// <summary>
    /// Every lane of the reader taken by a read the test holds: one ask a lane, of players <paramref name="firstPlayer"/>
    /// and up, their reads numbered from <paramref name="firstRead"/>.
    /// </summary>
    private static async Task<(Task<PlayerBalances>[] Asks, HeldRead[] Reads)> EveryLaneTakenAsync(Harness h, int firstPlayer, int firstRead)
    {
        var asks = new Task<PlayerBalances>[Lanes];
        var reads = new HeldRead[Lanes];
        for (var lane = 0; lane < Lanes; lane++)
        {
            asks[lane] = h.Reader.AskAsync(firstPlayer + lane, Ct);
            reads[lane] = await h.Ledger.ReadAsync(firstRead + lane);
        }

        return (asks, reads);
    }

    /// <summary>
    /// Every lane out of room: each met a connection dead without a reset on its first statement and on every statement
    /// since, the reader has as many commands left behind as it may leave, and each lane is in one statement more — which
    /// it will wait for. Returns the asks of the first statements, carried ever since, and every statement in the order
    /// sent: the last <see cref="Lanes"/> are those the lanes hold. The clock ends
    /// <see cref="CoalescedRead.LeftBehindALane"/> read budgets later; the ledger stays deaf.
    /// </summary>
    private static async Task<(Task<PlayerBalances>[] Asks, IReadOnlyList<HeldRead> Reads)> EveryLaneOutOfRoomAsync(Harness h, int firstPlayer, int firstRead)
    {
        h.Ledger.Deaf = true;
        var (asks, _) = await EveryLaneTakenAsync(h, firstPlayer, firstRead);
        for (var wave = 1; wave <= CoalescedRead.LeftBehindALane; wave++)
        {
            var sent = firstRead + ((wave + 1) * Lanes);
            h.Clock.Advance(ReadBudget);
            await EventuallyAsync(() => h.Ledger.Reads.Count == sent);
        }

        await EventuallyAsync(() => h.Reader.LeftBehind == LeftAtMost);
        Assert.Equal((firstRead + ((CoalescedRead.LeftBehindALane + 1) * Lanes), LeftAtMost), (h.Ledger.Reads.Count, h.Reader.LeftBehind));
        return (asks, [.. h.Ledger.Reads.Skip(firstRead)]);
    }

    /// <summary>Waits until <paramref name="reached"/> — past its patience it returns: the assertions tell.</summary>
    private static async Task EventuallyAsync(Func<bool> reached)
    {
        var started = Stopwatch.GetTimestamp();
        while (!reached() && Stopwatch.GetElapsedTime(started) < Patience)
        {
            await Task.Delay(5, Ct);
        }
    }

    /// <summary>
    /// Waits until the reader has counted <paramref name="asks"/> asks as ended. It counts an ask just AFTER setting its
    /// answer or its failure — whichever of an answer and a budget comes first is counted, once — so a test that holds
    /// the answer may be a few instructions ahead of the number. Past its patience it returns: the assertions tell.
    /// </summary>
    private static async Task CountedAsync(MeterRecorder numbers, int asks)
    {
        var started = Stopwatch.GetTimestamp();
        // The duration is the last of an ask's numbers to be recorded.
        while (numbers.Values("realtime.balance.ask.duration").Count < asks && Stopwatch.GetElapsedTime(started) < Patience)
        {
            await Task.Delay(5, Ct);
        }
    }

    /// <summary>
    /// What the host awaits of the reader ended, and not as a fault. Cancelled is no fault: the host's task around the
    /// supervised loops (BackgroundService.StartAsync) ends so when the reader is disposed before that task ever ran.
    /// </summary>
    private static async Task EndedWithoutFaultAsync(Task running)
    {
        await running.WaitAsync(Patience, Ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Assert.True(running.IsCompleted, "the reader's loops never ended");
        Assert.False(running.IsFaulted, $"the reader told its host a fault as it was disposed: {running.Exception?.GetBaseException().Message}");
    }

    private static bool IsCoalescingReader(Type type)
    {
        for (var at = type.BaseType; at is not null; at = at.BaseType)
        {
            if (at.IsGenericType && at.GetGenericTypeDefinition() == typeof(CoalescingReader<,>))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A loop of the reader ends while the host runs — here on the line about a failed read, which throws: the fault no path
    /// expects. The host is told at once, as by P4's and Tài Xỉu's loops; and the asks of that read had their failure
    /// BEFORE the line, so none waits out its budget for a read that is over.
    /// </summary>
    [Fact]
    public async Task A_reader_whose_loop_ends_tells_its_host_and_the_asks_it_held_were_answered_first()
    {
        var h = await Harness.StartedAsync();
        h.Log.ThrowOn = "not read, for a reason other than the database being unavailable";
        var ask = h.Reader.AskAsync(1, Ct);
        var read = await h.Ledger.ReadAsync(0);

        read.Fail(new InvalidDataException("a failure nobody expected"));

        await Assert.ThrowsAsync<InvalidDataException>(() => ask.WaitAsync(Patience, Ct));
        var supervised = Assert.IsAssignableFrom<BackgroundService>(h.Reader).ExecuteTask!;
        await Task.WhenAny(supervised, Task.Delay(Patience, Ct));
        Assert.True(supervised.IsFaulted, $"the service is {supervised.Status}, not failed");
        Assert.Contains("A log line threw: Balances of 1 key(s) not read", supervised.Exception!.GetBaseException().Message, StringComparison.Ordinal);
        // Its disposal, which follows, does not fail on the loop gone.
        await h.DisposeAsync();
    }

    /// <summary>
    /// The fault no path expects, between a read and its answers — here the line that tells a statement is read again key by
    /// key, which throws before any of its keys was. The loop ends and the host is told; the asks that loop held end with
    /// that fault at once: none waits out its budget for a loop that is gone.
    /// </summary>
    [Fact]
    public async Task A_loop_that_ends_on_a_fault_tells_the_asks_it_still_held_before_it_goes()
    {
        var h = Harness.NotStarted();
        h.Ledger.Free = true;
        h.Ledger.Broken = 2;
        h.Log.ThrowOn = "not read in one statement";
        var asks = new[] { h.Reader.AskAsync(1, Ct), h.Reader.AskAsync(2, Ct), h.Reader.AskAsync(3, Ct) };

        await h.Reader.StartAsync(Ct);

        foreach (var ask in asks)
        {
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => ask.WaitAsync(Patience, Ct));
            Assert.StartsWith("A log line threw: Balances of 3 key(s) not read in one statement", thrown.Message, StringComparison.Ordinal);
        }

        var supervised = h.Reader.ExecuteTask!;
        await Task.WhenAny(supervised, Task.Delay(Patience, Ct));
        Assert.True(supervised.IsFaulted, $"the service is {supervised.Status}, not failed");
        await h.DisposeAsync();
    }

    /// <summary>
    /// The reader over the REAL ledger: the statement, its rows and its failure are PostgreSQL's. Seven lobbies ask
    /// together — five players, one without accounts, one with half of them — and each gets what is its own.
    /// </summary>
    /// <remarks>
    /// The database is real; the reader's budgets are on a clock that stands still. The exact sequence of statements
    /// asserted below is the bisection's — and on the real clock it also stood on every one of the seven statements
    /// coming back within a read's budget (<see cref="CoalescedRead.Budget"/>): one left behind on a slow machine is read
    /// again, and the sequence has an entry more (T-16; seen on CI in the positions' test of the same shape). On a
    /// clock nothing moves, no read is left behind and no ask ends late, however slow the machine: the test's own
    /// patience bounds it.
    /// </remarks>
    [Fact]
    public async Task On_the_real_ledger_the_asks_that_wait_together_are_each_answered_their_own_and_a_broken_player_fails_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var player in new long[] { 1, 2, 3, 4, 5 })
        {
            await Accounts.PlayerAsync(db, player, 100 * player, Ct);
            await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player, Ct);
        }

        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 8, Ct);
        using var metrics = new RealtimeMetrics(TestMeterFactory.Shared);
        using var numbers = new MeterRecorder(metrics.Meter);
        // The reader's clock, the database work's and the door's: one that stands still (the remarks).
        var budgets = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var gate = new DatabaseGate(metrics, budgets);
        var log = new Lines();
        await using var reader = new BalanceReader(db.Ledger, new DatabaseWork(db.Ledger, budgets, gate), metrics, budgets, log);
        var asks = new long[] { 3, 404, 1, 8, 5, 2, 4 }.ToDictionary(player => player, player => reader.AskAsync(player, Ct));

        await reader.StartAsync(Ct);

        foreach (var player in new long[] { 1, 2, 3, 4, 5 })
        {
            Assert.Equal(new PlayerBalances(player, Gold: 100 * player, GoldSeq: 1, Safe: 0, SafeSeq: 0), await asks[player].WaitAsync(Patience, Ct));
        }

        Assert.Equal("Player 404 has no ledger accounts.", (await Assert.ThrowsAsync<InvalidOperationException>(() => asks[404].WaitAsync(Patience, Ct))).Message);
        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => asks[8].WaitAsync(Patience, Ct));
        // One statement of the seven, which player 8 fails; then by halves, in the order asked: 3, 404 and 1 — read; 8, 5,
        // 2 and 4 — failed again: 8 and 5 — failed: 8 alone, 5 alone; then 2 and 4.
        await CountedAsync(numbers, asks: 7);
        Assert.Equal([7.0, 3.0, 4.0, 2.0, 1.0, 1.0, 2.0], numbers.Values("realtime.balance.read.players"));
        Assert.Equal(5, numbers.Sum("realtime.balance.asks", AskOutcome.Answered));
        Assert.Equal(2, numbers.Sum("realtime.balance.asks", AskOutcome.Failed));
        Assert.Equal((0, 0.0), (reader.LeftBehind, numbers.Sum("realtime.balance.reads.left")));
    }

    /// <summary>
    /// A reader of another kind: by (round, player), each key answered at once with what <paramref name="held"/> gives —
    /// null where nothing is held.
    /// </summary>
    private sealed class PositionReader(
        DatabaseWork database, int keysPerRead, int readsInFlight, Func<(long Round, long Player), string?> held, TimeProvider? time = null)
        : CoalescingReader<(long Round, long Player), string?>("Positions", keysPerRead, readsInFlight, database, time ?? TimeProvider.System, NullLogger.Instance)
    {
        private readonly ConcurrentQueue<(long Round, long Player)[]> _reads = new();

        public IReadOnlyList<(long Round, long Player)[]> Reads => [.. _reads];

        /// <summary>The loops as supervised, without the host's task around them.</summary>
        public Task Supervised => ExecuteAsync(CancellationToken.None);

        /// <summary>Called as each ask ends, on the thread that told it its answer.</summary>
        public Action? Told { get; set; }

        /// <summary>When set: what each read waits for before it answers, given its place among the reads (from 0).</summary>
        public Func<int, Task>? Before { get; set; }

        protected override void Asked(string outcome, TimeSpan waited) => Told?.Invoke();

        protected override async Task<IReadOnlyDictionary<(long Round, long Player), string?>> ReadAsync(
            IReadOnlyList<(long Round, long Player)> keys, CancellationToken cancellationToken)
        {
            _reads.Enqueue([.. keys]);
            if (Before is { } before)
            {
                await before(_reads.Count - 1);
            }

            return keys.ToDictionary(key => key, held);
        }
    }

    /// <summary>A reader over a ledger the test holds, a clock the test moves, its lines and its numbers kept.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly RealtimeMetrics _metrics = new(TestMeterFactory.Shared);

        private Harness()
        {
            Numbers = new MeterRecorder(_metrics.Meter);
            Timers = new CountedTimers(Clock);
            Gate = new DatabaseGate(_metrics, Timers);
            Reader = new BalanceReader(Ledger, new DatabaseWork(Ledger, Timers, Gate), _metrics, Timers, Log);
        }

        public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

        /// <summary>The clock as the reader and its database work see it: <see cref="Clock"/>, its timers counted.</summary>
        public CountedTimers Timers { get; }

        public HeldLedger Ledger { get; } = new();

        public Lines Log { get; } = new();

        public MeterRecorder Numbers { get; }

        /// <summary>The host's numbers the reader counts into: for what else of the host a test builds over this reader.</summary>
        public RealtimeMetrics Metrics => _metrics;

        public DatabaseGate Gate { get; }

        public BalanceReader Reader { get; }

        public static Harness NotStarted() => new();

        public static async Task<Harness> StartedAsync()
        {
            var harness = new Harness();
            await harness.Reader.StartAsync(Ct);
            return harness;
        }

        public async ValueTask DisposeAsync()
        {
            // Whatever a test left in flight is let go: a held read that hears no cancellation would hold the disposal.
            foreach (var read in Ledger.Reads)
            {
                read.Release();
            }

            await Reader.DisposeAsync();
            Gate.Dispose();
            Numbers.Dispose();
            _metrics.Dispose();
        }
    }

    /// <summary>A lobby zone's socket that is offered nothing in these tests.</summary>
    private sealed class NoListener : ILobbyListener
    {
        public bool BalanceOffered(LobbyMember member) => true;

        public void TickerChanged()
        {
        }

        public void NewsPublished()
        {
        }
    }

    /// <summary>A clock whose timers are counted, made and disposed: one left behind for each ask is 10,000 a herd.</summary>
    private sealed class CountedTimers(TimeProvider inner) : TimeProvider
    {
        private int _made;
        private int _disposed;

        public int Made => Volatile.Read(ref _made);

        /// <summary>Timers made and not disposed yet.</summary>
        public int Live => Volatile.Read(ref _made) - Volatile.Read(ref _disposed);

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _made);
            return new Counted(inner.CreateTimer(callback, state, dueTime, period), this);
        }

        private sealed class Counted(ITimer timer, CountedTimers owner) : ITimer
        {
            private int _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
                Disposed();
                timer.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                Disposed();
                return timer.DisposeAsync();
            }

            private void Disposed()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    Interlocked.Increment(ref owner._disposed);
                }
            }
        }
    }

    /// <summary>One read of the held ledger: the players it named, the token it was given, and its end, which the test decides.</summary>
    private sealed class HeldRead(IReadOnlyList<long> players, CancellationToken token)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<long> Players { get; } = players;

        public CancellationToken Token { get; } = token;

        public Task Released => _released.Task;

        public void Release() => _released.TrySetResult();

        public void Fail(Exception failure) => _released.TrySetException(failure);
    }

    /// <summary>
    /// The ledger as the reader sees it. A read is recorded when it STARTS, with what the ledger holds for its players at
    /// that moment — a statement reads the snapshot of its start, whatever commits while it runs — and answers that when
    /// the test releases it (at once when <see cref="Free"/>).
    /// </summary>
    private sealed class HeldLedger : ILedgerAccounts
    {
        private readonly Lock _lock = new();
        private readonly List<HeldRead> _reads = [];
        private readonly List<TaskCompletionSource<HeldRead>> _awaited = [];
        private readonly ConcurrentDictionary<long, PlayerBalances> _held = new();
        private int _inFlight;
        private int _mostInFlight;

        /// <summary>Reads answer at once.</summary>
        public bool Free { get; set; }

        /// <summary>A read that starts now does not hear its cancellation: only its release ends it.</summary>
        public bool Deaf { get; set; }

        /// <summary>
        /// The first so many reads hang, each on a connection dead without a reset — it never answers and does not hear its
        /// cancellation, only its release ends it — whatever <see cref="Free"/> and <see cref="Deaf"/> say of the others.
        /// </summary>
        public int HangFirst { get; set; }

        /// <summary>Players without accounts: left out of a read, as the ledger leaves them out.</summary>
        public HashSet<long> Missing { get; } = [];

        /// <summary>A player with one account of its two: a read that names it fails whole, as the ledger's does.</summary>
        public long? Broken { get; set; }

        /// <summary>Called with each read's token as it starts.</summary>
        public Action<CancellationToken>? OnRead { get; set; }

        public IReadOnlyList<HeldRead> Reads
        {
            get
            {
                lock (_lock)
                {
                    return [.. _reads];
                }
            }
        }

        /// <summary>The most reads that were ever in flight at once.</summary>
        public int MostInFlight => Volatile.Read(ref _mostInFlight);

        /// <summary>What the ledger holds for a player from now on. Until set: 1,000 in main after one entry, the safe empty.</summary>
        public void Hold(PlayerBalances balances) => _held[balances.PlayerId] = balances;

        /// <summary>The read numbered <paramref name="index"/> from 0, once it has started.</summary>
        public Task<HeldRead> ReadAsync(int index)
        {
            lock (_lock)
            {
                while (_awaited.Count <= index)
                {
                    _awaited.Add(new TaskCompletionSource<HeldRead>(TaskCreationOptions.RunContinuationsAsynchronously));
                }

                return _awaited[index].Task.WaitAsync(Patience, Ct);
            }
        }

        public async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            // In player order, as the real read returns them.
            PlayerBalances[] snapshot = [.. playerIds.Where(player => !Missing.Contains(player)).Order().Select(BalancesOf)];
            var read = new HeldRead([.. playerIds], cancellationToken);
            // Before the read is told to the test: a test that hears of it may stop the reader at once, and a callback
            // registered on a token already cancelled runs — and throws — right here.
            OnRead?.Invoke(cancellationToken);
            bool hangs;
            lock (_lock)
            {
                hangs = _reads.Count < HangFirst;
                _reads.Add(read);
                _mostInFlight = Math.Max(_mostInFlight, ++_inFlight);
                while (_awaited.Count < _reads.Count)
                {
                    _awaited.Add(new TaskCompletionSource<HeldRead>(TaskCreationOptions.RunContinuationsAsynchronously));
                }

                _awaited[_reads.Count - 1].TrySetResult(read);
            }

            try
            {
                if (hangs)
                {
                    await read.Released;
                }
                else if (!Free)
                {
                    await (Deaf ? read.Released : read.Released.WaitAsync(cancellationToken));
                }

                return Broken is { } broken && playerIds.Contains(broken)
                    ? throw new LedgerInvariantViolationException($"Player {broken} has a main account but no safe account.")
                    : snapshot;
            }
            finally
            {
                lock (_lock)
                {
                    _inFlight--;
                }
            }
        }

        private PlayerBalances BalancesOf(long playerId) =>
            _held.TryGetValue(playerId, out var held) ? held : new PlayerBalances(playerId, Gold: 1_000, GoldSeq: 1, Safe: 0, SafeSeq: 0);

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A log that keeps its lines; a line containing <see cref="ThrowOn"/> throws instead: the fault no path expects.</summary>
    private sealed class Lines : ILogger<BalanceReader>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _written = new();

        public string? ThrowOn { get; set; }

        public IReadOnlyList<(LogLevel Level, string Message)> Written => [.. _written];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var line = formatter(state, exception);
            if (ThrowOn is { } text && line.Contains(text, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"A log line threw: {line}");
            }

            _written.Enqueue((logLevel, line));
        }

        public Task WaitForAsync(string line) => WaitForAsync(written => written == line);

        public async Task WaitForAsync(Func<string, bool> told)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            while (!_written.Any(written => told(written.Message)))
            {
                await Task.Delay(5, timeout.Token);
            }
        }
    }
}
