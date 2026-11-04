using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// Coming back to a table of Tiến Lên (docs/THIET-KE-P6.md §5.11, §5.3; checks V13 — the part a table answers — and
/// V39, the server's part, on a clock the test moves). The client has ONE way to get back in step: it drops its socket,
/// logs in again, joins the room again and draws whatever the 202 says. So for every moment a page can come back at —
/// waiting, while the deal's hold is in flight, on its own turn, on another's, after it passed, as the seat that leads
/// a new trick, while the result is shown, while it only watches — the 202 is written out here as the round stands;
/// <c>rmT</c> is what is left of the turn's REAL deadline, to the millisecond; and the quiet after a snapshot holds
/// back what follows it, and gives the seat whose turn begins in it a full bar and the margin after it.
/// </summary>
/// <remarks>
/// Not here: <c>lr</c> in the login's answer, and the join after a host restarted — the gateway's and the host's (steps
/// P6.3a, P6.L). The same 202 after EVERY one of some sixty thousand joins back at random moments, and the page's bar
/// against the machine's move in ten thousand rounds, are in <see cref="TienLenTableRunTests"/>.
/// </remarks>
public sealed class TienLenRejoinTests
{
    private const long Owner = 1001;
    private const long Second = 1002;
    private const long Watcher = 1003;
    private const long Fourth = 1004;
    private const long Stake = 1_000;

    // What a player has before a round, and — at its seat — while the round holds a hundred stakes of it.
    private const long Balance = Stake * 100 * 50;

    private static readonly TimeSpan Quiet = TablePolicy.Default.SnapshotQuiet;

    /// <summary>
    /// A table of four: seats 0, 1 and 3 are dealt in and seat 0 plays first; the player at seat 2 watches. Seat 0 holds
    /// a pair of fives, seat 1 a pair of sevens, seat 3 the three of spades; the other cards make nothing.
    /// </summary>
    private static readonly Deal Three = DealWith(firstSeat: 0, (0, "5s 5c"), (1, "7s 7c"), (3, "3s"));

    // ---- The matrix: one moment a test.

    [Fact]
    public async Task At_a_waiting_table_a_page_that_comes_back_reads_the_plain_snapshot_and_who_is_ready()
    {
        await using var table = await Table.SeatedAsync();
        await table.SayAsync(Second, TableWire.Ready, "{}");

        var back = await table.ComeBackAsync(Fourth);

        // gS 1, nothing of a round — and the "ready" of the seat that is, once: a snapshot clears every mark on a page.
        Reads(
            """
            202 gS=1 rmT=0 b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner
            1002 sit=1 m=5000000 ready
            1003 sit=2 m=5000000
            1004 sit=3 m=5000000
            """,
            back.Watch.Frames[0]);
        Assert.Equal([$$"""[5,{"cmd":5,"uid":"1002"}]"""], back.Watch.Frames.Skip(1).Select(frame => frame.ToJsonString()));
    }

