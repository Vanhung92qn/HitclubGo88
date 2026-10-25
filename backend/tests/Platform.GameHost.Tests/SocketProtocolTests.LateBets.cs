using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// A bet learnt after its round (review P5.6 round 3, M3-2), end to end, as the bettor's own socket gets it: the batch's
/// COMMIT had no answer and landed, the round stopped taking bets, the batch's fate was read. Such a bet gets no frame
/// 1000; its zone is answered with the game as it stands — through the ONE door every answer to a zone's own 1005 goes
/// through, with the watcher the zone has: what that zone was told is remembered (its close, a refund's notice), and
/// nothing is told twice or lost (round 4, M4-4; round 2, NC-2, NC-6, NC-7).
/// While a bet waits for its answer its socket's work loop is in that bet's handler: whatever the narrator tells the
/// zone meanwhile waits, untaken, in its watcher.
/// </summary>
public sealed partial class SocketProtocolTests
{
    private const string LoggedOut = """[2,true,0]""";

    /// <summary>The bettor's own 1004 of a 1,000 on Tài, all of it matched, that won at 2-5-6: nothing given back, 1,980 paid.</summary>
    private const string Won1980 = """[5,{"cmd":1004,"G":0,"GX":1980,"gR":0,"gB":1000,"gBB":1000}]""";

    /// <summary>The notice of session 1 refunded (E8-i), as <see cref="JsonNode.ToJsonString"/> writes it.</summary>
    private static readonly string Refunded1 =
        Frame(5, new JsonObject { ["cmd"] = 1, ["mgs"] = "Phiên #1 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại." }).ToJsonString();

