using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Review P5.6 round 2, NC-2: what a zone costs, and gets, when its turn comes too late for the frames of a close or an
/// opening. A late zone at an opening read its player's position by key — one read each, the snapshot storm N-6 had
/// measured away for a retell; and a bettor late at a close got a snapshot that shows the dice and never its "+N" (the
/// client takes its winnings from a 1004 alone, TaiXiuGameView.ts:674, and shows them when it reveals, :604-606).
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private const string Won109000 = """[5,{"cmd":1004,"G":0,"GX":109000,"gR":10000,"gB":60000,"gBB":50000}]""";

    [Fact]
    public async Task Zones_whose_turn_comes_late_at_an_opening_are_served_from_what_the_narrator_knows_of_the_new_round_without_a_read_each()
    {
        const int Zones = 1_000;
        var rounds = new ScriptedRounds();
        var open = OpenRound(120);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(50));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(1);
        var zones = new List<RecordingZone>(Zones);
        for (var player = 100; player < 100 + Zones; player++)
        {
            zones.Add(await harness.SubscribeAsync(player));
        }

        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        foreach (var zone in zones)
        {
            await zone.UntilAsync("""[5,{"cmd":1003,""");
        }

        // The next round, told as it opens — from its 1002: nothing of it was read. This host takes one bet in it.
        clock.Advance(TimeSpan.FromSeconds(15));
        var next = OpenRound(121, clock.GetUtcNow());
        rounds.Show(next);
        await probe.UntilAsync("""[5,{"cmd":1002,""");
        harness.Narrator.BetTaken(next, 100, Side.Tai, 7_000);
        var reads = rounds.PositionReads;

        // A pause of the process: every zone's turn comes a second and a millisecond after the opening.
        clock.Advance(TimeSpan.FromMilliseconds(1_001));
        var snapshots = new List<string>(Zones);
        foreach (var zone in zones)
        {
            snapshots.Add(Assert.Single(await zone.TurnAsync()));
        }

        Assert.All(snapshots, snapshot => Assert.StartsWith("""[5,{"cmd":1005,"sid":121,"gS":2,""", snapshot, StringComparison.Ordinal));
        Assert.Equal(0, rounds.PositionReads - reads);
        Assert.Contains(""","b":{"eid":1,"v":7000}}]""", snapshots[0], StringComparison.Ordinal);
        Assert.DoesNotContain(""","b":""", snapshots[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// The lead's decision (player-visible): a bettor whose zone is pushed a snapshot of a round closed and not settled yet
    /// gets its own 1004 first, in the same turn — the client then holds what it won when the 1005 shows the dice, and
    /// says "+N". Nobody else's turn changes.
    /// </summary>
    [Fact]
    public async Task A_bettor_whose_close_came_too_late_for_its_zone_gets_its_own_1004_before_the_snapshot_that_shows_the_dice()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(122);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var bettor = await harness.SubscribeAsync(7);
        var onlooker = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1220, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");

        // Told on time; these two zones' work loops were busy for a second and a millisecond.
        clock.Advance(TimeSpan.FromMilliseconds(1_001));

        var turn = await bettor.TurnAsync();
        Assert.Equal(2, turn.Length);
        Assert.Equal(Won109000, turn[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":122,"gS":3,""", turn[1], StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", turn[1], StringComparison.Ordinal);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":122,"gS":3,""", Assert.Single(await onlooker.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// A zone that took its close as frames — toast, shake, its winnings held — and falls behind later in the same round is
    /// pushed the snapshot alone: a second 1004 would be a second "Trả Tiền Cân Cửa." (TaiXiuGameView.ts:672).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_bettor_that_took_its_close_as_frames_is_not_told_its_1004_again_by_a_snapshot_pushed_later_in_the_round(bool afterALine)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(123);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var bettor = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        const string Line = """[5,{"cmd":1011,"fu":"writer","mgs":"sắp mở"}]""";
        if (afterALine)
        {
            // A chat line told just before: the zone takes it and the close in one turn.
            chat.Write("writer", "sắp mở");
            await probe.UntilAsync(Line);
        }

        rounds.Positions(1230, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        string[] taken = afterALine ? [Line, Won109000, Dice256] : [Won109000, Dice256];
        Assert.Equal(taken, await bettor.TurnAsync());

        var snapshot = await PushedSnapshotAsync(bettor, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":123,"gS":3,""", snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// A snapshot the zone asked for — its own 1005, a page that has just loaded — is the snapshot alone, as before; and it
    /// has told the zone the close: one pushed after it brings no 1004 either.
    /// </summary>
    [Fact]
    public async Task A_zones_own_1005_in_a_closed_round_is_answered_by_the_snapshot_alone_and_so_is_one_pushed_after_it()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(124);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1240, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");

        var (bettor, answer) = await harness.AnsweredAsync(7);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":124,"gS":3,""", Assert.Single(answer), StringComparison.Ordinal);
        var snapshot = await PushedSnapshotAsync(bettor, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":124,"gS":3,""", snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// The book the narrator keeps is one round's. A bet this host takes in the NEXT round before the narrator has told
    /// it starts that round's book — and the round still shown is then served by a read, never from the next round's bets.
    /// </summary>
    [Fact]
    public async Task A_bet_taken_in_a_round_not_told_yet_does_not_serve_the_snapshot_of_the_round_still_shown()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(125);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var bettor = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1250, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        Assert.Equal([Won109000, Dice256], await bettor.TurnAsync());

        // Round 126 opened, and this host took the player's bet in it, before the narrator read that opening.
        harness.Narrator.BetTaken(OpenRound(126, clock.GetUtcNow()), 7, Side.Xiu, 5_000);
        var reads = rounds.PositionReads;

        var snapshot = await PushedSnapshotAsync(bettor, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":125,"gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(1, rounds.PositionReads - reads);
    }
}