    [Fact]
    public async Task A_join_that_arrives_while_the_deals_hold_is_in_flight_is_answered_after_the_deal_with_the_seats_whole_hand()
    {
        await using var table = await Table.SeatedAsync();
        await table.SayAsync(Second, TableWire.Ready, "{}");
        await table.SayAsync(Fourth, TableWire.Ready, "{}");
        table.Stage.Plan(Three);

        // The owner starts; the database is slow; the page at seat 1 reloads meanwhile.
        var world = table.World;
        var old = table.Socket(Second);
        world.Store.Gate = new TaskCompletionSource();
        world.Post(table.Socket(Owner), TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        var pending = world.PostRejoin(old);
        Assert.Empty(pending.Watch.Frames);

        world.Store.Gate.SetResult();
        await turn;
        var back = await world.JoinedAsync(pending) ?? throw new Xunit.Sdk.XunitException("The join was not answered once the deal was done.");

        // The deal was told to the socket that held the seat then; the new one reads no 250 — the 202 carries its
        // thirteen cards, the first turn's bar (20 s at the most, whatever the first clock is) and nobody's pass.
        Assert.Single(old.Watch.Of(TienLenWire.Deal));
        Assert.True(old.Watch.Cancelled);
        Reads(
            $$"""
            202 gS=3 re=1 rmT=20000 ldc=[] b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=3 rmC=13
            1002 sit=1 m=5000000 pS=1 rmC=13 cs={{Wire(Three.Hands[1].Hand)}}
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=1 rmC=13
            """,
            Assert.Single(back.Watch.Frames));
    }

    [Fact]
    public async Task On_its_own_turn_on_anothers_after_its_pass_and_as_the_seat_that_leads_a_new_trick_a_page_reads_the_round_as_it_stands()
    {
        await using var table = await Table.DealtAsync(Three);
        var fives = Wire("5s 5c");
        var sevens = Wire("7s 7c");

        // The first turn, five seconds in: the seat that leads comes back. Nothing is on the table; of the first clock
        // (the deal animation, the bar, the margin) 18.5 s are left, and the bar shows them less the margin.
        await table.PassAsync(TimeSpan.FromSeconds(5));
        Reads(
            $$"""
            202 gS=3 re=1 rmT=17500 ldc=[] b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=3 rmC=13 cs={{Wire(Three.Hands[0].Hand)}}
            1002 sit=1 m=5000000 pS=1 rmC=13
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=1 rmC=13
            """,
            (await table.ComeBackAsync(Owner)).Watch.Frames[0]);

        // (A second passes after each join that a move follows: no turn of THIS test begins in a quiet — those are below.)
        // Seat 0 leads its pair. Another seat's turn: seat 3, a second later, waits — it reads the pair on the table.
        await table.PassAsync(TimeSpan.FromSeconds(1));
        await table.PlayAsync(Owner, "5s 5c");
        await table.PassAsync(TimeSpan.FromSeconds(1));
        Reads(
            $$"""
            202 gS=3 re=1 rmT=19000 ldc={{fives}} b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=1 rmC=11
            1002 sit=1 m=5000000 pS=3 rmC=13
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=1 rmC=13 cs={{Wire(Three.Hands[2].Hand)}}
            """,
            (await table.ComeBackAsync(Fourth)).Watch.Frames[0]);

        // Seat 1 beats it. Its own turn, to beat the sevens: seat 3.
        await table.PassAsync(TimeSpan.FromSeconds(1));
        await table.PlayAsync(Second, "7s 7c");
        await table.PassAsync(TimeSpan.FromSeconds(2));
        Reads(
            $$"""
            202 gS=3 re=1 rmT=18000 ldc={{sevens}} b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=1 rmC=11
            1002 sit=1 m=5000000 pS=1 rmC=11
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=3 rmC=13 cs={{Wire(Three.Hands[2].Hand)}}
            """,
            (await table.ComeBackAsync(Fourth)).Watch.Frames[0]);

        // Seat 3 passes. After its pass: its own row says so (the page counts it), and the sevens still lie there.
        await table.PassAsync(TimeSpan.FromSeconds(1));
        await table.PlayAsync(Fourth, cards: null);
        Reads(
            $$"""
            202 gS=3 re=1 rmT=20000 ldc={{sevens}} b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=3 rmC=11
            1002 sit=1 m=5000000 pS=1 rmC=11
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=2 rmC=13 cs={{Wire(Three.Hands[2].Hand)}}
            """,
            (await table.ComeBackAsync(Fourth)).Watch.Frames[0]);

        // Seat 0 passes too: the trick is over. The seat that leads the new one: an empty table, and no pass left.
        await table.PlayAsync(Owner, cards: null);
        Reads(
            $$"""
            202 gS=3 re=1 rmT=20000 ldc=[] b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=1 rmC=11
            1002 sit=1 m=5000000 pS=3 rmC=11 cs={{Wire(Three.Hands[1].Hand.Except(Cards("7s 7c")))}}
            1003 sit=2 m=5000000 pS=0 rmC=0
            1004 sit=3 m=5000000 pS=1 rmC=13
            """,
            (await table.ComeBackAsync(Second)).Watch.Frames[0]);

        // And none of those joins was told anything but its snapshot, nor anybody else a thing about them.
        Assert.All(table.Stage.SocketsOf(Fourth).Skip(1), socket => Assert.Equal(TableWire.Snapshot, socket.Watch.Commands[0]));
        Assert.Equal(0, table.World.Meter.Sum("tables.command.faults") + table.World.Meter.Sum("tables.actor.faults"));
    }

    [Fact]
    public async Task A_seat_that_only_watches_reads_the_round_as_everybody_sees_it_and_no_card_of_anybody()
    {
        await using var table = await Table.DealtAsync(Three);
        await table.PlayAsync(Owner, "5s 5c");

        var back = await table.ComeBackAsync(Watcher);

        // The round as everybody sees it (the owner, 2026-11-02): every seat's backs and status, the fives on the table, the
        // bar of the seat to act — and on the watcher's own row an EMPTY hand, the page's sign that it only watches.
        Reads(
            $$"""
            202 gS=3 re=1 rmT=20000 ldc={{Wire("5s 5c")}} b=1000 Mu=4 tfeg=5000
            1001 sit=0 m=5000000 owner pS=1 rmC=11
            1002 sit=1 m=5000000 pS=3 rmC=13
            1003 sit=2 m=5000000 pS=0 rmC=0 cs=[]
            1004 sit=3 m=5000000 pS=1 rmC=13
            """,
            Assert.Single(back.Watch.Frames));
    }

    [Theory]
    // A round that was played, and a hand that won at the deal (whose result is shown longer).
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_a_result_is_shown_a_page_that_comes_back_reads_a_waiting_table_and_never_a_round_to_resume(bool instantWin)
    {
        // Two at a table of two. Seat 0 goes out in two plays; or, dealt the four threes at the table's first round, at once.
        var deal = instantWin
            ? DealOf(firstSeat: 1, "3s 3c 3d 3h 5s 6c 8d 9h Js Qc Kd Ah 2s", "4s 4h 5c 6s 7d 8h 9s 10c Jd Qh Ks Ac 2d")
            : DealOf(firstSeat: 0, "3c 4d 5c 6d 7c 8d 9c 10d Jc Qd Kc 2c 2d", "3s 3h 5s 6h 7s 8h 9s 10h Js Qh Ks Ah 2s");
        await using var table = await Table.DealtAsync(deal, places: 2);
        if (!instantWin)
        {
            await table.PlayAsync(Owner, "3c 4d 5c 6d 7c 8d 9c 10d Jc Qd Kc");
            await table.PlayAsync(Second, cards: null);
            await table.PlayAsync(Owner, "2c 2d");
        }

        Assert.Single(table.Socket(Second).Watch.Of(TienLenWire.Finish));
        var phase = instantWin ? TienLenClock.InstantWinResultPhase : TienLenClock.ResultPhase;
        var paid = table.World.Store.MainOf(Owner) - Balance;

        // Half-way through the phase, and a millisecond before its end: gS 1, no re, the balances the settlement wrote.
        foreach (var at in new[] { phase / 2, phase - TimeSpan.FromMilliseconds(1) - (phase / 2) })
        {
            await table.PassAsync(at);
            var back = await table.ComeBackAsync(Second);
            Reads(
                $$"""
                202 gS=1 rmT=0 b=1000 Mu=2 tfeg=5000
                1001 sit=0 m={{Balance + paid}} owner
                1002 sit=1 m={{table.World.Store.MainOf(Second)}}
                """,
                Assert.Single(back.Watch.Frames));
            Assert.True(paid > 0 && table.World.Table.Glance.InPlay);
        }

        // The phase ends on the millisecond the game said, and the table waits.
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.False(table.World.Table.Glance.InPlay);
    }

    // ---- rmT: what is left of the turn's real deadline.

    [Theory]
    // Milliseconds into a turn of 21,000 (the bar and the margin) → the bar the page is told.
    [InlineData(0, 20_000)]
    [InlineData(1, 19_999)]
    [InlineData(400, 19_600)]
    [InlineData(1_000, 19_000)]
    [InlineData(12_345, 7_655)]
    [InlineData(19_999, 1)]
    [InlineData(20_000, 0)]
    [InlineData(20_999, 0)]
    public async Task What_a_page_is_told_of_the_bar_counts_from_the_turns_deadline_whenever_it_comes_back(int into, int rmT)
    {
        await using var table = await Table.DealtAsync(Three);
        await table.PlayAsync(Owner, "5s 5c");

        await table.PassAsync(TimeSpan.FromMilliseconds(into));
        var back = await table.ComeBackAsync(Fourth);

        Assert.Equal(rmT, (long)back.Watch.Frames[0][1]!["rmT"]!);

        // The join did not move the deadline: the machine passes for seat 1 at 21,000 ms, not a millisecond earlier.
        await table.PassAsync(TienLenClock.Turn - TimeSpan.FromMilliseconds(into) - TimeSpan.FromMilliseconds(1));
        Assert.Single(table.Socket(Owner).Watch.Of(TienLenWire.Move));
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, table.Socket(Owner).Watch.Of(TienLenWire.Move).Count);
    }

