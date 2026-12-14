using System.Net.WebSockets;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// The narrator on the MD5 wire (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3-§6; step M3a): the same narrator, the same rounds, told as the
/// MD5 window reads them — the md5 with the opening, one 2006 per zone with what its player gets back, a refunded round's end to every zone
/// and its words to its bettors — and nothing of a round's result before it has closed.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>Round <paramref name="sid"/>'s key: one of its own, so that a frame that carries it can only have it from that round.</summary>
    private static string KeyOf(long sid) => $"{sid:D6}aZ09aZ09aZ09aZ09aZ09aZ09aZ";

    [Fact]
    public async Task A_md5_round_opens_with_its_md5_alone_and_its_snapshot_while_betting_shows_the_md5_and_no_result()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(40);
        rounds.Show(open);
        commitments.Commit(open, new Dice(6, 5, 4));
        rounds.Positions(400, Position(7, Side.Xiu, 20_000));
        rounds.Totals(400, new SideTotals(30_000, 1, 20_000, 1));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);

        var bettor = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        Assert.Equal(
            """[5,{"cmd":2000,"sid":40,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[],"bs":"""
            + """[{"eid":1,"v":30000,"bc":1,"b":0},{"eid":2,"v":20000,"bc":1,"b":20000}],"cH":[],"tJpV":0,"md5":"""
            + $"\"{commitments.Md5Of(open)}\"}}]",
            bettor.Snapshot);

        // The totals while betting are MD5's 2007.
        rounds.Totals(400, new SideTotals(30_000, 1, 45_000, 2));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":2007,"bs":[{"eid":1,"v":30000,"bc":1},{"eid":2,"v":45000,"bc":2}]}]"""], await bettor.TurnAsync());

        // Closed, settled, and the next round opens as the narrator reads it: 2005 and nothing else (the lead's Q6) — no 1002, no 1008.
        rounds.Positions(400, Position(7, Side.Xiu, 20_000, refund: 0, payout: 0, rake: 0));
        rounds.Show(Closed(open, new Dice(6, 5, 4), 0));
        Assert.StartsWith("""[5,{"cmd":2006,""", Assert.Single(await bettor.TurnAsync()), StringComparison.Ordinal);
        rounds.Show(Settled(open, new Dice(6, 5, 4), 0));
        clock.Advance(TimeSpan.FromSeconds(55));
        var next = OpenRound(41, clock.GetUtcNow());
        commitments.Commit(next, new Dice(1, 2, 3));
        rounds.Show(next);

        Assert.Equal([$$"""[5,{"cmd":2005,"sid":41,"md5":"{{commitments.Md5Of(next)}}"}]"""], await bettor.TurnAsync());
        Assert.Equal("taixiuKCBPlugin", harness.Narrator.Plugin);
    }

    [Fact]
    public async Task An_md5_close_tells_each_zone_one_2006_with_what_its_player_gets_back_and_a_snapshot_after_it_shows_the_result_whole()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(42);
        rounds.Show(open);
        commitments.Commit(open, new Dice(6, 5, 4));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var winner = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        var loser = await harness.SubscribeAsync(8);
        var onlooker = await harness.SubscribeAsync(9);

        // No balancing: each bet stands whole; the winner gets ⌊1.98 × 30,000⌋ back, its stake included.
        rounds.Positions(420, Position(7, Side.Tai, 30_000, refund: 0, payout: 59_400, rake: 0), Position(8, Side.Xiu, 20_000, 0, 0, 0));
        rounds.Show(Closed(open, new Dice(6, 5, 4), 0));

        var rs = Md5Commitment.ResultString(42, new Dice(6, 5, 4), KeyOf(42));
        string Revealed(long returned) =>
            $$"""[5,{"cmd":2006,"d1":6,"d2":5,"d3":4,"rs":"{{rs}}","wm":{{returned}},"tJpV":0,"iJp":false,"jpV":0,"tUB":1,"tUS":1}]""";
        Assert.Equal([Revealed(59_400)], await winner.TurnAsync());
        Assert.Equal([Revealed(0)], await loser.TurnAsync());
        Assert.Equal([Revealed(0)], await onlooker.TurnAsync());
        // Nothing steered the close: the rs hashes to the md5 published before the bets.
        Assert.Equal(commitments.Md5Of(open), Md5Commitment.Md5Of(rs));

        // A tab opened in the result phase: the dice at the root, the rs, wm, each side what was staked on it — and ONE frame: no
        // settlement before the snapshot, which carries what the player gets back itself.
        clock.Advance(TimeSpan.FromSeconds(42));
        var (_, answer) = await harness.AnsweredAsync(7, WebSocketMessageType.Text);
        Assert.Equal(
            """[5,{"cmd":2000,"sid":42,"gS":3,"rmT":13000,"tFB":50000,"tFP":15000,"htr":[{"sid":42,"d1":6,"d2":5,"d3":4}],"bs":"""
            + """[{"eid":1,"v":30000,"bc":1,"b":30000},{"eid":2,"v":20000,"bc":1,"b":0}],"cH":[],"tJpV":0,"d1":6,"d2":5,"d3":4,"rs":"""
            + $"\"{rs}\",\"wm\":59400}}]",
            Assert.Single(answer));
    }

    /// <summary>
    /// The lead's M3b (2026-12-14): an MD5 close refunds nothing, and its 2006 carries no refund. A close whose positions read one is told
    /// to NOBODY rather than told without it — the step fails, and is tried again at the next read: once the positions read none, each
    /// zone is told its 2006 once.
    /// </summary>
    [Fact]
    public async Task An_md5_close_whose_positions_read_a_refund_is_told_to_nobody_until_they_read_none()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(54);
        rounds.Show(open);
        commitments.Commit(open, new Dice(6, 5, 4));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var bettor = await harness.SubscribeAsync(7);
        var onlooker = await harness.SubscribeAsync(9);

        rounds.Positions(540, Position(7, Side.Tai, 30_000, refund: 1, payout: 59_400, rake: 0));
        rounds.Show(Closed(open, new Dice(6, 5, 4), 0));
        Assert.True(await bettor.QuietAsync(), "A close whose positions read a refund was told to its bettor.");
        Assert.True(await onlooker.QuietAsync(), "A close whose positions read a refund was told to a zone without a bet.");

        rounds.Positions(540, Position(7, Side.Tai, 30_000, refund: 0, payout: 59_400, rake: 0));
        var rs = Md5Commitment.ResultString(54, new Dice(6, 5, 4), KeyOf(54));
        string Revealed(long returned) =>
            $$"""[5,{"cmd":2006,"d1":6,"d2":5,"d3":4,"rs":"{{rs}}","wm":{{returned}},"tJpV":0,"iJp":false,"jpV":0,"tUB":1,"tUS":0}]""";
        Assert.Equal([Revealed(59_400)], await bettor.TurnAsync());
        Assert.Equal([Revealed(0)], await onlooker.TurnAsync());
        Assert.True(await bettor.NothingToldAsync(), "A close told once was told again.");
    }

    /// <summary>
    /// A close seen too late for its frames is retold: the bettor's zone is pushed a snapshot of the closed round — ONE frame, which carries
    /// what the player gets back (wm). Never a settlement before it, as a classic bettor's 1004 goes first: MD5 has none to send.
    /// </summary>
    [Fact]
    public async Task A_bettor_told_a_late_close_by_a_snapshot_gets_that_snapshot_alone_with_what_it_gets_back()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(53);
        rounds.Show(open);
        commitments.Commit(open, new Dice(6, 5, 4));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var bettor = await harness.SubscribeAsync(7);

        rounds.Positions(530, Position(7, Side.Tai, 30_000, refund: 0, payout: 59_400, rake: 0));
        clock.Advance(TimeSpan.FromSeconds(10) + TaiXiuNarrator.RetoldAfter + TimeSpan.FromMilliseconds(100));
        rounds.Show(Closed(open, new Dice(6, 5, 4), 0));

        var snapshot = Assert.Single(await bettor.TurnAsync());
        Assert.StartsWith("""[5,{"cmd":2000,"sid":53,"gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.EndsWith(
            $$""","d1":6,"d2":5,"d3":4,"rs":"{{Md5Commitment.ResultString(53, new Dice(6, 5, 4), KeyOf(53))}}","wm":59400}]""",
            snapshot,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The lead's condition 3 (2026-12-14): a snapshot of a closed round shows its dice — on every path that tells a closed round, the
    /// narrator's first read among them: a round read closed with no close seen gets its result string read then.
    /// </summary>
    [Fact]
    public async Task A_round_first_read_closed_is_shown_with_its_dice_and_rs()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(43);
        commitments.Commit(open, new Dice(2, 2, 3));
        rounds.Show(Closed(open, new Dice(2, 2, 3), 0));
        await using var harness = await Md5HarnessAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(52)), commitments);

        var zone = await harness.SubscribeAsync(9);

        Assert.StartsWith("""[5,{"cmd":2000,"sid":43,"gS":3,""", zone.Snapshot, StringComparison.Ordinal);
        Assert.EndsWith(
            $$""","d1":2,"d2":2,"d3":3,"rs":"{{Md5Commitment.ResultString(43, new Dice(2, 2, 3), KeyOf(43))}}","wm":0}]""", zone.Snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// The owner, 2026-12-14, verbatim: "Set kết quả ván hiện tại chấp nhận khi chỉnh md5 không khớp . và auto cũng thế chấp nhận đánh
    /// đổi". A close an admin lever steered shows the dice that pay, and the rs OF THOSE DICE: it no longer hashes to the md5 published
    /// before the bets — the steer shows, as accepted; nothing hides it.
    /// </summary>
    [Fact]
    public async Task A_steered_close_reveals_the_dice_it_shows_and_an_rs_that_no_longer_hashes_to_the_md5_published()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(44);
        rounds.Show(open);
        var drawn = new Dice(1, 1, 2);
        commitments.Commit(open, drawn);
        await using var harness = await Md5HarnessAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), commitments);
        var zone = await harness.SubscribeAsync(9);
        Assert.Contains($"\"md5\":\"{commitments.Md5Of(open)}\"", zone.Snapshot, StringComparison.Ordinal);

        var shown = new Dice(6, 6, 5);
        rounds.Show(Closed(open, shown, 0));

        var rs = Md5Commitment.ResultString(44, shown, KeyOf(44));
        Assert.Equal(
            [$$"""[5,{"cmd":2006,"d1":6,"d2":6,"d3":5,"rs":"{{rs}}","wm":0,"tJpV":0,"iJp":false,"jpV":0,"tUB":0,"tUS":0}]"""],
            await zone.TurnAsync());
        Assert.NotEqual(commitments.Md5Of(open), Md5Commitment.Md5Of(rs));
        Assert.Equal(commitments.Md5Of(open), Md5Commitment.Md5Of(Md5Commitment.ResultString(44, drawn, KeyOf(44))));
    }

    /// <summary>
    /// Contract §6 on the narrator's side: what a round reveals is asked only once the round has closed — on every path that reads a round:
    /// the first read, an opening, an opening told late, a catch-up, a close. The store refuses such a read itself (TaiXiuMd5RoundStoreTests);
    /// here it answers anything, and no frame told while a round takes bets carries its key or an rs.
    /// </summary>
    [Fact]
    public async Task The_narrator_never_asks_what_a_round_reveals_before_it_has_closed_and_tells_nothing_of_it_before()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds) { Leaky = true };
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        // Each frame with the round that was taking bets when it was told.
        var told = new List<(long Sid, string Frame)>();

        // The first read: round 45 open.
        var round45 = OpenRound(45);
        commitments.Commit(round45, new Dice(3, 4, 5));
        rounds.Show(round45);
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var zone = await harness.SubscribeAsync(9);
        told.Add((45, zone.Snapshot));
        rounds.Show(Closed(round45, new Dice(3, 4, 5), 0));
        Assert.Contains(KeyOf(45), Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        rounds.Show(Settled(round45, new Dice(3, 4, 5), 0));

        // An opening told as it happens.
        clock.Advance(TimeSpan.FromSeconds(55));
        var round46 = OpenRound(46, clock.GetUtcNow());
        commitments.Commit(round46, new Dice(6, 1, 1));
        rounds.Show(round46);
        told.AddRange((await zone.UntilAsync("""[5,{"cmd":2005,"sid":46""")).Select(frame => (46L, frame)));
        rounds.Show(Closed(round46, new Dice(6, 1, 1), 0));
        await zone.UntilAsync("""[5,{"cmd":2006,""");
        rounds.Show(Settled(round46, new Dice(6, 1, 1), 0));

        // An opening told late: a snapshot in its place.
        clock.Advance(TimeSpan.FromSeconds(65));
        var round47 = OpenRound(47, clock.GetUtcNow() - TimeSpan.FromSeconds(2));
        commitments.Commit(round47, new Dice(2, 3, 4));
        rounds.Show(round47);
        told.AddRange((await zone.UntilAsync("""[5,{"cmd":2000,"sid":47""")).Select(frame => (47L, frame)));

        // A catch-up: round 47 ended unseen, and the newest is open.
        rounds.Put(Settled(round47, new Dice(2, 3, 4), 0));
        var round48 = OpenRound(48, clock.GetUtcNow());
        commitments.Commit(round48, new Dice(5, 5, 6));
        rounds.Show(round48);
        told.AddRange((await zone.UntilAsync("""[5,{"cmd":2000,"sid":48""")).Select(frame => (48L, frame)));

        Assert.Equal([45L, 46L, 47L, 48L], told.Select(frame => frame.Sid).Distinct());
        foreach (var (sid, frame) in told)
        {
            Assert.DoesNotContain(KeyOf(sid), frame, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rs\"", frame, StringComparison.Ordinal);
        }

        // Asked three times — each close told — and never of a round that had not closed.
        rounds.Show(Closed(round48, new Dice(5, 5, 6), 0));
        Assert.Contains(KeyOf(48), Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        Assert.Equal([RoundStatus.Closed, RoundStatus.Closed, RoundStatus.Closed], commitments.RevealsAsked);
    }

    [Fact]
    public async Task A_refunded_md5_round_ends_for_every_zone_and_its_bettors_get_its_words_as_the_md5_error_frame()
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(49);
        rounds.Show(open);
        commitments.Commit(open, new Dice(4, 4, 4));
        rounds.Positions(490, Position(7, Side.Tai, 4_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var bettor = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        var onlooker = await harness.SubscribeAsync(9);

        rounds.Show(open with { Status = RoundStatus.Voiding });
        Assert.True(await bettor.QuietAsync(), "A round being refunded was told before its money was back.");
        rounds.Show(Voided(open));

        // The lead's Q2 (2026-12-14): 2006 without dice to every zone, then to its bettors the words as c:2001 — the same popup.
        const string Ended = """[5,{"cmd":2006,"ended":false,"wm":0,"tJpV":0,"iJp":false,"jpV":0}]""";
        Assert.Equal(
            [Ended, """[5,{"cmd":1,"c":2001,"mgs":"Phiên #49 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]"""],
            await bettor.UntilAsync("""[5,{"cmd":1,"""));
        Assert.Equal([Ended], await onlooker.TurnAsync());
        Assert.True(await onlooker.QuietAsync(), "A player who did not bet was told the refund's words.");

        var next = OpenRound(50, clock.GetUtcNow());
        commitments.Commit(next, new Dice(1, 3, 5));
        rounds.Show(next);
        Assert.Equal([$$"""[5,{"cmd":2005,"sid":50,"md5":"{{commitments.Md5Of(next)}}"}]"""], await onlooker.TurnAsync());
    }

    /// <summary>
    /// The lead's condition 2 (2026-12-14): a zone that fell behind and is shown the next round — taking bets — is NEVER told the refunded
    /// round's 2006 after it: every 2006 stops the round its client shows (TXM:784). The 2006 is told as any narration, which the snapshot
    /// drops; the refund's words are kept through it, as a notice is — a popup, which stops nothing.
    /// </summary>
    [Theory]
    [InlineData(7)]
    [InlineData(9)]
    public async Task A_zone_shown_the_next_round_after_falling_behind_is_never_told_the_refunded_rounds_end_after_it(long player)
    {
        var rounds = new ScriptedRounds();
        var commitments = new ScriptedCommitments(rounds);
        var open = OpenRound(51);
        rounds.Show(open);
        commitments.Commit(open, new Dice(4, 4, 4));
        rounds.Positions(510, Position(7, Side.Tai, 4_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await Md5HarnessAsync(rounds, clock, commitments);
        var zone = await harness.SubscribeAsync(player);

        zone.Full = true;
        rounds.Show(Voided(open));
        Assert.True(await zone.QuietAsync());
        zone.Full = false;
        var next = OpenRound(52, clock.GetUtcNow());
        commitments.Commit(next, new Dice(1, 3, 5));
        rounds.Show(next);

        var turn = await zone.TurnAsync();
        Assert.StartsWith("""[5,{"cmd":2000,"sid":52,"gS":2,""", turn[0], StringComparison.Ordinal);
        string[] words = player == 7 ? ["""[5,{"cmd":1,"c":2001,"mgs":"Phiên #51 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]"""] : [];
        Assert.Equal(words, turn[1..]);
        Assert.True(await zone.NothingToldAsync(), "Something was told after the next round's snapshot.");
    }

    [Fact]
    public async Task A_narrator_on_a_wire_that_shows_a_commitment_will_not_start_without_one_to_read()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System, wire: TaiXiuMd5SimmsJsonWire.Instance));
        Assert.Equal("commitments", error.ParamName);
    }

    private static Task<NarratorHarness> Md5HarnessAsync(ScriptedRounds rounds, TimeProvider clock, ScriptedCommitments commitments) =>
        NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuMd5SimmsJsonWire.Instance, commitments: commitments);

    /// <summary>
    /// The rounds' commitments as game.taixiu_md5_round holds them: the dice drawn and the key, and the md5 they make. What a round
    /// reveals is answered as the store answers it — once the round, as <paramref name="rounds"/> holds it by id, has closed — unless
    /// <see cref="Leaky"/>: a store that answered anything, against which the narrator itself must ask nothing early.
    /// </summary>
    private sealed class ScriptedCommitments(ScriptedRounds rounds) : ITaiXiuMd5Commitments
    {
        private readonly Dictionary<long, (long Sid, Dice Drawn)> _drawn = [];
        private readonly List<RoundStatus> _asked = [];

        public bool Leaky { get; init; }

        /// <summary>The status each round had when what it reveals was asked, in order.</summary>
        public IReadOnlyList<RoundStatus> RevealsAsked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public void Commit(RoundRecord round, Dice drawn)
        {
            lock (_drawn)
            {
                _drawn[round.Id] = (round.Sid, drawn);
            }
        }

        public string Md5Of(RoundRecord round)
        {
            lock (_drawn)
            {
                var (sid, drawn) = _drawn[round.Id];
                return Md5Commitment.Md5Of(Md5Commitment.ResultString(sid, drawn, KeyOf(sid)));
            }
        }

        public Task<string?> ReadMd5Async(long roundId, CancellationToken cancellationToken)
        {
            lock (_drawn)
            {
                return Task.FromResult(_drawn.TryGetValue(roundId, out var drawn)
                    ? Md5Commitment.Md5Of(Md5Commitment.ResultString(drawn.Sid, drawn.Drawn, KeyOf(drawn.Sid)))
                    : null);
            }
        }

        public async Task<Md5Reveal?> ReadRevealAsync(long roundId, CancellationToken cancellationToken)
        {
            var round = await rounds.ReadRoundAsync(roundId, cancellationToken) ?? throw new InvalidOperationException($"No round {roundId}.");
            lock (_asked)
            {
                _asked.Add(round.Status);
            }

            (long Sid, Dice Drawn) committed;
            lock (_drawn)
            {
                committed = _drawn[roundId];
            }

            return round.Status is RoundStatus.Closed or RoundStatus.Settled || Leaky
                ? new Md5Reveal(committed.Sid, committed.Drawn, KeyOf(committed.Sid), round.Dice ?? committed.Drawn)
                : null;
        }

        // The narrator reads neither: the bet and the session detail do.

        public Task<Md5Limits?> ReadLimitsAsync(long roundId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The narrator reads no caps.");

        public Task<Md5Session?> ReadSessionAsync(long sid, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The narrator reads no session detail.");
    }
}
