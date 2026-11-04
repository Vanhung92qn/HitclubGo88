using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A seat that only WATCHES a round (the owner, 2026-11-02: "vào giữa ván phải thấy bài trên bàn"): a round that shows itself
/// to a watcher (<see cref="IWatchedRound"/>) gives such a seat its own snapshot — when it sits down mid-round, when its
/// socket comes back, and when a round is dealt without it —, and a round that does not, or cannot, leaves it the table's
/// plain one. What a watcher reads is never a seat's own view: <see cref="ITableRound.ViewOf"/> is asked of no watcher.
/// </summary>
public sealed class TableWatchTests
{
    private static async Task<(TableWorld World, TakeTurns Game, TestSeat Owner, TestSeat Guest)> PlayingAsync(Action<ToyFaults>? faults = null)
    {
        var game = new TakeTurns();
        game.Faults.Watches = true;
        faults?.Invoke(game.Faults);
        var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        return (world, game, owner, guest);
    }

    [Fact]
    public async Task Somebody_who_sits_down_in_mid_round_reads_the_rounds_snapshot_for_a_watcher_and_then_the_round_as_it_goes_on()
    {
        var (world, game, owner, guest) = await PlayingAsync();
        await using var _ = world;
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));

        var late = await world.SitAsync(1003);

        // The round's own snapshot, for THIS watcher, after the quiet like any join's — the points so far, whose turn and
        // what is left of it; no secret, and no seat's view was asked for it.
        var snapshot = late.Watch.Of(TableWire.Snapshot).Single();
        Assert.Equal("1003", (string)snapshot["watcher"]!);
        Assert.Equal(3, (long)snapshot["gS"]!);
        Assert.Equal("1002", (string)snapshot["turn"]!);
        Assert.Equal([3L, 0L], snapshot["points"]!.AsArray().Select(point => (long)point!));
        Assert.Equal(TakeTurns.Turn - TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds((long)snapshot["left"]!));
        Assert.Equal(["1001", "1002", "1003"], snapshot["ps"]!.AsArray().Select(row => (string)row!));
        Assert.Null(snapshot["secret"]);
        Assert.Equal([1003L], game.Faults.Watched);
        Assert.Empty(game.Faults.Viewed);
        Assert.Single(late.Watch.Snapshots);

        // Then the round as everybody is told it, and the result.
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        Assert.Equal(2, late.Watch.Of(TakeTurns.Took).Count);
        Assert.Single(late.Watch.Of(TakeTurns.Result));
        Assert.Empty(late.Watch.Of(TakeTurns.Secret));

        // The result phase ends: a waiting table's plain snapshot, as before.
        await world.AdvanceAsync(TakeTurns.ResultPhase);
        Assert.Equal([3L, 1L], late.Watch.Of(TableWire.Snapshot).Select(body => (long)body["gS"]!));
        Assert.Equal(1, world.Meter.Sum("tables.watches", "shown"));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_seat_the_deal_leaves_out_reads_the_plain_snapshot_then_once_the_deal_is_told_the_round_as_a_watcher_sees_it()
    {
        var game = new TakeTurns();
        game.Faults.Watches = true;
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var idle = await world.SitAsync(1003);
        await world.PastQuietAsync();
        var before = idle.Watch.Frames.Count;

        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // Two snapshots: the plain one that makes the page watch, then the round's — its first turn, the whole bar left.
        var told = idle.Watch.Frames.Skip(before).Select(frame => (JsonObject)frame[1]!).Where(body => (long)body["cmd"]! != TableWire.Ready).ToList();
        Assert.Equal([TableWire.Snapshot, TableWire.Snapshot], told.Select(body => (long)body["cmd"]!));
        Assert.Null(told[0]["watcher"]);
        Assert.Equal(3, (long)told[0]["gS"]!);
        Assert.Equal("1003", (string)told[1]["watcher"]!);
        Assert.Equal("1001", (string)told[1]["turn"]!);
        Assert.Equal(TakeTurns.Turn, TimeSpan.FromMilliseconds((long)told[1]["left"]!));
        Assert.Equal([1003L], game.Faults.Watched);

        // The seats of the deal read their own hands and no snapshot of a watcher.
        Assert.Single(owner.Watch.Of(TakeTurns.Secret));
        Assert.DoesNotContain(owner.Watch.Of(TableWire.Snapshot), body => body["watcher"] is not null);
        Assert.DoesNotContain(guest.Watch.Of(TableWire.Snapshot), body => body["watcher"] is not null);
    }

    [Fact]
    public async Task A_watcher_whose_socket_comes_back_reads_the_rounds_snapshot_again_and_a_seat_of_the_deal_its_own_view()
    {
        var (world, game, owner, _) = await PlayingAsync();
        await using var __ = world;
        var late = await world.SitAsync(1003);
        await world.PastQuietAsync();

        var back = await world.RejoinAsync(late);
        Assert.Equal("1003", (string)back.Watch.Of(TableWire.Snapshot).Single()["watcher"]!);
        Assert.Equal([1003L, 1003L], game.Faults.Watched);
        Assert.Empty(game.Faults.Viewed);

        var ownerBack = await world.RejoinAsync(owner);
        Assert.Null(ownerBack.Watch.Of(TableWire.Snapshot).Single()["watcher"]);
        Assert.Equal([0], game.Faults.Viewed);
    }

    [Fact]
    public async Task A_snapshot_for_a_watcher_that_cannot_be_built_is_told_as_the_plain_one_and_the_round_goes_on()
    {
        var (world, game, owner, _) = await PlayingAsync(faults => faults.WatchOf = () => new InvalidOperationException("no view for a watcher"));
        await using var _ = world;

        var late = await world.SitAsync(1003);

        var snapshot = late.Watch.Of(TableWire.Snapshot).Single();
        Assert.Null(snapshot["watcher"]);
        Assert.Equal(["cmd", "b", "gS", "rmT", "aid", "Mu", "hpwd", "tfeg", "ps"], snapshot.Select(pair => pair.Key));
        Assert.Equal(1, world.Meter.Sum("tables.watches", "not shown"));
        Assert.Contains(world.Log.Errors, line => line.Contains("snapshot for a seat that watches it could not be built", StringComparison.Ordinal));
        Assert.Equal(0, world.Meter.Sum("tables.actor.faults") + world.Meter.Sum("tables.command.faults"));

        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        Assert.Single(late.Watch.Of(TakeTurns.Took));
        Assert.Equal([1003L], game.Faults.Watched);
    }

    [Fact]
    public async Task A_round_that_shows_a_watcher_nothing_leaves_the_plain_snapshot_and_a_result_phase_is_always_the_plain_waiting_one()
    {
        var (world, game, owner, guest) = await PlayingAsync(faults => faults.Watches = false);
        await using var _ = world;
        var late = await world.SitAsync(1003);
        Assert.Null(late.Watch.Of(TableWire.Snapshot).Single()["watcher"]);
        Assert.Equal(0, world.Meter.Sum("tables.watches"));

        game.Faults.Watches = true;
        foreach (var points in new[] { 3, 1, 3, 1 })
        {
            await world.SayAsync(points == 3 ? owner : guest, TakeTurns.Take, new JsonObject { ["n"] = points });
        }

        // In the result phase: the plain snapshot, "waiting" — a page told a round is on there waits for a result that never comes.
        var inResult = await world.SitAsync(1004);
        Assert.Equal(1, (long)inResult.Watch.Of(TableWire.Snapshot).Single()["gS"]!);
        Assert.Empty(game.Faults.Watched);
    }

    [Fact]
    public async Task A_round_that_speaks_to_the_seats_it_did_not_deal_is_not_shown_to_them_again_at_the_deal_but_to_a_seat_that_comes_in_later()
    {
        var game = new LowCardPays();
        game.Faults.Watches = true;
        game.Faults.BeginAlso = () => [new Narration.Undealt(new ToyFrame(new JsonObject { ["cmd"] = 999 }))];
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var idle = await world.SitAsync(1003);
        await world.PastQuietAsync();
        var before = idle.Watch.Frames.Count;
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        Assert.Equal([999L], idle.Watch.Frames.Skip(before).Select(frame => (long)frame[1]!["cmd"]!).Where(cmd => cmd != TableWire.Ready));
        Assert.Empty(game.Faults.Watched);

        var late = await world.SitAsync(1004);
        var snapshot = late.Watch.Of(TableWire.Snapshot).Single();
        Assert.Equal(["1001", "1002"], snapshot["dealt"]!.AsArray().Select(row => (string)row!));
        Assert.Equal([1004L], game.Faults.Watched);
    }
}