    [Theory]
    // Milliseconds into the FIRST turn of 23,500 (the client's deal animation on top) → the bar: 20 s at the most.
    [InlineData(0, 20_000)]
    [InlineData(2_499, 20_000)]
    [InlineData(2_500, 20_000)]
    [InlineData(2_501, 19_999)]
    [InlineData(22_500, 0)]
    [InlineData(23_499, 0)]
    public async Task In_the_first_turn_the_bar_a_page_is_told_is_never_more_than_the_bar_it_draws(int into, int rmT)
    {
        await using var table = await Table.DealtAsync(Three);

        await table.PassAsync(TimeSpan.FromMilliseconds(into));
        var first = await table.ComeBackAsync(Owner);
        var again = await table.ComeBackAsync(Owner);

        // The same answer twice at the same moment: coming back does not start the turn again.
        Assert.Equal((rmT, rmT), ((long)first.Watch.Frames[0][1]!["rmT"]!, (long)again.Watch.Frames[0][1]!["rmT"]!));
    }

    // ---- The quiet after a snapshot (V39, the server's part).

    [Fact]
    public async Task What_is_told_in_the_quiet_after_a_snapshot_is_held_and_then_sent_in_order()
    {
        await using var table = await Table.DealtAsync(Three);

        // Seat 3 reloads its page; within the next half second two moves are made.
        var back = await table.ComeBackAsync(Fourth);
        await table.PassAsync(TimeSpan.FromMilliseconds(100));
        await table.PlayAsync(Owner, "5s 5c");
        await table.PassAsync(TimeSpan.FromMilliseconds(200));
        await table.PlayAsync(Second, "7s 7c");

        // Told, and not sent: the page is still on its way from the table list to the table (probe S2).
        Assert.Equal(3, back.Watch.Frames.Count);
        Assert.Equal([TableWire.Snapshot], back.Watch.Read.Select(frame => (long)frame[1]!["cmd"]!));
        Assert.Equal(2, table.Socket(Owner).Watch.Read.Count(frame => (long)frame[1]!["cmd"]! == TienLenWire.Move));

        // A millisecond before the quiet is over: still held. Then both, in the order they were told.
        await table.PassAsync(Quiet - TimeSpan.FromMilliseconds(301));
        Assert.Single(back.Watch.Read);
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(["202", "251 1001", "251 1002"], back.Watch.Read.Select(frame => (long)frame[1]!["cmd"]! == TienLenWire.Move ? $"251 {(string)frame[1]!["fP"]!["uid"]!}" : "202"));
    }