    [Fact]
    public async Task A_bettor_whose_bet_is_learnt_once_its_round_has_closed_gets_its_own_1004_then_the_game_as_it_stands_and_neither_again()
    {
        // The lead's decision of round 2 (NC-2): a bettor pushed the snapshot of a round closed and not settled gets its own
        // 1004 first — the client takes what it won from a 1004 alone, and says "+N" when the 1005 reveals the dice. The
        // late bettor is that bettor: the close's own frames waited in its zone, untaken, behind its bet. Answered through
        // a NEW watcher in the old one's place, as a client's own 1005 is, it got the snapshot alone: its 1004 was dropped
        // with the watcher that held it, and the round's result came to it without its winnings.
        await using var table = new LateBets();
        using var bettor = await table.WatchingAsync();
        await table.BetAsync(bettor, sid: 1);
        table.FateHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 1_000, 0, 1_980, 20));
        table.Scripted.Show(LateBets.Closed(table.Round(1), matched: 1_000));
        table.Over(10);
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Closed });
        // The narrator has told the close: the bettor's [1004, 1003] wait in its zone.
        await WaitUntilAsync(() => table.Narrated("close") == 1);
        table.FateHold.SetResult();

        var frames = await ReceiveToLogOutAsync(bettor);

        Assert.Equal(2, frames.Count);
        Assert.Equal(Won1980, frames[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":1,"gS":3,""", frames[1], StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":1000}""", frames[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bet_learnt_while_this_host_still_shows_its_round_open_is_answered_with_its_stake_read_by_key_and_told_its_close_once()
    {
        // The database closed the round; this host's view has not read it yet (it reads every 250 ms, and this read hangs).
        // The writer's pause runs out and the batch's fate is read: taken. Nothing this host remembers of the round holds
        // the bet — it was never told (a bet learnt after its round is not) — so the answer shows it only because it is
        // read by key. Then the host sees the close: the bettor's own 1004 and the dice, once.
        await using var table = new LateBets();
        using var bettor = await table.WatchingAsync();
        await table.BetAsync(bettor, sid: 1);
        table.Scripted.LatestHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 1_000, 0, 1_980, 20));
        table.Scripted.Show(LateBets.Closed(table.Round(1), matched: 1_000));
        table.Over(10);

        // The writer's first pause runs out (half a second). The view's read of that instant waits; the fate does not.
        var answering = ReceiveAsync(bettor);
        await table.ClockMovesUntilAsync(() => answering.IsCompleted);
        var answer = (await answering).ToJsonString();

        Assert.StartsWith("""[5,{"cmd":1005,"sid":1,"gS":2,""", answer, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":1000}""", answer, StringComparison.Ordinal);

        table.Scripted.LatestHold.SetResult();
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Closed });
        Assert.Equal([Won1980], await ReceiveThroughAsync(bettor, Won1980));
        Assert.StartsWith("""[5,{"cmd":1003,""", (await ReceiveAsync(bettor)).ToJsonString(), StringComparison.Ordinal);
        await WaitUntilAsync(() => table.Narrated("close") == 1);
        Assert.Empty(await ReceiveToLogOutAsync(bettor));
        Assert.DoesNotContain(table.Host.Logs.Errors(), line => line.Contains("snapshot failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_bet_learnt_once_the_next_round_has_opened_is_answered_with_that_round_and_no_bet_is_said_placed_in_it()
    {
        // M3-2's own promise, kept through the merge: no "Đặt cược thành công!" (frame 1000 names no session — the client
        // paints it on the round it shows) for a bet of the round before. The answer is the next round as it stands, in
        // which this player has no bet — once this host has told that round: the answer shows what the narrator told.
        await using var table = new LateBets();
        using var bettor = await table.WatchingAsync();
        using var other = await table.WatchingAsync(signature: "sg_other");
        await table.BetAsync(bettor, sid: 1);
        table.FateHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        table.HoldNarratorAfter("retell", TimeSpan.FromMilliseconds(300));

        // Round 1 is played out and round 2 opens between two reads of this host.
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 1_000, 0, 1_980, 20));
        table.Scripted.Put(LateBets.Settled(table.Round(1), matched: 1_000));
        table.Scripted.Show(table.Round(2));
        table.Over(10);
        await table.SeenAsync(round => round is { Sid: 2 });
        // Told: the other player's zone gets the retell's snapshot of round 2. Not its count: the narrator counts a retell
        // BEFORE it tells it (TaiXiuNarrator.CatchUpAsync), and is held there a while — a count is no sign that the answer
        // would see round 2 (CI on the VPS, 2026-10-11: it saw round 1, open).
        await ReceiveThroughAsync(other, """[5,{"cmd":1005,"sid":2,""");
        table.FateHold.SetResult();

        var frames = await ReceiveToLogOutAsync(bettor);

        var answer = Assert.Single(frames);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":2,"gS":2,""", answer, StringComparison.Ordinal);
        Assert.DoesNotContain(""","b":""", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refunds_notice_waiting_in_the_bettors_zone_goes_out_once_with_the_answer_to_its_late_bet_of_the_next_round_and_is_owed_no_longer()
    {
        // Round 4, M4-4, the lead's scenario: round 1 is refunded; its notice waits, kept, in the zone of a bettor whose
        // work loop is in the handler of its bet of round 2; that bet is learnt late. The answer replaced the watcher
        // that held the notice — on a host that owed the notice no longer once it was handed to a zone, it was lost.
        await using var table = new LateBets();
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 5_000, null, null, null));
        using var bettor = await table.WatchingAsync();

        // Round 1 is refunded and round 2 opens between two reads of this host. Its view shows round 2 at once; its
        // narrator is still reading who had bet in round 1 when the player bets in round 2.
        table.Scripted.PositionsHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        table.Scripted.Put(table.Voided(table.Round(1)));
        table.Scripted.Show(table.Round(2));
        await table.SeenAsync(round => round is { Sid: 2 });
        await table.BetAsync(bettor, sid: 2);
        table.Scripted.PositionsHold.SetResult();
        await WaitUntilAsync(() => table.Narrated("void") == 1 && table.Narrated("new-round") == 1);

        // Round 2 closes with the bet in it.
        table.Scripted.Positions(20, new PositionRecord(42, Side.Tai, 1_000, 0, 1_980, 20));
        table.Scripted.Show(LateBets.Closed(table.Round(2), matched: 1_000));
        table.Over(20);
        await table.SeenAsync(round => round is { Sid: 2, Status: RoundStatus.Closed });
        await WaitUntilAsync(() => table.Narrated("close") == 1);

        var frames = await ReceiveToLogOutAsync(bettor);

        Assert.Single(frames, frame => frame == Refunded1);
        var snapshot = frames.FindIndex(frame => frame.StartsWith("""[5,{"cmd":1005,"sid":2,""", StringComparison.Ordinal));
        Assert.True(snapshot >= 0 && snapshot < frames.IndexOf(Refunded1), "The notice did not follow the game as it stands: " + string.Join(' ', frames));
        // The answer was handed to the player's socket: the notice is owed no longer — another tab of the player gets its
        // snapshot without it.
        using var tab = await table.ConnectedAsync();
        await SendAsync(tab, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        Assert.DoesNotContain(Refunded1, await ReceiveToLogOutAsync(tab));
    }

    [Fact]
    public async Task A_zone_that_took_a_refunds_notice_as_it_happened_is_not_told_it_again_by_the_answer_to_a_bet_learnt_late()
    {
        // The other way to get it wrong: the notice is owed to the PLAYER until an answer to a 1005 of its own went out
        // (NC-6) — and the answer to a late bet, given through a new watcher, was such an answer by a zone that "had not
        // been told": a client that never left saw "Phiên #1 đã bị huỷ…" a second time, a round later.
        await using var table = new LateBets();
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 5_000, null, null, null));
        using var bettor = await table.WatchingAsync();

        table.Scripted.Show(table.Voided(table.Round(1)));
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Voided });
        Assert.Equal([Refunded1], await ReceiveThroughAsync(bettor, Refunded1));
        table.Scripted.Show(table.Round(2));
        await table.SeenAsync(round => round is { Sid: 2 });
        await WaitUntilAsync(() => table.Narrated("new-round") == 1);

        await table.BetAsync(bettor, sid: 2);
        table.Scripted.Positions(20, new PositionRecord(42, Side.Tai, 1_000, 0, 1_980, 20));
        table.Scripted.Show(LateBets.Closed(table.Round(2), matched: 1_000));
        table.Over(20);
        await table.SeenAsync(round => round is { Sid: 2, Status: RoundStatus.Closed });
        await WaitUntilAsync(() => table.Narrated("close") == 1);

        var frames = await ReceiveToLogOutAsync(bettor);

        Assert.Contains(frames, frame => frame.StartsWith("""[5,{"cmd":1005,"sid":2,""", StringComparison.Ordinal));
        Assert.DoesNotContain(Refunded1, frames);
        // And the player is owed it no longer: its socket took the answer to a request of its own.
        using var tab = await table.ConnectedAsync();
        await SendAsync(tab, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        Assert.DoesNotContain(Refunded1, await ReceiveToLogOutAsync(tab));
    }

    /// <summary>
    /// M4-4 as the review found it: the late bet's OWN round is refunded. Whichever comes first — the narrator telling
    /// the refund, or the bet's answer — the bettor is told once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bettor_whose_bet_is_learnt_once_its_round_was_refunded_is_told_of_the_refund_once(bool toldBeforeTheAnswer)
    {
        await using var table = new LateBets();
        using var bettor = await table.WatchingAsync();
        await table.BetAsync(bettor, sid: 1);
        if (toldBeforeTheAnswer)
        {
            table.FateHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        else
        {
            // The narrator's read of the round's bettors waits: it tells the refund after the bet is answered.
            table.Scripted.PositionsHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 1_000, null, null, null));
        table.Scripted.Show(table.Voided(table.Round(1)));
        table.Over(10);
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Voided });

        var frames = new List<string>();
        if (toldBeforeTheAnswer)
        {
            // The notice waits, kept, in the zone; then the answer: the round as it stands — refunded — and the notice.
            await WaitUntilAsync(() => table.Narrated("void") == 1);
            table.FateHold!.SetResult();
        }
        else
        {
            // The answer first: the round as this host still shows it, with the stake; then the refund is told.
            frames.AddRange(await ReceiveThroughAsync(bettor, """[5,{"cmd":1005,"sid":1,"""));
            table.Scripted.PositionsHold!.SetResult();
            await WaitUntilAsync(() => table.Narrated("void") == 1);
        }

        frames.AddRange(await ReceiveToLogOutAsync(bettor));

        Assert.Single(frames, frame => frame == Refunded1);
        Assert.Single(frames, frame => frame.StartsWith("""[5,{"cmd":1005,"sid":1,""", StringComparison.Ordinal));
        Assert.StartsWith("""[5,{"cmd":1005,"sid":1,""", frames[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// N2R-2 (review of the narrator's second batch). A bettor's socket sends a 1005; while its read by key waits, the
    /// round is refunded and the narrator hands the zone's NEW watcher the notice, live — it waits there for the zone's
    /// turn. The answer went out without it, and the debt ended all the same: "every notice this zone was handed". The
    /// client's second 1005 — the stock client sends two close together — then replaced that watcher before its turn:
    /// the notice gone, the debt gone, for good. The bet off the table, the balance back, and not a word.
    /// </summary>
    [Fact]
    public async Task A_refund_told_while_a_1005_is_being_read_is_told_once_though_a_second_1005_replaces_the_watcher_that_holds_it()
    {
        await using var table = new LateBets();
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 5_000, null, null, null));
        // The narrator has begun: another tab of the player has its snapshot.
        using var tab = await table.WatchingAsync();
        using var socket = await table.ConnectedAsync();

        // The first 1005's read by key waits; the second is queued behind it.
        table.Scripted.PositionHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = table.Scripted.PositionReads;
        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        await WaitUntilAsync(() => table.Scripted.PositionReads > reads);
        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));

        // The round is refunded, and told: the zone's watcher is handed the notice, and its turn queued — behind the second 1005.
        table.Scripted.Show(table.Voided(table.Round(1)));
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Voided });
        await WaitUntilAsync(() => table.Narrated("void") == 1);
        table.Scripted.PositionHold.SetResult();

        var frames = await ReceiveToLogOutAsync(socket);

        Assert.Single(frames, frame => frame == Refunded1);
        Assert.Equal(2, frames.Count(frame => frame.StartsWith("""[5,{"cmd":1005,"sid":1,""", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The third door, through a real socket: a 1005 whose read by key fails is answered a second later by a turn of the
    /// zone, which the socket queues itself — and tells its watch so. The notice that went with that turn is owed to the
    /// player no longer: another tab's 1005 gets its snapshot without it.
    /// </summary>
    [Fact]
    public async Task A_1005_answered_by_a_turn_of_its_zone_ends_the_debt_of_the_notice_that_turn_carried_once_the_socket_queued_it()
    {
        await using var table = new LateBets();
        table.Scripted.Positions(10, new PositionRecord(42, Side.Tai, 5_000, null, null, null));
        using var probe = await table.WatchingAsync(signature: "sg_other");
        // Round 1 is refunded and round 2 opens; nobody of the player's was there to be told.
        table.Scripted.Show(table.Voided(table.Round(1)));
        await table.SeenAsync(round => round is { Sid: 1, Status: RoundStatus.Voided });
        await WaitUntilAsync(() => table.Narrated("void") == 1);
        table.Scripted.Show(table.Round(2));
        await table.SeenAsync(round => round is { Sid: 2 });
        await WaitUntilAsync(() => table.Narrated("new-round") == 1);

        // The player comes back: its 1005's read by key finds the database away; a second later the retry answers.
        using var socket = await table.ConnectedAsync();
        table.Scripted.PositionFault = new TimeoutException("The database did not answer.");
        var reads = table.Scripted.PositionReads;
        await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        await WaitUntilAsync(() => table.Scripted.PositionReads > reads);
        table.Scripted.PositionFault = null;
        var answer = ReceiveThroughAsync(socket, Refunded1);
        await table.ClockMovesUntilAsync(() => answer.IsCompleted);

        var frames = await answer;
        Assert.Equal(2, frames.Count);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":2,""", frames[0], StringComparison.Ordinal);

        using var tab = await table.ConnectedAsync();
        await SendAsync(tab, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
        Assert.StartsWith("""[5,{"cmd":1005,"sid":2,""", Assert.Single(await ReceiveToLogOutAsync(tab)), StringComparison.Ordinal);
    }

    /// <summary>Every frame the socket gets until <paramref name="last"/> — a frame that starts with it — which comes last.</summary>
    private static async Task<List<string>> ReceiveThroughAsync(WebSocket socket, string last)
    {
        var frames = new List<string>();
        while (true)
        {
            var frame = (await ReceiveAsync(socket)).ToJsonString();
            frames.Add(frame);
            if (frame.StartsWith(last, StringComparison.Ordinal))
            {
                return frames;
            }
        }
    }

    /// <summary>
    /// Every frame the socket gets before the answer to a LogOut of its minigame zone sent now. The work loop serves one
    /// item at a time, in order: whatever was queued for the zone before this — an answer, a turn of what the narrator
    /// told — comes before it, and nothing comes after.
    /// </summary>
    private static async Task<List<string>> ReceiveToLogOutAsync(WebSocket socket)
    {
        await SendAsync(socket, Frame(2, "MiniGame"));
        var frames = await ReceiveThroughAsync(socket, LoggedOut);
        frames.RemoveAt(frames.Count - 1);
        return frames;
    }

    /// <summary>
    /// A game host whose Tài Xỉu rounds are scripted, and where every batch's COMMIT gets no answer — and landed: once
    /// the test says a round is over (<see cref="Over"/>), the fate read of a batch of it finds every bet taken.
    /// Player 42 ("sg_fake") bets 1,000 on Tài.
    /// </summary>
    private sealed class LateBets : IAsyncDisposable
    {
        private static readonly RoundParameters Classic = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

        /// <summary>From one opening to the next: the betting time, and the fifteen seconds of paying.</summary>
        private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(65);

        private readonly ConcurrentDictionary<long, bool> _over = new();
        private readonly DateTimeOffset _opened = DateTimeOffset.UtcNow;
        private readonly MeterRecorder _recorder;
        private readonly TaiXiuRoundView _view;
        private int _posts;

        public LateBets()
        {
            Scripted.Show(Round(1));
            var rounds = new HookedRounds(Scripted)
            {
                Before = async (call, cancellationToken) =>
                {
                    if (call == StoreCall.PostBetBatch)
                    {
                        Interlocked.Increment(ref _posts);
                        throw new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:bet:lost"), new TimeoutException("no answer to COMMIT"));
                    }

                    if (call == StoreCall.ReadBetBatchFate && FateHold is { } hold)
                    {
                        await hold.Task.WaitAsync(cancellationToken);
                    }
                },
                Fate = batch => !_over.ContainsKey(batch.RoundId)
                    ? null
                    : new BetBatchOutcome(
                        batch.Bets.ToDictionary(bet => bet.RequestId, bet => new BetReceipt(bet.Amount, bet.Amount, 1)),
                        new Dictionary<Guid, BetRefusal?>()),
            };
            Host = new FakeHost(rounds: rounds);
            _recorder = new MeterRecorder(Host.Services.GetRequiredService<TaiXiuMetrics>().Meter);
            _view = Host.Services.GetRequiredService<TaiXiuRoundView>();
        }

        public FakeHost Host { get; }

        public ScriptedRounds Scripted { get; } = new();

        /// <summary>While set and not completed, a batch's fate read waits for it: the bet stays unanswered.</summary>
        public TaskCompletionSource? FateHold { get; set; }

        /// <summary>
        /// Session <paramref name="sid"/> (id ten times that), open. Its times lie ahead of the database's clock — real
        /// time, here — so each of its steps is seen in time, and told as frames.
        /// </summary>
        public RoundRecord Round(long sid)
        {
            var opensAt = _opened + ((sid - 1) * RoundLength);
            return new RoundRecord(sid * 10, sid, RoundStatus.Open, Classic, opensAt, opensAt + Classic.Betting, null, null, null, null, null);
        }

        public static RoundRecord Closed(RoundRecord round, long matched) =>
            round with { Status = RoundStatus.Closed, ClosedAt = round.ClosesAt, Dice = new Dice(2, 5, 6), Matched = matched };

        public static RoundRecord Settled(RoundRecord round, long matched) =>
            Closed(round, matched) with { Status = RoundStatus.Settled, SettledAt = round.ClosesAt + TimeSpan.FromSeconds(6.5) };

        public RoundRecord Voided(RoundRecord round) => round with { Status = RoundStatus.Voided, VoidedAt = Host.Clock.GetUtcNow() };

        /// <summary>Round <paramref name="roundId"/> takes no more bets: the fate of a batch of it is sealed, every bet taken.</summary>
        public void Over(long roundId) => _over[roundId] = true;

        /// <summary>
        /// How many changes of <paramref name="kind"/> the narrator has told — counted once every zone was offered them, but a
        /// retell: that is counted BEFORE it is told (TaiXiuNarrator.CatchUpAsync, the retell of a close or of an opening seen
        /// late). Wait for a retell by what a zone is told.
        /// </summary>
        public double Narrated(string kind) => _recorder.Sum("taixiu.narrations", kind);

        /// <summary>
        /// The narrator's loop is held <paramref name="pause"/> right after it counts a narration of <paramref name="kind"/>
        /// — before it tells it, for a retell: a test that waited on the count alone sees what was told before.
        /// </summary>
        public void HoldNarratorAfter(string kind, TimeSpan pause) =>
            _recorder.Measured = (instrument, tag) =>
            {
                if (instrument == "taixiu.narrations" && tag == kind)
                {
                    Thread.Sleep(pause);
                }
            };

        /// <summary>A socket of the player — or of another ("sg_other": player 44) — logged in to the minigame zone.</summary>
        public async Task<WebSocket> ConnectedAsync(string signature = "sg_fake")
        {
            var socket = await Host.ConnectAsync("/ws/minigame");
            await SendAsync(socket, LogIn("MiniGame", signature));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
            return socket;
        }

        /// <summary>
        /// A socket of the player that watches the game, as a client does from its LogIn on: it has its snapshot. The
        /// narrator begins at the view's next read — the clock moves until then — and the snapshot comes with that.
        /// </summary>
        public async Task<WebSocket> WatchingAsync(string signature = "sg_fake")
        {
            var socket = await ConnectedAsync(signature);
            await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1005 }));
            var snapshot = ReceiveAsync(socket);
            await ClockMovesUntilAsync(() => snapshot.IsCompleted);
            Assert.StartsWith("""[5,{"cmd":1005,"sid":1,"gS":2,""", (await snapshot).ToJsonString(), StringComparison.Ordinal);
            return socket;
        }

        /// <summary>The player bets in session <paramref name="sid"/>; returns once the bet's batch was sent — and got no answer.</summary>
        public async Task BetAsync(WebSocket socket, long sid)
        {
            await WaitUntilAsync(() => _view.Current is { } shown && shown.Sid == sid);
            var posts = Volatile.Read(ref _posts);
            await SendAsync(socket, Frame(6, "MiniGame", "taixiuPlugin", new JsonObject { ["cmd"] = 1000, ["b"] = 1_000, ["aid"] = 1, ["sid"] = sid, ["eid"] = 1 }));
            await WaitUntilAsync(() => Volatile.Read(ref _posts) > posts);
        }

        /// <summary>The host's clock moves until its view shows what <paramref name="shown"/> says.</summary>
        public Task SeenAsync(Func<RoundRecord?, bool> shown) => ClockMovesUntilAsync(() => shown(_view.Current));

        /// <summary>
        /// The host's clock moves, a read of its view at a time, until <paramref name="there"/>: a step that comes
        /// before a loop sleeps on the clock wakes nothing, so one step is not always enough. The wait between two
        /// steps is real time with no meaning — it gives the host's threads the processor.
        /// </summary>
        public async Task ClockMovesUntilAsync(Func<bool> there)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (!there())
            {
                Host.Clock.Advance(TaiXiuRoundView.PollInterval);
                await Task.Delay(10, timeout.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            // Nothing is left waiting on the test: the host stops its services, and each ends its reads.
            FateHold?.TrySetResult();
            Scripted.PositionsHold?.TrySetResult();
            Scripted.LatestHold?.TrySetResult();
            _recorder.Dispose();
            await Host.DisposeAsync();
        }
    }
}
