using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 C8: the generation-B lobby icon (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9) as the narrator tells it to a zone that follows the
/// round from the lobby (<see cref="TaiXiuLobbyWatch"/>): a 1016 first, then a 1015 for a new round, the totals and the close — the
/// close's dice with the close and never before (CLAUDE.md rule 17) —, a fresh 1016 in place of what it could not take as it was told.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    [Fact]
    public async Task A_lobby_icon_is_told_a_1016_then_the_totals_the_close_and_the_next_round_and_no_die_before_the_close()
    {
        var rounds = new ScriptedRounds();
        rounds.Put(Settled(OpenRound(3), new Dice(1, 2, 6), 0));
        rounds.Show(OpenRound(4));
        rounds.Totals(40, new SideTotals(30_000, 2, 12_000, 1));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuClassicSimmsJsonWire.Instance);
        var zone = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(zone);
        var told = new List<string>();

        // TXN:221-229: the clock and gS — no money, no die while betting —, then the money as a 1015 (TXN:242-249).
        told.AddRange(await LobbyTurnAsync(zone));
        Assert.Equal(
            ["""[5,{"cmd":1016,"gS":2,"rmT":40000,"tFP":15000}]""", """[5,{"cmd":1015,"d":{"cmd":1008,"bTB":30000,"sTB":12000}}]"""],
            told);
        Assert.Equal(1, harness.Narrator.LobbyWatching);

        rounds.Totals(40, new SideTotals(35_000, 3, 12_000, 1));
        clock.Advance(TaiXiuNarrator.TotalsInterval);
        told.AddRange(await zone.TurnAsync());
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":35000,"sTB":12000}}]""", told[^1]);

        // Not a die in anything told before the close.
        Assert.All(told, frame => Assert.DoesNotContain("\"d1\"", frame, StringComparison.Ordinal));

        // The close: its dice and the matched total, as the window's 1003 is told (TXN:252-258).
        rounds.Positions(40, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(OpenRound(4), new Dice(2, 5, 6), 12_000));
        Assert.Equal(["""[5,{"cmd":1015,"d":{"cmd":1004,"d1":2,"d2":5,"d3":6,"gBB":12000}}]"""], await zone.TurnAsync());

        // The next round, seen as it opens: the icon counts its betting time from now (TXN:251-252).
        rounds.Show(OpenRound(5, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1015,"d":{"cmd":1002}}]"""], await zone.TurnAsync());

        zone.Leave();
        Assert.Equal(0, harness.Narrator.LobbyWatching);
    }

    [Fact]
    public async Task A_close_seen_late_is_retold_to_the_lobby_icon_as_a_1016_with_its_dice()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(6);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuClassicSimmsJsonWire.Instance);
        var zone = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(zone);
        Assert.StartsWith("""[5,{"cmd":1016,"gS":2,""", (await LobbyTurnAsync(zone))[0], StringComparison.Ordinal);

        // A second past the close when it is read: retold (TaiXiuNarrator.RetoldAfter) — the result phase, the dice at the root.
        clock.Advance(TimeSpan.FromSeconds(41));
        rounds.Show(Closed(open, new Dice(6, 5, 4), 0));
        Assert.Equal(["""[5,{"cmd":1016,"gS":3,"rmT":14000,"tFP":15000,"d1":6,"d2":5,"d3":4}]"""], await zone.TurnAsync());
    }

    [Fact]
    public async Task A_lobby_icon_that_overflows_its_wait_or_misses_its_turn_takes_one_1016_in_place_of_what_waited()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(7));
        rounds.Totals(70, new SideTotals(5_000, 1, 0, 0));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), wire: TaiXiuClassicSimmsJsonWire.Instance);
        var zone = new RecordingZone(WebSocketMessageType.Text);
        var watch = harness.Narrator.WatchFromLobby(zone);
        string[] shown = ["""[5,{"cmd":1016,"gS":2,"rmT":40000,"tFP":15000}]""", """[5,{"cmd":1015,"d":{"cmd":1008,"bTB":5000,"sTB":0}}]"""];
        Assert.Equal(shown, await LobbyTurnAsync(zone));
        var version = harness.Narrator.LobbySnapshot(WebSocketMessageType.Text)!.Value.Version;
        var frame = harness.Narrator.LobbySnapshot(WebSocketMessageType.Text)!.Value.Frames[1];

        // One more frame than may wait, never taken: dropped — and the turn after is a 1016 alone, never the backlog.
        for (var i = 1; i <= TaiXiuLobbyWatch.MaxWaitingFrames + 1; i++)
        {
            watch.Offer(version + i, [frame]);
        }

        Assert.Equal(shown, (await zone.TakeNowAsync()).Select(zone.Decoded));

        // A turn that could not be queued — the socket's work queue full —: a 1016 at the next turn, nothing it missed.
        zone.Full = true;
        watch.Offer(version + TaiXiuLobbyWatch.MaxWaitingFrames + 2, [frame]);
        zone.Full = false;
        Assert.Equal(shown, (await zone.TakeNowAsync()).Select(zone.Decoded));
    }

    [Fact]
    public async Task A_lobby_icon_is_told_nothing_while_its_zone_watches_the_game_and_a_fresh_1016_once_it_leaves()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(8));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuClassicSimmsJsonWire.Instance);
        var zone = new RecordingZone(WebSocketMessageType.Text);
        var watch = harness.Narrator.WatchFromLobby(zone);
        Assert.NotEmpty(await LobbyTurnAsync(zone));

        // The zone's 1005 (TaiXiuNarrator.Watch): the window tells it everything.
        watch.Suspend();
        rounds.Totals(80, new SideTotals(7_000, 1, 0, 0));
        clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.True(await zone.QuietAsync(), "A lobby icon was told while its zone watched the game.");

        // Its 1006: a fresh 1016, the totals as they stand.
        watch.Resume();
        Assert.Equal(
            ["""[5,{"cmd":1016,"gS":2,"rmT":39000,"tFP":15000}]""", """[5,{"cmd":1015,"d":{"cmd":1008,"bTB":7000,"sTB":0}}]"""],
            await zone.TurnAsync());
    }

    [Fact]
    public async Task Sunwins_narrator_has_no_lobby_to_follow()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(9));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));

        Assert.Throws<InvalidOperationException>(() => harness.Narrator.WatchFromLobby(new RecordingZone(WebSocketMessageType.Binary)));
        Assert.Equal(0, harness.Narrator.LobbyWatching);
    }

    /// <summary>The zone's turns until one holds a frame: a zone that follows before the narrator told anything is answered at its first telling.</summary>
    private static async Task<string[]> LobbyTurnAsync(RecordingZone zone)
    {
        while (true)
        {
            if (await zone.TurnAsync() is { Length: > 0 } frames)
            {
                return frames;
            }
        }
    }
}