    [Fact]
    public async Task A_turn_that_begins_in_the_seats_own_quiet_gets_a_full_bar_after_the_quiet_and_the_margin_after_the_bar()
    {
        await using var table = await Table.DealtAsync(Three);
        await table.PassAsync(TimeSpan.FromSeconds(3));

        // Seat 1 reloads its page at R; 400 ms later seat 0 plays: seat 1 is to act, and its page reads that only at R + 600.
        var back = await table.ComeBackAsync(Second);
        await table.PassAsync(TimeSpan.FromMilliseconds(400));
        await table.PlayAsync(Owner, "5s 5c");
        Assert.DoesNotContain(back.Watch.Read, frame => (long)frame[1]!["cmd"]! == TienLenWire.Move);
        await table.PassAsync(TimeSpan.FromMilliseconds(200));
        Assert.Single(back.Watch.Read, frame => (long)frame[1]!["cmd"]! == TienLenWire.Move);

        // From there its bar runs 20 s, and the machine moves 1 s after the bar is empty: 21,000 ms after the page READ
        // its turn, 21,200 ms after the move that gave it — not a millisecond before.
        await table.PassAsync(TienLenClock.Turn - TimeSpan.FromMilliseconds(1));
        Assert.Single(table.Socket(Owner).Watch.Of(TienLenWire.Move));
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        var moves = table.Socket(Owner).Watch.Of(TienLenWire.Move);
        Assert.Equal(("1002", 2), ((string)moves[^1]["fP"]!["uid"]!, (long)moves[^1]["fP"]!["pS"]!));
        Assert.Equal(1, table.World.Meter.Sum("tables.machine.turns"));

        // The next turn is seat 3's, which no quiet holds: the round's own 21,000 ms.
        await table.PassAsync(TienLenClock.Turn - TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, table.Socket(Owner).Watch.Of(TienLenWire.Move).Count);
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(3, table.Socket(Owner).Watch.Of(TienLenWire.Move).Count);
    }

