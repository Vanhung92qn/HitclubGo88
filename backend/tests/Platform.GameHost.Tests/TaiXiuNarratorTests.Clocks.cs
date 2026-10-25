using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Review P5.6 round 2, NC-4: N-3 measured a transition's lateness with THIS HOST's wall clock against stamps the DATABASE
/// wrote (closed_at, opens_at: its clock_timestamp()). On one machine the two are one clock. Apart, a host a second ahead
/// retells every close and every opening — no shake, no 1004, no "+N", for anybody, ever — and one a second behind is
/// never late. Lateness is the database's clock at the view's newest read, plus the time elapsed here since (monotonic);
/// a zone's deadline is a monotonic instant (docs/THIET-KE-P5.md, P5-R9).
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private const string Won1004 = """[5,{"cmd":1004,"G":0,"GX":9800,"gR":0,"gB":5000,"gBB":5000}]""";

    [Theory]
    [InlineData(1_500, 400, false)]
    [InlineData(-1_500, 400, false)]
    [InlineData(1_500, 2_000, true)]
    [InlineData(-1_500, 2_000, true)]
    public async Task A_close_is_late_by_the_databases_clock_whatever_this_hosts_wall_clock_says(int hostAheadMilliseconds, int seenAfterMilliseconds, bool retold)
    {
        // Round 111 opened at Opened by the database's clock; this host's wall clock is a second and a half off it.
        var rounds = new ScriptedRounds { HostAhead = TimeSpan.FromMilliseconds(hostAheadMilliseconds) };
        var open = OpenRound(111);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40) + rounds.HostAhead);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var bettor = await harness.SubscribeAsync(7);

        // It closes at Opened + 50 s, and the view reads that so long after.
        clock.Advance(TimeSpan.FromSeconds(10) + TimeSpan.FromMilliseconds(seenAfterMilliseconds));
        rounds.Positions(1110, Position(7, Side.Tai, 5_000, refund: 0, payout: 9_800, rake: 200));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 5_000));

        var turn = await bettor.TurnBeyondTotalsAsync();
        if (retold)
        {
            // Its own 1004 first: the round is not settled (NC-2).
            Assert.Equal(2, turn.Length);
            Assert.Equal(Won1004, turn[0]);
            Assert.StartsWith("""[5,{"cmd":1005,"sid":111,"gS":3,""", turn[1], StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal([Won1004, Dice256], turn);
        }
    }

    [Theory]
    [InlineData(1_500, 400, false)]
    [InlineData(-1_500, 400, false)]
    [InlineData(1_500, 2_000, true)]
    [InlineData(-1_500, 2_000, true)]
    public async Task An_opening_is_late_by_the_databases_clock_whatever_this_hosts_wall_clock_says(int hostAheadMilliseconds, int seenAfterMilliseconds, bool retold)
    {
        var rounds = new ScriptedRounds { HostAhead = TimeSpan.FromMilliseconds(hostAheadMilliseconds) };
        var open = OpenRound(112);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(50) + rounds.HostAhead);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await zone.UntilAsync("""[5,{"cmd":1003,""");

        // The next round opens 15 s later by the database's clock, and the view reads that so long after.
        var opensAt = Opened + TimeSpan.FromSeconds(65);
        clock.Advance(TimeSpan.FromSeconds(15) + TimeSpan.FromMilliseconds(seenAfterMilliseconds));
        rounds.Show(OpenRound(113, opensAt));

        var turn = await zone.TurnAsync();
        if (retold)
        {
            Assert.StartsWith("""[5,{"cmd":1005,"sid":113,"gS":2,""", Assert.Single(turn), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["""[5,{"cmd":1002,"sid":113}]""", ZeroTotals], turn);
        }
    }

    /// <summary>The wall clock stepped (NTP) while a close waits for its zone's turn: no time passed, nothing is late.</summary>
    [Fact]
    public async Task A_close_waiting_in_a_zone_is_not_made_late_by_this_hosts_wall_clock_being_set_forward()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(114);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");

        clock.AdvanceWall(TimeSpan.FromSeconds(5));

        Assert.Equal(["""[5,{"cmd":1004,"gBB":0}]""", Dice256], await zone.TurnAsync());
    }

    /// <summary>And the other way: a second of this host's time passed, whatever its wall clock shows.</summary>
    [Fact]
    public async Task A_close_that_waited_more_than_a_second_of_this_hosts_time_is_late_although_its_wall_clock_stood()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(115);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");

        clock.AdvanceMonotonic(TimeSpan.FromMilliseconds(1_001));

        Assert.StartsWith("""[5,{"cmd":1005,"sid":115,"gS":3,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>A zone's second counts from the transition, not from the moment the narrator told it.</summary>
    [Theory]
    [InlineData(600, false)]
    [InlineData(601, true)]
    public async Task A_close_told_four_tenths_of_a_second_late_may_wait_six_tenths_more_for_its_zones_turn_and_no_longer(int waitedMilliseconds, bool late)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(117);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40.4));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");

        clock.Advance(TimeSpan.FromMilliseconds(waitedMilliseconds));

        var turn = await zone.TurnAsync();
        if (late)
        {
            Assert.StartsWith("""[5,{"cmd":1005,"sid":117,"gS":3,""", Assert.Single(turn), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["""[5,{"cmd":1004,"gBB":0}]""", Dice256], turn);
        }
    }

    /// <summary>The same for an opening.</summary>
    [Theory]
    [InlineData(600, false)]
    [InlineData(601, true)]
    public async Task An_opening_told_four_tenths_of_a_second_late_may_wait_six_tenths_more_for_its_zones_turn_and_no_longer(int waitedMilliseconds, bool late)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(118);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(50));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        clock.Advance(TimeSpan.FromSeconds(15.4));
        rounds.Show(OpenRound(119, Opened + TimeSpan.FromSeconds(65)));
        await probe.UntilAsync("""[5,{"cmd":1002,""");

        clock.Advance(TimeSpan.FromMilliseconds(waitedMilliseconds));

        var turn = await zone.TurnAsync();
        if (late)
        {
            Assert.StartsWith("""[5,{"cmd":1005,"sid":119,"gS":2,""", Assert.Single(turn), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["""[5,{"cmd":1002,"sid":119}]""", ZeroTotals], turn);
        }
    }

    /// <summary>
    /// What the database's clock said at the view's last read, plus the time that passed here since: a close read in time
    /// whose step then waited two seconds for the database is late when it is told — with no newer read to say so.
    /// </summary>
    [Fact]
    public async Task A_close_read_in_time_and_told_after_a_slow_step_is_late_by_the_time_that_passed_here_since_the_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(116);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);

        // The close is read on time; the step's read of the positions waits, and so does every later read of the round.
        clock.Advance(TimeSpan.FromSeconds(40));
        var wholeReads = rounds.PositionsReads;
        rounds.PositionsHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await UntilAsync(() => rounds.PositionsReads > wholeReads);
        rounds.LatestHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await UntilAsync(() => rounds.LatestWaiting > 0);
        try
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            rounds.PositionsHold.SetResult();

            Assert.StartsWith("""[5,{"cmd":1005,"sid":116,"gS":3,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        }
        finally
        {
            rounds.LatestHold.SetResult();
        }
    }
}
