using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a draining round driver DECIDES, turn by turn, when the database does not answer, answers late or loses an answer
/// (docs/THIET-KE-P5.md §4.8 "Xả"; review P5.6 round 2: D2-1, D2-2, D2-4, D2-5, D2-6 and the drain's early settlement).
/// The lease and the round are <see cref="ScriptedGame"/>'s, on a clock the test moves: every outage starts and ends at
/// an instant the test chooses, and every assertion is about the ORDER of the driver's calls and the times the game's
/// own clock gave them — none waits a real second, none holds a margin of real time.
/// </summary>
/// <remarks>
/// The drain's rule (the lead's decisions A and B): it concludes only from what the database ANSWERED. A query without
/// an answer says nothing — never "nobody took the lease", never time waited; an open round in its last seconds, or past
/// its close, is closed by this host, however late, before anything is offered or concluded; a closed round is settled
/// when it is due on the database's clock, never at once. The same scenarios against PostgreSQL, with a second driver
/// as the successor, are in <see cref="RoundDriverDrainTests"/>.
/// </remarks>
public sealed class RoundDriverDrainDecisionTests
{
    private static readonly RoundParameters Parameters = DriverStage.Parameters;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- "Nobody took the lease" is something the database said (D2-1) ----

    /// <summary>
    /// A deploy: the old colour offers its lease 30 s before the close, and the database goes away for four seconds —
    /// for both colours. Four seconds of silence are not "nobody took it": the old colour ends nothing, and the successor,
    /// which could not ask either, takes the lease half a second after the database is back. The drain used to count the
    /// silence as its three seconds of waiting, and froze and refunded the round the moment the database answered again.
    /// </summary>
    [Fact]
    public Task A_drain_does_not_take_the_databases_silence_for_nobody_took_the_lease() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(4));
        stage.Game.Unanswered = _ => false;
        await stage.RunForAsync(TimeSpan.FromMilliseconds(500));
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void or StoreCall.Close or StoreCall.Settle);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        Assert.Equal("host-green", stage.Game.HolderHost);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    });

    /// <summary>
    /// The same silence over a round that is CLOSED: the old colour does not settle it — at once, two seconds after the
    /// close, before any client had revealed the dice — because nobody answered for three seconds. The successor takes
    /// the lease, and the settlement is its own, at its time.
    /// </summary>
    [Fact]
    public Task A_drain_does_not_settle_a_closed_round_because_the_database_was_silent() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowClosed(TimeSpan.FromSeconds(2), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(4));
        stage.Game.Unanswered = _ => false;
        await stage.RunForAsync(TimeSpan.FromMilliseconds(500));
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.Settle);
        Assert.Equal(RoundStatus.Closed, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    });

    /// <summary>
    /// The wait for a successor is <see cref="RoundDriver.HandOverWait"/> of ANSWERS: here the renewals that ask "still
    /// mine?" get none for a second in the middle of it, and the wait starts again when they do. "Nobody took it" is said
    /// a whole wait after the last question that went unanswered — not three seconds after the offer.
    /// </summary>
    [Fact]
    public Task Nobody_took_the_lease_is_said_only_after_a_whole_wait_of_answers() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        await stage.RunForAsync(TimeSpan.FromSeconds(1));
        stage.Game.Unanswered = call => call == StoreCall.RenewLease;
        await stage.RunForAsync(TimeSpan.FromSeconds(1));
        stage.Game.Unanswered = _ => false;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var silence = stage.Game.Calls.Last(c => !c.Answered).At;
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.True(said.At - silence >= RoundDriver.HandOverWait, $"\"nobody took\" {said.At - silence} after a renewal that got no answer");
        // A game that stops for good: the open round is refunded, and no round is left live.
        Assert.Equal(RoundStatus.Voided, stage.Game.Round!.Status);
        Assert.Contains("drain done: round #1 is Voided; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    // ---- "Nobody took it" counts turns that were answered, with nothing in a successor's way (D3-3) ----

    /// <summary>
    /// Review P5.6 round 3, D3-3 (a), as round 4 left it (D4-3). Here every renewal takes 1.9 s to be answered (a
    /// database in distress; within its budget): the drain's turns are 2.1 s apart, and each counts the 1.9 s its own
    /// query took — the database was answering through them, a successor's ask as slowly as this driver's. "Nobody
    /// took the lease" is said at the third answered turn of the wait, 4.2 s after the offer: not at the second
    /// (3.8 s counted, but one long turn is never the whole wait: the turns after it must span a successor's second,
    /// and on this database the next one does), and not after eight turn-periods (16.8 s), as it was while a turn
    /// counted two polls whatever it had cost.
    /// </summary>
    [Fact]
    public Task A_turn_whose_own_queries_were_slow_counts_for_what_they_took_and_nobody_took_needs_three_answers() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();

        stage.Game.Delays = call => call == StoreCall.RenewLease ? TimeSpan.FromMilliseconds(1_900) : TimeSpan.Zero;
        await stage.RunUntilAsync(() => stage.Log.Lines.Any(l => l.Message.Contains("nobody took", StringComparison.Ordinal)) || draining.IsCompleted, "nobody took it");
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        stage.Game.Delays = _ => TimeSpan.Zero;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        // The turn that began the wait, and two after it: 1.9 s and 3.8 s on the count.
        var turns = stage.Game.Calls.Count(c => c is { Call: StoreCall.RenewLease, Answered: true } && c.At > offered && c.At <= said.At);
        Assert.Equal(2, turns);
        Assert.Equal(TimeSpan.FromMilliseconds(2 * 2_100), said.At - offered);
    });

    // ---- The wait for a successor is bounded in TIME as well: a slow turn counts for what it took (D4-3) ----

    /// <summary>
    /// Review P5.6 round 4, D4-3. A full stop — nobody to hand the round to — on a database that answers every
    /// statement in a second and a half: slowly, and inside every budget (two seconds for a renewal, an offer or a
    /// read; a close is six such statements and a settlement twelve, as the store's are). The round is closed here,
    /// late; nobody takes the lease; the round is settled — and the drain is done inside its share of the stop (sixty
    /// seconds on the same clock). The wait for a successor used to be eight turn-PERIODS whatever a turn cost —
    /// 25.6 s here — and the share ran out in the middle of the settlement: the round was left closed, its stakes in
    /// escrow, until a host started again.
    /// <list type="bullet">
    /// <item>The stop meets the round 7.9 s before its close: the lease is offered after the close, "nobody took" is
    ///   said two turns of 3.2 s after the offer — 10.9 s after the close — the settlement was due by then and takes
    ///   eighteen seconds; one more turn and the last line's read: 53.3 s.</item>
    /// <item>12 s before: the lease is offered BEFORE the round's last seconds, and the wait begins again once the
    ///   round is closed here — its three answers counted anew, 9.4 s after the close: 56.5 s.</item>
    /// <item>15.85 s before — the latest stop whose round still comes within its last seconds before the wait is over,
    ///   and the longest of all: 59.7 s. A database slower than this one does not end such a round inside the share,
    ///   whatever the waits: the statements alone take it.</item>
    /// </list>
    /// </summary>
    [Theory]
    [InlineData(7_900, 10_900, 53_300)]
    [InlineData(12_000, 9_400, 56_500)]
    [InlineData(15_850, 9_400, 59_700)]
    public Task A_full_stop_on_a_database_that_answers_slowly_still_ends_its_round_inside_its_share(int closesIn, int nobodyAfterTheClose, int done) => OffContext(async () =>
    {
        // Production's timings: the keeper renews beside the drain, as it does, through statements this long.
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromMilliseconds(closesIn), Parameters), LeaseTiming.Production);
        var statement = TimeSpan.FromMilliseconds(1_500);
        stage.Game.Delays = call => call switch
        {
            StoreCall.Close => 6 * statement,
            StoreCall.Settle or StoreCall.Void => 12 * statement,
            _ => statement,
        };
        var stopped = stage.Clock.GetUtcNow();
        using var share = new CancellationTokenSource(Realtime.SocketDrain.ParticipantsShare, stage.Clock);

        var draining = await stage.DrainAsync(share.Token);
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Equal(RoundStatus.Settled, stage.Game.Round!.Status);
        Assert.Contains("drain done: round #1 is Settled; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error);
        var close = Assert.Single(stage.Game.Calls, c => c is { Call: StoreCall.Close, Applied: true });
        var nobody = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(nobodyAfterTheClose), nobody.At - close.At);
        Assert.Equal(TimeSpan.FromMilliseconds(done), stage.Clock.GetUtcNow() - stopped);
        Assert.False(share.IsCancellationRequested);
    });

    /// <summary>
    /// What the bound must not undo (round 3's D3-3 a): a host that DID NOT RUN for three seconds has not waited three
    /// seconds. The clock jumps three seconds while the drain sleeps between two turns — nothing was asked meanwhile,
    /// by anybody on a machine that starved — and the turn that follows counts for two polls, as before: "nobody took
    /// the lease" is said 5.6 s after the offer (3 s of nothing, 0.4 s for it, and thirteen turns of 0.2 s), not 3.
    /// Only the time a turn's OWN queries took, each of them answered, is counted in full.
    /// </summary>
    [Fact]
    public Task A_host_that_did_not_run_for_three_seconds_has_not_waited_three_seconds_for_a_successor() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();

        stage.Clock.Advance(TimeSpan.FromSeconds(3));
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(5_600), said.At - offered);
    });

    /// <summary>
    /// And one slow turn is not the whole wait, however long it was: "nobody took the lease" is never said in the turn
    /// that follows the one that began the wait. Here that turn's renewal takes 3.2 s to be answered — more than the
    /// whole wait — and a successor asks a tenth of a second after it: it is handed the round. (A machine that stalls
    /// with a query in flight stalls the successor too. Since round 5, D5-2, this is one case of the rule that a turn
    /// that jumped is followed by a successor's whole acquisition period — below — and no longer a floor of three turns.)
    /// </summary>
    [Fact]
    public Task One_slow_turn_is_not_the_whole_wait_a_successor_that_asks_right_after_it_is_handed_the_round() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var slow = 0;
        stage.Game.Delays = call => call == StoreCall.RenewLease && Interlocked.Exchange(ref slow, 1) == 0 ? TimeSpan.FromMilliseconds(3_200) : TimeSpan.Zero;

        // The slow renewal is answered 3.4 s after the offer; the successor asks at 3.5 s; this driver's next turn is at 3.6 s.
        await stage.RunForAsync(TimeSpan.FromMilliseconds(3_500));
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal((RoundStatus.Open, "host-green"), (stage.Game.Round!.Status, stage.Game.HolderHost));
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void or StoreCall.Close);
    });

    // ---- A turn that JUMPED may be a host that did not run: the successor is owed its period after it (D5-2) ----

    /// <summary>
    /// Review P5.6 round 5, D5-2. The driver cannot tell a database that took three seconds from a host that did not run
    /// for three seconds with the answer already in its socket: a turn's own queries count in full (D4-3), so a machine
    /// that stalls — both colours on it — while a renewal is out has "waited" for its whole stall. Here that renewal
    /// takes 3.2 s, in the turn right after the offer (the reviewer's sequence) or six turns into the wait (the worse
    /// one: the count was complete in that very turn), and the successor asks nine tenths of a second after it is
    /// answered — inside its own acquisition period, which is all a successor back from the same stall can be held to.
    /// It is handed the round. The drain used to say "nobody took the lease" one poll after the slow answer in the
    /// first case and IN its turn in the second, and refunded a round a live successor was about to take.
    /// </summary>
    [Theory]
    [InlineData(0, 4_300)]
    [InlineData(1_000, 5_300)]
    public Task A_successor_that_asks_within_its_period_after_a_turn_that_jumped_is_handed_the_round(int quietFirst, int asksAfterTheOffer) => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();
        await stage.RunForAsync(TimeSpan.FromMilliseconds(quietFirst));
        var slow = 0;
        stage.Game.Delays = call => call == StoreCall.RenewLease && Interlocked.Exchange(ref slow, 1) == 0 ? TimeSpan.FromMilliseconds(3_200) : TimeSpan.Zero;

        await stage.RunUntilAsync(() => stage.Clock.GetUtcNow() - offered >= TimeSpan.FromMilliseconds(asksAfterTheOffer) || draining.IsCompleted, "the successor asks");
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal((RoundStatus.Open, "host-green"), (stage.Game.Round!.Status, stage.Game.HolderHost));
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void or StoreCall.Close);
    });

    /// <summary>
    /// The same two stalls with nobody to take the lease: "nobody took" is said one acquisition period
    /// (<see cref="LeaseTiming.Acquire"/>, a second) after the answer of the turn that jumped — five turns — and not
    /// the remaining thirteen: 4.4 s and 5.4 s after the offer. One second, exactly: the count itself was complete.
    /// </summary>
    [Theory]
    [InlineData(0, 4_400)]
    [InlineData(1_000, 5_400)]
    public Task After_a_turn_that_jumped_nobody_took_is_said_one_acquisition_period_later(int quietFirst, int saidAfterTheOffer) => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();
        await stage.RunForAsync(TimeSpan.FromMilliseconds(quietFirst));
        var slow = 0;
        stage.Game.Delays = call => call == StoreCall.RenewLease && Interlocked.Exchange(ref slow, 1) == 0 ? TimeSpan.FromMilliseconds(3_200) : TimeSpan.Zero;

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(saidAfterTheOffer), said.At - offered);
        Assert.Equal(DriverStage.NoKeeper.Acquire, TimeSpan.FromMilliseconds(saidAfterTheOffer - quietFirst - 200 - 3_200));
    });

    /// <summary>
    /// Every jump is owed its period, not the first only: a turn that jumped, a turn answered at once, and a second
    /// jump (the machine stalled again) — "nobody took" is said a second after the SECOND answer, 8 s after the offer,
    /// not in its turn (7 s) on the strength of the second that followed the first. What is NOT a jump: a slow turn
    /// right after a slow turn — one database answering slowly, which a successor's ask is answered by as slowly
    /// (<see cref="A_turn_whose_own_queries_were_slow_counts_for_what_they_took_and_nobody_took_needs_three_answers"/>
    /// and <see cref="A_full_stop_on_a_database_that_answers_slowly_still_ends_its_round_inside_its_share"/>, whose
    /// times do not move).
    /// </summary>
    [Fact]
    public Task A_second_jump_is_owed_its_own_period() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();
        var renewals = 0;
        // The first renewal after the offer and the third: 3.2 s each; the one between them, at once.
        stage.Game.Delays = call =>
            call == StoreCall.RenewLease && Interlocked.Increment(ref renewals) is 1 or 3 ? TimeSpan.FromMilliseconds(3_200) : TimeSpan.Zero;

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        // 0.2 + 3.2 (the first jump), 0.2 (a turn at once), 0.2 + 3.2 (the second jump), and a second: 8 s.
        Assert.Equal(TimeSpan.FromMilliseconds(8_000), said.At - offered);
    });

    /// <summary>
    /// The rule must not keep a stop from ENDING (D5-2): on a database whose slow answers keep coming less than a second
    /// after the last jump — two turns at once, one of 0.6 s, again and again; or two of 0.45 s and one at once — every
    /// third turn is a jump, and no second passes without one. The turns that did not jump are counted by themselves:
    /// once THEY add up to the whole wait, "nobody took" is said — 9.4 s and 7.3 s after the offer (3.6 s and 4.3 s
    /// before this rule). Without that the wait never ended, and a full stop ran out of its share with the round left
    /// as it was.
    /// </summary>
    [Theory]
    [InlineData(600, 0, 0, 9_400)]
    [InlineData(450, 450, 0, 7_300)]
    public Task Jumps_that_keep_coming_do_not_keep_the_wait_from_ending(int first, int second, int third, int saidAfterTheOffer) => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();
        int[] pattern = [first, second, third];
        var renewals = -1;
        stage.Game.Delays = call =>
            call == StoreCall.RenewLease ? TimeSpan.FromMilliseconds(pattern[Interlocked.Increment(ref renewals) % pattern.Length]) : TimeSpan.Zero;

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(saidAfterTheOffer), said.At - offered);
    });

    /// <summary>
    /// The count without jumps starts again with the wait, as the count itself does (D5-2). The lease is on offer two
    /// seconds before the round's last seconds; the round is closed here, and the wait begins anew: 1.2 s of turns
    /// answered at once, then a turn that jumps (3.2 s). "Nobody took" is said a second after that turn's answer —
    /// 5.6 s after the close. With the two seconds counted BEFORE the close still on the books, the turns that did
    /// not jump would "add up to the whole wait" at the jump itself, and it was said there, 4.6 s after the close.
    /// </summary>
    [Fact]
    public Task The_turns_counted_before_a_close_made_here_do_not_stand_in_for_the_wait_after_it() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Round!.Status == RoundStatus.Closed || draining.IsCompleted, "the round is closed");
        await stage.RunForAsync(TimeSpan.FromMilliseconds(1_200));
        var slow = 0;
        stage.Game.Delays = call => call == StoreCall.RenewLease && Interlocked.Exchange(ref slow, 1) == 0 ? TimeSpan.FromMilliseconds(3_200) : TimeSpan.Zero;

        await stage.RunUntilAsync(() => stage.Log.Lines.Any(l => l.Message.Contains("nobody took", StringComparison.Ordinal)) || draining.IsCompleted, "nobody took it");

        var close = Assert.Single(stage.Game.Calls, c => c is { Call: StoreCall.Close, Applied: true });
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(5_600), said.At - close.At);
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;
    });

    /// <summary>
    /// And what is NOT owed a period (D5-2, the limit): a host that did not run while the drain SLEPT between two turns.
    /// That stall was never counted as waiting — two polls of it at the most (D3-3 a) — so the count that completes in
    /// the turn after it is made of 2.6 s in which this driver ran, and asked, every fifth of a second. "Nobody took"
    /// is said in that turn: 5.6 s after the offer, with three of them not run.
    /// </summary>
    [Fact]
    public Task A_host_that_did_not_run_while_the_drain_slept_is_owed_no_period_its_stall_was_not_counted() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(40), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var offered = stage.Clock.GetUtcNow();
        await stage.RunForAsync(TimeSpan.FromMilliseconds(2_600));

        stage.Clock.Advance(TimeSpan.FromSeconds(3));
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(5_600), said.At - offered);
    });

    /// <summary>
    /// D3-3 (b). The lease is on offer when the round comes within its last seconds: this host closes it, and only THEN
    /// does it wait for a successor — three seconds of answered turns from the close on. The turns it spent waiting for
    /// the close count for nothing: it used to say "nobody took the lease" in the very turn after its close, with the
    /// seven seconds since its offer on the count.
    /// </summary>
    [Fact]
    public Task The_wait_for_a_successor_starts_again_once_the_round_was_closed_here() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var close = Assert.Single(stage.Game.Calls, c => c is { Call: StoreCall.Close, Applied: true });
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(RoundDriver.HandOverWait, said.At - close.At);
        Assert.Equal(RoundStatus.Settled, stage.Game.Round!.Status);
    });

    /// <summary>
    /// The same switch with its successor a little late: it asks two seconds after the close — inside the wait that
    /// begins there — and is handed the round. Nothing is said of "nobody", and the settlement is the successor's.
    /// </summary>
    [Fact]
    public Task A_successor_that_asks_two_seconds_after_a_close_made_here_is_handed_the_round() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Round!.Status == RoundStatus.Closed || draining.IsCompleted, "the round is closed");

        await stage.RunForAsync(TimeSpan.FromSeconds(2));
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Closed, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.Settle);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning);
    });

    /// <summary>
    /// D3-3 (c). The database's clock is six seconds behind this host's: the close is refused for the whole guard and
    /// given up a second before the database's close time; the lease is offered with the round open. From the
    /// database's close time on nobody can be given that lease — and this host, which is there, closes the round in the
    /// turn that finds it due: on the database's time, not three seconds late. The wait for a successor begins there.
    /// It used to count through: "nobody took" three seconds after the offer, and only then the close, two seconds late.
    /// </summary>
    [Fact]
    public Task A_round_that_comes_due_while_a_successor_is_waited_for_is_closed_at_once_and_the_wait_starts_again() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.DatabaseAhead = TimeSpan.FromSeconds(-6);
            game.ShowOpen(TimeSpan.FromSeconds(9), Parameters);
        });
        var round = stage.Game.Round!;
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Single(stage.Log.Lines, l => l.Message.Contains("round #1 could not be closed", StringComparison.Ordinal));
        var close = Assert.Single(stage.Game.Calls, c => c is { Call: StoreCall.Close, Applied: true });
        var ended = stage.Game.Round!;
        // Closed in the turn that found it due on the database's clock: at its close time, to the instant on this clock.
        Assert.Equal(round.ClosesAt, ended.ClosedAt);
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(RoundDriver.HandOverWait, said.At - close.At);
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid && c.Applied);
    });

    // ---- An offer that IS on the row when the close time passes (the store's NoCloseOverdue, with a driver: D3-7) ----

    /// <summary>
    /// Review P5.6 round 3, D3-7 — the case the bar on an offered lease exists for, played whole. The old colour's offer
    /// reaches the database seven seconds before the close, and its answer is lost; from then on the database answers
    /// nobody until half a second past the close time. The successor asks first and is BARRED: the lease is on offer,
    /// but an open round is past its close, and the host that was there closes it. The old colour does, a second late;
    /// only then is the successor given the lease, and the round is its to settle. Nothing is frozen, nothing refunded.
    /// Without the bar the successor took the lease at its first ask, stamped after the close time — and could only
    /// refund a round whose driver was alive.
    /// </summary>
    [Fact]
    public Task An_offer_on_the_row_across_the_close_bars_the_successor_until_the_old_colour_has_closed_the_round() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var round = stage.Game.Round!;
        // The offer is applied and its answer lost; nothing after it is answered.
        stage.Game.AnswerLost = call => call == StoreCall.OfferLease;
        stage.Game.Then = call =>
        {
            if (call.Call == StoreCall.OfferLease)
            {
                stage.Game.Unanswered = _ => true;
            }
        };
        var draining = await stage.DrainAsync();
        Assert.True(stage.Game.Offered, "the offer was to reach the database");

        await stage.RunForAsync(TimeSpan.FromMilliseconds(7_500));
        stage.Game.Then = null;
        stage.Game.AnswerLost = _ => false;
        stage.Game.Unanswered = _ => false;
        var barred = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => stage.Game.Round!.Status != RoundStatus.Open || draining.IsCompleted, "the round is closed");
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Null(barred);
        Assert.NotNull(successor);
        var closed = stage.Game.Round!;
        Assert.Equal(RoundStatus.Closed, closed.Status);
        // By the old colour, at its first answered turn: a second after the round's close time.
        Assert.Equal(round.ClosesAt + TimeSpan.FromSeconds(1), closed.ClosedAt);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void && c.Applied);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.Settle);
        // A hand-over: the turn after its close offered again, and was answered. The round goes on at its new holder's.
        Assert.Equal(2, stage.Game.Calls.Count(c => c is { Call: StoreCall.OfferLease, Applied: true }));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning && !l.Message.Contains("could not reach the database", StringComparison.Ordinal));
        Assert.Single(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Closed and goes on there", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// What the bar does not do (D3-8, 1): the lease is never OFFERED inside the last seconds of betting, but an offer
    /// made before them stays on the row through them, and is taken there — up to the close time itself. A successor
    /// that asks two seconds before the close is handed the lease: stamped before the close time, it was there, and the
    /// close is its own to make.
    /// </summary>
    [Fact]
    public Task An_offer_made_before_the_last_seconds_is_still_taken_inside_them_and_the_taker_closes_the_round() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var round = stage.Game.Round!;
        var draining = await stage.DrainAsync();
        Assert.True(stage.Game.Offered, "the offer was to be made seven seconds before the close");

        await stage.RunForAsync(TimeSpan.FromSeconds(5));
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning);
        // The taker was there at the close time: the close is its own, the freeze of a missed close is not.
        await stage.RunForAsync(round.ClosesAt - stage.Clock.GetUtcNow());
        Assert.False(await stage.Game.FreezeMissedCloseAsync(successor, round.Id, Ct));
        Assert.True(await stage.Game.CloseAsync(successor, round.Id, new Dice(1, 2, 3), Ct));
    });

    // ---- An open round near its close, or past it, is closed HERE first — however long the database was away (D2-2) ----

    /// <summary>
    /// Seven seconds before the close the drain reads the round and may hand it over — and its offer gets no answer, nor
    /// anything else, until a second after the close time. The facts are read again: the round is open past its close,
    /// this driver was there, and it closes the round, late; only then is the lease offered, and the successor only
    /// settles. The offer used to be asked again, alone, until it went through — a second after the close, for a round
    /// still open: the successor that took it "was not there" and refunded the round.
    /// </summary>
    [Fact]
    public Task An_offer_that_could_not_be_made_before_the_close_is_not_made_after_it_the_round_is_closed_here_first() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(7), Parameters));
        var round = stage.Game.Round!;
        // The database goes away under the drain's first offer.
        var away = false;
        var back = false;
        stage.Game.Unanswered = call => away || (call == StoreCall.OfferLease && !back && (away = true));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Clock.GetUtcNow() >= round.ClosesAt + TimeSpan.FromSeconds(1), "a second past the close");
        Assert.True(away, "the drain was to have tried its offer by now");

        back = true;
        away = false;
        // The successor asks first, as it will: nothing is on offer.
        Assert.Null(stage.Game.AskAs("host-green"));
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        var closed = stage.Game.Round!;
        Assert.Equal(RoundStatus.Closed, closed.Status);
        Assert.True(closed.ClosedAt > round.ClosesAt + TimeSpan.FromSeconds(1), "the round was to be closed late, after the outage");
        // Never an open round on offer inside its last seconds, or past its close.
        Assert.All(
            stage.Game.Calls.Where(c => c.Call == StoreCall.OfferLease && c.Applied),
            offer => Assert.False(
                offer.Round is { Status: RoundStatus.Open } open && open.ClosesAt - offer.At < RoundDriver.HandOverGuard,
                $"the lease was offered at {offer.At:HH:mm:ss.fff} with the round open and closing at {offer.Round?.ClosesAt:HH:mm:ss.fff}"));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void || (c.Call == StoreCall.FreezeMissedClose && c.Applied));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    });

    /// <summary>
    /// The drain waits for a close three seconds away, and the database is gone from a second before it until eleven
    /// seconds after: longer than the lease lasts. Nobody took the lapsed lease; it is this driver's to renew, and the
    /// round its to close — late, as the step loop would. The drain used to measure its patience with the close from the
    /// close TIME, straight through the outage: the first refusal it was answered ended it ("could not be closed"), the
    /// lease was revived only to say "nobody took it", and the round was frozen and refunded.
    /// </summary>
    [Fact]
    public Task A_database_away_across_the_close_for_longer_than_the_lease_leaves_the_draining_driver_to_close_the_round_late() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(3), Parameters));
        var round = stage.Game.Round!;
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Clock.GetUtcNow() >= round.ClosesAt - TimeSpan.FromSeconds(1), "a second before the close");

        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(12));
        stage.Game.ExpireLease();
        stage.Game.Unanswered = _ => false;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var ended = stage.Game.Round!;
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.True(ended.ClosedAt >= round.ClosesAt + TimeSpan.FromSeconds(11), "the round was to be closed late, after the outage");
        Assert.Equal(1, stage.Game.Epoch);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Message.Contains("could not be closed", StringComparison.Ordinal));
    });

    /// <summary>
    /// The patience a drain has with a close the database REFUSES runs over refusals it was answered, one after the
    /// other — not across an outage. Here this host's clock is six seconds ahead of the database's: at the close time, by
    /// its own clock, the database says "not due"; then it says nothing for five seconds; then "not due" for half a second
    /// more, and the round is closed on the database's clock. Counted from the first refusal straight through the
    /// silence, the patience was spent at the next answer — half a second before the round could be closed.
    /// </summary>
    [Fact]
    public Task The_patience_with_a_close_the_database_refuses_does_not_run_across_an_outage() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.DatabaseAhead = TimeSpan.FromSeconds(-6);
            game.ShowOpen(TimeSpan.FromSeconds(8), Parameters);
        });
        var round = stage.Game.Round!;
        var draining = await stage.DrainAsync();
        // By this host's clock the round closes in two seconds; half a second past that the database goes away.
        await stage.RunUntilAsync(() => stage.Clock.GetUtcNow() >= round.ClosesAt + TimeSpan.FromMilliseconds(500), "past the close by this host's clock");
        Assert.Contains(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Answered && !c.Applied);

        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(5));
        stage.Game.Unanswered = _ => false;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Equal(RoundStatus.Settled, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Message.Contains("could not be closed", StringComparison.Ordinal));
    });

    /// <summary>
    /// And the patience ends: this host's clock is half a minute ahead of the database's, and the database goes on
    /// answering "not due". After <see cref="RoundDriver.HandOverGuard"/> of such answers, counted from the first, the
    /// drain says so and goes on — to the offer it had held back until then, to its wait for a successor, and, the game
    /// stopping with a round the database still holds open and not due, to the refund. It does not ask for the close
    /// until the drain's time is up.
    /// </summary>
    [Fact]
    public Task A_close_the_database_goes_on_refusing_is_given_up_after_the_guard_and_the_drain_goes_on() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.DatabaseAhead = TimeSpan.FromSeconds(-30);
            game.ShowOpen(TimeSpan.FromSeconds(32), Parameters);
        });
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var refused = stage.Game.Calls.First(c => c.Call == StoreCall.Close && c.Answered && !c.Applied).At;
        var gaveUp = Assert.Single(stage.Log.Lines, l => l.Message.Contains("round #1 could not be closed", StringComparison.Ordinal));
        Assert.Equal(RoundDriver.HandOverGuard, gaveUp.At - refused);
        var offer = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.OfferLease);
        Assert.Equal(gaveUp.At, offer.At);
        var nobody = Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Equal(RoundDriver.HandOverWait, nobody.At - offer.At);
        Assert.Equal(RoundStatus.Voided, stage.Game.Round!.Status);
        Assert.Contains("drain done: round #1 is Voided; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// A game that stops between five and eight seconds before a close: the round comes within its last seconds while
    /// the drain is still waiting for a successor. From there on it is this host's to close — at its time, and then
    /// settled — like any round a drain meets in its last seconds; it used to be frozen and refunded when the three
    /// seconds were up, two to five seconds before its close.
    /// </summary>
    [Fact]
    public Task A_round_that_comes_within_its_last_seconds_while_the_lease_is_on_offer_is_closed_here_not_refunded() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(6), Parameters));
        var round = stage.Game.Round!;
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var ended = stage.Game.Round!;
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.True(ended.ClosedAt >= round.ClosesAt);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
    });

    /// <summary>
    /// Whether a round is due to close is the DATABASE's clock to say. This host's clock runs six seconds behind it: it
    /// reads eight and a half seconds to the close, offers the lease, hears from nobody — and by then the round is past
    /// its close on the database's clock (where, also, nobody could have been handed the lease any more). The drain asks
    /// for the close before it would freeze the round: the database closes it, and it is settled, not refunded.
    /// </summary>
    [Fact]
    public Task A_round_due_on_the_databases_clock_is_closed_by_a_drain_that_found_no_successor_not_refunded() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.DatabaseAhead = TimeSpan.FromSeconds(6);
            game.ShowOpen(TimeSpan.FromMilliseconds(2_500), Parameters);
        });
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Equal(RoundStatus.Settled, stage.Game.Round!.Status);
        Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
    });

    /// <summary>
    /// Review P5.6 round 3, D3-2: at a full stop the three questions about an open round travel one after the other, and
    /// the database can be slow between them. Here the close is refused — the round is not due when it arrives — and by
    /// the time the freeze arrives the round IS due on the database's clock. The freeze is refused too (it carries its
    /// own condition), the drain asks again, and this time the close applies: the round is played, not refunded. The
    /// freeze used to apply whenever it arrived: the driver was there, the database held the round due, and it was voided.
    /// </summary>
    /// <remarks>
    /// The round is 5.5 s from its close when nobody has taken the lease — outside the guard — and the database's clock
    /// is six seconds further on when the freeze arrives: half a second past the close, the lease still good.
    /// </remarks>
    [Fact]
    public Task A_round_that_comes_due_between_the_refused_close_and_the_freeze_is_closed_not_refunded() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromMilliseconds(8_500), Parameters));
        var late = false;
        stage.Game.Then = made =>
        {
            // The statement after the first refused close reaches a database whose clock has passed the close time.
            if (made is { Call: StoreCall.Close, Applied: false } && !late)
            {
                late = true;
                stage.Game.DatabaseAhead = TimeSpan.FromSeconds(6);
            }
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.Contains(stage.Game.Calls, c => c is { Call: StoreCall.FreezeForVoid, Answered: true, Applied: false });
        Assert.DoesNotContain(stage.Game.Calls, c => c is { Call: StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void, Applied: true });
        Assert.Equal(RoundStatus.Settled, stage.Game.Round!.Status);
        Assert.Contains("drain done: round #1 is Settled; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    // ---- A closed round is settled when it is DUE, never at once (M2-S1; the lead's decision B) ----

    /// <summary>
    /// A game that stops with a round closed a second ago and nobody to take it: the drain settles it — nine seconds after
    /// its close, on the database's clock, like every settlement: this host's sockets are still open while it drains, and
    /// a lobby balance pushed before the dice are revealed gives the result away (V12). It used to settle at once ("the
    /// host is going, and its sockets with it"): four seconds after the close here.
    /// </summary>
    [Fact]
    public Task A_drain_with_nobody_to_take_over_settles_a_closed_round_when_it_is_due_never_at_once() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowClosed(TimeSpan.FromSeconds(1), Parameters));
        var closedAt = stage.Game.Round!.ClosedAt!.Value;
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        var settled = stage.Game.Round!;
        Assert.Equal(RoundStatus.Settled, settled.Status);
        Assert.True(settled.SettledAt >= closedAt + RoundDriver.SettleDelay, $"settled {settled.SettledAt - closedAt} after the close");
        var asked = stage.Game.Calls.Where(c => c.Call == StoreCall.Settle).ToList();
        Assert.NotEmpty(asked);
        // The delay is the database's to hold, every time it is asked — and this host does not ask before its own clock says so.
        Assert.All(asked, c => Assert.Equal(RoundDriver.SettleDelay, c.After));
        Assert.All(asked, c => Assert.True(c.At >= closedAt + RoundDriver.SettleDelay, $"asked to settle {c.At - closedAt} after the close"));
        Assert.Single(stage.Log.Lines, l => l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        Assert.Contains("drain done: round #1 is Settled; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// The drain's time runs out before the settlement is due (its share of the host's stop ended: the database had been
    /// away for most of it, say). The round stays closed — it is never settled early to be done with it — the drain ends
    /// on its token, and its last line says, as an Error, that the round is left closed and why nothing fresher is known:
    /// the drain ran out of time, not "the database did not answer". The next host to take the lease settles the round.
    /// </summary>
    [Fact]
    public Task A_drain_out_of_time_before_the_settlement_is_due_leaves_the_round_closed_and_says_so() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowClosed(TimeSpan.FromMilliseconds(500), Parameters));
        using var share = new CancellationTokenSource();
        var draining = await stage.DrainAsync(share.Token);
        await stage.RunUntilAsync(
            () => draining.IsCompleted || stage.Log.Lines.Any(l => l.Message.Contains("nobody took", StringComparison.Ordinal)), "nobody took the lease");
        await stage.RunForAsync(TimeSpan.FromSeconds(1));

        await share.CancelAsync();
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => draining);
        Assert.Equal(RoundStatus.Closed, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.Settle && c.Applied);
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Error, last.Level);
        Assert.Contains("round #1 Closed", last.Message, StringComparison.Ordinal);
        Assert.Contains("the drain ran out of its time", last.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no answer within the database budget", last.Message, StringComparison.Ordinal);
    });

    // ---- A freeze whose answer was lost (D2-4) ----

    /// <summary>
    /// The game stops, nobody takes the lease, the open round is frozen to be refunded — and the answer to the freeze is
    /// lost on its way back (the statement committed). The round is read again whatever the freeze answered, found
    /// frozen, and refunded. Asked again instead, the freeze answered "not done" (the round was no longer open), the
    /// refund was skipped on that word, and the round stayed frozen with every stake in its escrow and the host gone.
    /// </summary>
    [Fact]
    public Task A_freeze_whose_answer_was_lost_is_still_followed_by_the_refund() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        var lost = false;
        stage.Game.AnswerLost = call => call == StoreCall.FreezeForVoid && !lost && (lost = true);
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.True(lost, "the freeze's answer was to be lost");
        Assert.Equal(RoundStatus.Voided, stage.Game.Round!.Status);
        Assert.Equal(LogLevel.Information, stage.Log.Lines[^1].Level);
        Assert.Contains("drain done: round #1 is Voided; no round is left live", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    // ---- A lease that had lapsed is renewed, THEN offered, and a successor waited for (D2-5) ----

    /// <summary>
    /// The stop reaches a driver whose lease has just lapsed, untaken (the database was away for a lifetime, and is
    /// back). The drain renews it — an expired lease lets nothing through — and then OFFERS it and waits, as for any
    /// hand-over: the successor takes it and the round goes on. An offer refused because the lease had lapsed used to be
    /// followed by the renewal and, straight after, by "nobody took it": the round was frozen and refunded with the
    /// successor never asked — and unable to take a lease that was good again and not on offer.
    /// </summary>
    [Fact]
    public Task A_drain_whose_lease_had_lapsed_renews_it_and_then_offers_it_and_waits_for_a_successor() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        stage.Game.ExpireLease();
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    });

    // ---- What the drain says of the lease is what the database says (D2-6) ----

    /// <summary>
    /// The lease was taken from under the driver before its drain (it had lapsed, another host took it), and the first
    /// renewal that would say so gets no answer. No answer is not "still mine": the drain asks again, is refused, and
    /// says the lease was taken — one Warning, and a last line that names the round as its new holder's. One failed
    /// renewal used to bring back "nobody took lease epoch N; ending the round" and, with every statement of that
    /// refused, the Error "still Open: lease epoch N is still this host's" — about a round another host was driving.
    /// </summary>
    [Fact]
    public Task A_renewal_without_an_answer_does_not_make_a_drain_say_nobody_took_a_lease_somebody_took() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        stage.Game.ExpireLease();
        Assert.NotNull(stage.Game.AskAs("host-green"));
        var failed = false;
        stage.Game.Unanswered = call => call == StoreCall.RenewLease && !failed && (failed = true);
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.True(failed, "a renewal was to go unanswered");
        Assert.Single(stage.Log.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains("lease epoch 1 was taken by another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Open", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
    });

    /// <summary>
    /// A successor that was slow takes the lease — still on offer — between the old colour's freeze of the round and its
    /// refund: the refund is refused, and is the new holder's to make. The drain's last line says so, from what the
    /// database says of the lease. It used to trust the lease it remembered: "drain done with round #N still Voiding:
    /// lease epoch N is still this host's", an Error, about a round its new holder was refunding.
    /// </summary>
    [Fact]
    public Task A_lease_taken_between_the_drains_freeze_and_its_refund_ends_in_a_line_that_says_whose_the_round_is() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        TaiXiuLease? successor = null;
        stage.Game.Then = call =>
        {
            if (call is { Call: StoreCall.FreezeForVoid, Applied: true })
            {
                successor = stage.Game.AskAs("host-green");
            }
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Voiding, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        // A round this switch refunds: the last line says so, and is not an Information among the others (D3-4).
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Warning, last.Level);
        Assert.Contains(
            "drain done: lease epoch 1 is another host's now; round #1 was Voiding and its new holder can only refund it", last.Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// The drain FAILS — its settlement meets a fault that will not pass — at the moment a slow successor takes the lease
    /// it had on offer. On its way out the drain asks the database whose the lease is, and says the round is the new
    /// holder's. What it remembered of the lease said "still this host's": the last line was an Error about a round with
    /// nobody driving it, while another host was.
    /// </summary>
    [Fact]
    public Task A_drain_that_fails_says_whose_the_lease_is_as_the_database_has_it_not_as_it_remembers_it() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowClosed(TimeSpan.FromSeconds(1), Parameters));
        TaiXiuLease? successor = null;
        stage.Game.Fails = call =>
        {
            if (call != StoreCall.Settle)
            {
                return null;
            }

            successor = stage.Game.AskAs("host-green");
            return new InvalidDataException("a failure nobody expected");
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");

        await Assert.ThrowsAsync<InvalidDataException>(() => draining);
        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Closed, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error);
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Closed", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    // ---- What the old colour says of a lease that changed hands is what happened to it (D3-4) ----

    /// <summary>
    /// Review P5.6 round 3, D3-4, timeline 1: a healthy hand-over. The offer commits and its answer is lost; the
    /// successor takes the lease it finds on offer. The old colour, refused at its next renewal, used to say "lease
    /// epoch 1 was taken by another host" — the Warning of a lease stolen from a driver that had not offered it, and the
    /// counter "lost". It knows better: it SENT an offer of that lease and never heard back. It says so, as Information.
    /// </summary>
    [Fact]
    public Task A_lease_taken_after_an_offer_whose_answer_was_lost_is_not_said_to_have_been_stolen() => OffContext(async () =>
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var numbers = new MeterRecorder(metrics.Meter);
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters), metrics: metrics);
        TaiXiuLease? successor = null;
        stage.Game.AnswerLost = call => call == StoreCall.OfferLease;
        stage.Game.Then = call =>
        {
            if (call.Call == StoreCall.OfferLease)
            {
                successor = stage.Game.AskAs("host-green");
            }
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning && l.Message.Contains("lease", StringComparison.Ordinal));
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 was taken by another host", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, said.Level);
        Assert.Contains("it may have been on offer", said.Message, StringComparison.Ordinal);
        Assert.Equal(1, numbers.Sum("taixiu.lease", "taken"));
        Assert.Equal(0, numbers.Sum("taixiu.lease", "lost"));
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Open and goes on there", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// The same, with the old colour asking again before it learns: its first offer got no answer (and was applied), the
    /// successor takes the lease on that offer, and the second offer is answered "not applied". That answer says nothing
    /// of the first: the lease is still one this driver sent an offer of.
    /// </summary>
    [Fact]
    public Task An_offer_refused_after_one_that_got_no_answer_does_not_unsay_the_one_that_was_sent() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        var lost = false;
        TaiXiuLease? successor = null;
        stage.Game.AnswerLost = call => call == StoreCall.OfferLease && !lost && (lost = true);
        stage.Game.Then = call =>
        {
            // The turn after the lost answer: renewed, the round read — and the successor takes the lease on offer
            // before this driver's second offer arrives.
            if (lost && successor is null && call.Call == StoreCall.ReadLatestRound)
            {
                successor = stage.Game.AskAs("host-green");
            }
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(2, stage.Game.Calls.Count(c => c.Call == StoreCall.OfferLease));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning && l.Message.Contains("lease", StringComparison.Ordinal));
        Assert.Single(stage.Log.Lines, l => l.Message.Contains("it may have been on offer", StringComparison.Ordinal));
    });

    /// <summary>
    /// And the other side of it: a lease that lapsed and was taken BEFORE this driver's one offer of it reached the
    /// database — the offer is answered "not applied" — was never on offer. That one was taken from under the driver:
    /// the Warning stays a Warning.
    /// </summary>
    [Fact]
    public Task A_lease_taken_before_its_only_offer_was_refused_is_still_said_to_have_been_taken_from_the_driver() => OffContext(async () =>
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var numbers = new MeterRecorder(metrics.Meter);
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters), metrics: metrics);
        TaiXiuLease? successor = null;
        stage.Game.Then = call =>
        {
            // Between the drain's first renewal and its offer: the lease runs out and another host takes it.
            if (successor is null && call.Call == StoreCall.ReadLatestRound)
            {
                stage.Game.ExpireLease();
                successor = stage.Game.AskAs("host-green");
            }
        };
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Contains(stage.Game.Calls, c => c is { Call: StoreCall.OfferLease, Answered: true, Applied: false });
        var said = Assert.Single(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 was taken by another host", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, said.Level);
        Assert.DoesNotContain("on offer", said.Message, StringComparison.Ordinal);
        Assert.Equal(1, numbers.Sum("taixiu.lease", "lost"));
        Assert.Equal(0, numbers.Sum("taixiu.lease", "taken"));
    });

    /// <summary>
    /// D3-4, timeline 2: a round the deploy refunds. The offer is answered; then the database is away past the round's
    /// close time and past the lease's lifetime; the successor takes the EXPIRED lease, stamped after the close time —
    /// it was not there, and the database lets it do one thing with that round: refund it. The old colour used to end
    /// on two Information lines, "handed over" and "round #1 was Open and goes on there". It does not go on: the last
    /// line says, as a Warning, that the lease's new holder can only refund it.
    /// </summary>
    [Fact]
    public Task A_round_left_open_past_its_close_to_a_holder_that_was_not_there_is_said_to_be_one_it_can_only_refund() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(12), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(13));
        stage.Game.ExpireLease();
        var successor = stage.Game.AskAs("host-green");
        stage.Game.Unanswered = _ => false;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Warning, last.Level);
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Open and its new holder can only refund it", last.Message, StringComparison.Ordinal);
        Assert.Contains("it was still open past its close time when the lease was taken", last.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Message.Contains("goes on there", StringComparison.Ordinal));
    });

    /// <summary>
    /// Not every round found open past its close under another host's lease is one to refund. Here the successor took
    /// the lease on offer while the round still took bets; then this host alone could not reach the database until the
    /// close time had passed. The successor was there at the close time: it closes the round, however late. Nothing to
    /// warn of — "goes on there" is the truth.
    /// </summary>
    [Fact]
    public Task A_round_left_open_past_its_close_to_a_holder_that_was_there_goes_on_there() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(12), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        var successor = stage.Game.AskAs("host-green");
        stage.Game.Unanswered = _ => true;
        await stage.RunForAsync(TimeSpan.FromSeconds(13));
        stage.Game.Unanswered = _ => false;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        Assert.True(stage.Game.Round.ClosesAt < stage.Clock.GetUtcNow());
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Information, last.Level);
        Assert.Contains("drain done: lease epoch 1 is another host's now; round #1 was Open and goes on there", last.Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// D3-4, timeline 3. The renewal is refused — the lease is the successor's, and the driver says "handed over" — and
    /// then the one read of the last line fails. Whose the lease is, the thing that matters, was read: the round is
    /// another host's to drive. A Warning that the round could not be read; not the Error of a round left with nobody.
    /// </summary>
    [Fact]
    public Task A_last_line_that_cannot_be_read_after_the_lease_was_handed_over_is_a_warning_not_an_error() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters));
        var draining = await stage.DrainAsync();
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");

        var successor = stage.Game.AskAs("host-green");
        // Every read from here on fails; the renewal that says the lease is gone is answered.
        stage.Game.Unanswered = call => call is StoreCall.ReadLatestRound or StoreCall.ReadStanding;
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error);
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Warning, last.Level);
        Assert.Contains("drain done: lease epoch 1 is another host's now; how the round was left could not be read", last.Message, StringComparison.Ordinal);
        Assert.Contains("the drain last read round #1 Open", last.Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// The same failure with the lease still this driver's, as far as anything it was told goes: the round may be left
    /// with nobody driving it. That stays an Error.
    /// </summary>
    [Fact]
    public Task A_last_line_that_cannot_be_read_with_the_lease_still_this_drivers_stays_an_error() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowClosed(TimeSpan.FromSeconds(1), Parameters));
        stage.Game.Fails = call => call == StoreCall.Settle ? new InvalidDataException("a failure nobody expected") : null;
        stage.Game.Unanswered = call => call == StoreCall.ReadStanding;
        var draining = await stage.DrainAsync();

        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");

        await Assert.ThrowsAsync<InvalidDataException>(() => draining);
        var last = stage.Log.Lines[^1];
        Assert.Equal(LogLevel.Error, last.Level);
        Assert.Contains("drain done, lease epoch 1; how the round was left could not be read", last.Message, StringComparison.Ordinal);
        Assert.Contains("the drain last read round #1 Closed", last.Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// A read of the round that never comes back — a connection that died without a reset — costs a drain's turn the
    /// budget of a renewal (two seconds on production's timings), not the command timeout (thirty): the turn is given up,
    /// taken again a second later, and the drain goes on the moment the database answers. On production's timings, with
    /// the keeper renewing beside it.
    /// </summary>
    [Fact]
    public Task A_read_that_never_answers_costs_a_drains_turn_a_renewals_budget_and_the_drain_goes_on() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(30), Parameters), LeaseTiming.Production);
        var hanging = true;
        stage.Game.Hangs = call => call == StoreCall.ReadLatestRound && hanging;
        var draining = await stage.DrainAsync();

        await stage.RunForAsync(TimeSpan.FromSeconds(7));
        hanging = false;
        await stage.RunUntilAsync(() => stage.Game.Offered || draining.IsCompleted, "the lease is offered");
        var successor = stage.Game.AskAs("host-green");
        await stage.RunUntilAsync(() => draining.IsCompleted, "the drain ends");
        await draining;

        Assert.NotNull(successor);
        // Asked at once, given up after the budget, asked again a second after that: three reads in seven seconds.
        var unanswered = stage.Game.Calls.Where(c => c.Call == StoreCall.ReadLatestRound && !c.Answered).Select(c => c.At).ToList();
        var turn = LeaseTiming.Production.RenewBudget + TimeSpan.FromSeconds(1);
        Assert.Equal(3, unanswered.Count);
        Assert.Equal([turn, turn], unanswered.Zip(unanswered.Skip(1), (earlier, later) => later - earlier));
        Assert.Equal(RoundStatus.Open, stage.Game.Round!.Status);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    });

    /// <summary>The test's own body, off the test framework's synchronization context.</summary>
    private static Task OffContext(Func<Task> test) => Task.Run(test, Ct);
}