    [Fact]
    public async Task Another_seats_quiet_lengthens_nobodys_turn_and_its_page_still_sees_the_bar_end_before_the_machine_moves()
    {
        await using var table = await Table.DealtAsync(Three);
        await table.PassAsync(TimeSpan.FromSeconds(3));

        // Seat 3 reloads at R; 400 ms later seat 0 plays and seat 1 — whose page is where it was — is to act.
        var back = await table.ComeBackAsync(Fourth);
        await table.PassAsync(TimeSpan.FromMilliseconds(400));
        await table.PlayAsync(Owner, "5s 5c");

        // Seat 1's turn is the round's 21,000 ms from the move, to the millisecond.
        await table.PassAsync(TienLenClock.Turn - TimeSpan.FromMilliseconds(1));
        Assert.Single(table.Socket(Owner).Watch.Of(TienLenWire.Move));

        // The page of seat 3 read the move 200 ms late and draws seat 1's bar from then: empty 20,200 ms after the move,
        // 800 ms before the machine's — which it has not read a millisecond before it is made.
        Assert.Single(back.Watch.Read, frame => (long)frame[1]!["cmd"]! == TienLenWire.Move);
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, back.Watch.Read.Count(frame => (long)frame[1]!["cmd"]! == TienLenWire.Move));
    }

    [Fact]
    public async Task A_first_turn_that_begins_in_the_quiet_of_the_seat_that_leads_waits_out_the_quiet_the_deal_animation_and_the_bar()
    {
        await using var table = await Table.SeatedAsync();
        await table.SayAsync(Second, TableWire.Ready, "{}");
        await table.SayAsync(Fourth, TableWire.Ready, "{}");

        // The owner — which will play first — reloads its page at R, and 250 ms later presses START.
        var back = await table.ComeBackAsync(Owner);
        await table.PassAsync(TimeSpan.FromMilliseconds(250));
        table.Stage.Plan(Three);
        await table.SayAsync(Owner, TableWire.Ready, "{}");
        Assert.Single(back.Watch.Of(TienLenWire.Deal));
        Assert.DoesNotContain(back.Watch.Read, frame => (long)frame[1]!["cmd"]! == TienLenWire.Deal);

        // Its page reads the 250 at R + 600: 350 ms after the deal. The first clock is the round's 23,500 ms and those
        // 350 ms on top: the machine leads for seat 0 at 23,850 ms after the deal, not a millisecond before.
        var left = Quiet - TimeSpan.FromMilliseconds(250);
        await table.PassAsync(TienLenClock.FirstTurn + left - TimeSpan.FromMilliseconds(1));
        Assert.Empty(table.Socket(Second).Watch.Of(TienLenWire.Move));
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal("1001", (string)Assert.Single(table.Socket(Second).Watch.Of(TienLenWire.Move))["fP"]!["uid"]!);
    }

    [Fact]
    public async Task A_page_that_comes_back_again_within_its_quiet_is_told_no_more_bar_than_the_round_asked_for()
    {
        await using var table = await Table.DealtAsync(Three);
        await table.PassAsync(TimeSpan.FromSeconds(3));

        // Seat 1 reloads at R; at R + 400 the turn comes to it (its clock: 21,000 ms and the 200 ms of quiet left); at
        // R + 500 it reloads AGAIN. 21,100 ms are left of the table's clock — more than the round asked for: the game is
        // told 21,000, and the page a full bar.
        await table.ComeBackAsync(Second);
        await table.PassAsync(TimeSpan.FromMilliseconds(400));
        await table.PlayAsync(Owner, "5s 5c");
        await table.PassAsync(TimeSpan.FromMilliseconds(100));
        var again = await table.ComeBackAsync(Second);
        Assert.Equal(20_000, (long)again.Watch.Frames[0][1]!["rmT"]!);

        // The deadline is where it was: 21,200 ms after the move. The second page's bar — drawn at once, from R + 500 —
        // is empty 1,100 ms before it.
        await table.PassAsync(TienLenClock.Turn + TimeSpan.FromMilliseconds(100) - TimeSpan.FromMilliseconds(1));
        Assert.Single(table.Socket(Owner).Watch.Of(TienLenWire.Move));
        await table.PassAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, table.Socket(Owner).Watch.Of(TienLenWire.Move).Count);
    }

    /// <summary>The 202 a page was told is, line for line, what the test writes.</summary>
    private static void Reads(string expected, JsonNode frame) => Assert.Equal(expected.ReplaceLineEndings("\n"), Shape(frame));

    /// <summary>
    /// A 202 as a page draws it: the table's line, then a line a seat — only the keys that are THERE, so a key that
    /// should not be (a <c>re</c> in a result phase, a <c>cs</c> in another's row) changes the text.
    /// </summary>
    private static string Shape(JsonNode frame)
    {
        var body = frame[1]!.AsObject();
        static string Key(JsonObject from, string key) => from[key] is { } value ? $" {key}={value.ToJsonString()}" : "";
        var lines = new List<string> { $"{(long)body["cmd"]!}{Key(body, "gS")}{Key(body, "re")}{Key(body, "rmT")}{Key(body, "ldc")}{Key(body, "b")}{Key(body, "Mu")}{Key(body, "tfeg")}" };
        foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()))
        {
            lines.Add($"{(string)row["uid"]!}{Key(row, "sit")}{Key(row, "m")}{((bool)row["C"]! ? " owner" : "")}{((bool)row["r"]! ? " ready" : "")}{Key(row, "pS")}{Key(row, "rmC")}{Key(row, "cs")}");
        }

        return string.Join('\n', lines);
    }

    /// <summary>A real table of the real game with its players' sockets, as these tests move it.</summary>
    private sealed class Table(TienLenTableStage stage) : IAsyncDisposable
    {
        public TienLenTableStage Stage { get; } = stage;

        public TableWorld World => Stage.World;

        /// <summary>The socket that holds the player's seat now.</summary>
        public TestSeat Socket(long player) => Stage.SocketsOf(player)[^1];

        /// <summary>Four players at a table of four (two at a table of two), the quiet of their snapshots over.</summary>
        public static async Task<Table> SeatedAsync(int places = 4)
        {
            var table = new Table(await TienLenTableStage.OpenAsync(Stake, places));
            foreach (var player in new[] { Owner, Second, Watcher, Fourth }.Take(places))
            {
                Assert.NotNull(await table.Stage.SitAsync(player));
            }

            await table.PassAsync(TimeSpan.FromSeconds(1));
            return table;
        }

        /// <summary>The round of <paramref name="deal"/> just dealt: every seat of it but the owner's said "ready", the owner started.</summary>
        public static async Task<Table> DealtAsync(Deal deal, int places = 4)
        {
            var table = await SeatedAsync(places);
            foreach (var hand in deal.Hands.Where(hand => hand.Seat != 0))
            {
                await table.SayAsync(TestTables.PlayerAt(hand.Seat), TableWire.Ready, "{}");
            }

            table.Stage.Plan(deal);
            await table.SayAsync(Owner, TableWire.Ready, "{}");
            Assert.Equal(0, table.Stage.UndrawnNumbers);
            return table;
        }

        public Task SayAsync(long player, long command, string body) => Stage.SayAsync(player, Stage.SocketsOf(player).Count - 1, command, body);

        /// <summary>The player plays these cards, or passes.</summary>
        public Task PlayAsync(long player, string? cards) =>
            cards is null ? SayAsync(player, TienLenWire.Pass, "{}") : SayAsync(player, TienLenWire.Play, $$"""{"cs":[{{string.Join(',', Codes(cards))}}]}""");

        public Task<TestSeat> ComeBackAsync(long player) => Stage.RejoinAsync(player);

        public Task PassAsync(TimeSpan by) => Stage.AdvanceAsync(by);

        public ValueTask DisposeAsync() => Stage.DisposeAsync();
    }
}
