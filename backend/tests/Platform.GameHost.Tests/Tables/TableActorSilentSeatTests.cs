using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A seat that is READY and has nobody behind it must not leave its table stuck (docs/THIET-KE-P6.md §5.10; review FC2-2;
/// the lead's ruling of 2026-10-10). Three rules, each on the ONE question the deal asks already — a socket is bound and
/// it pinged within <see cref="TablePolicy.AliveWithin"/>:
/// (a) "ready" is TAKEN only from a seat somebody is behind: from any other it is dropped and counted, never echoed;
/// (b) a ready seat found with nobody behind it at a start, at a lap of the deal or when the hold is known, loses its
/// mark at once, and a table that waits on is told afresh;
/// (c) the ownership goes to a seat somebody is behind when there is one — and only otherwise to one that is merely bound.
/// </summary>
public sealed class TableActorSilentSeatTests
{
    private static readonly TimeSpan Silent = TablePolicy.Default.AliveWithin + TimeSpan.FromMilliseconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string[] ReadyOf(TestSeat seat, int since = 0) =>
        [.. seat.Watch.Frames.Skip(since).Select(frame => frame[1] as JsonObject).Where(body => body is not null && (long)body["cmd"]! == TableWire.Ready).Select(body => (string)body!["uid"]!)];

    /// <summary>The rows of the last snapshot the seat was told: who is there, who owns the table, who is marked ready.</summary>
    private static (string Uid, bool Owner, bool Ready)[] LastSnapshot(TestSeat seat) =>
        [.. seat.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (bool)row["C"]!, (bool)row["r"]!))];

    // ---- (a) "ready" is taken only from a seat somebody is behind.

    [Fact]
    public async Task A_ready_from_a_seat_nobody_is_behind_is_dropped_and_counted_and_nobody_reads_an_echo()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);

        // A hidden tab: no ping (probe S2), and with "auto ready" on it still answers every snapshot with a cmd 5.
        hidden.Watch.LastPingAgo = Silent;
        await world.ReadyAsync(hidden);

        Assert.Empty(ReadyOf(hidden));
        Assert.Empty(ReadyOf(owner));
        Assert.Empty(ReadyOf(third));
        Assert.Equal(1, world.Meter.Sum("tables.moves", "dropped: not alive"));

        // Nobody is ready: that is what every page shows, and what the owner's start reads.
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");

        // The same seat with somebody behind it: taken, and told to everybody — itself included.
        hidden.Watch.Resume();
        await world.ReadyAsync(hidden);
        Assert.Equal([hidden.Uid], ReadyOf(hidden));
        Assert.Equal([hidden.Uid], ReadyOf(owner));
        Assert.Equal([hidden.Uid], ReadyOf(third));
        await world.ReadyAsync(owner);
        Assert.Single(hidden.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_ready_at_the_very_limit_of_the_policy_is_taken()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        guest.Watch.LastPingAgo = TablePolicy.Default.AliveWithin;

        await world.ReadyAsync(guest);

        Assert.Equal([guest.Uid], ReadyOf(owner));
        Assert.Equal(0, world.Meter.Sum("tables.moves", "dropped: not alive"));
    }

    [Fact]
    public async Task A_ready_said_by_a_silent_seat_that_watches_a_round_or_its_result_is_dropped_too()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var watcher = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.True(world.Table.Glance.InPlay);

        // While the round is on, and while its result is shown: the ready button of a seat that watches is up (probe S3).
        watcher.Watch.LastPingAgo = Silent;
        await world.ReadyAsync(watcher);
        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        await world.ReadyAsync(watcher);
        Assert.Equal(2, world.Meter.Sum("tables.moves", "dropped: not alive"));
        Assert.DoesNotContain(watcher.Uid, ReadyOf(watcher));

        // The phase ends: nobody is told a "ready" that was never taken, and no snapshot marks the seat.
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.False(world.Table.Glance.InPlay);
        Assert.DoesNotContain(watcher.Uid, ReadyOf(owner));
        Assert.DoesNotContain(watcher.Uid, ReadyOf(guest));
        Assert.DoesNotContain(LastSnapshot(watcher), row => row.Ready);
    }

    // ---- (b) A ready seat found with nobody behind it loses its mark at once.

    [Fact]
    public async Task A_ready_seat_found_silent_at_a_start_loses_its_mark_at_once_and_every_page_is_told_afresh()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(hidden);
        Assert.Equal([hidden.Uid], ReadyOf(owner));
        hidden.Watch.Hide();
        world.Time.Advance(Silent + RecordingWatch.PingEvery);
        var (ownerHad, hiddenHad, thirdHad) = (owner.Watch.Frames.Count, hidden.Watch.Frames.Count, third.Watch.Frames.Count);

        await world.ReadyAsync(owner);

        // The owner reads why — and then the table as it is: a fresh snapshot in which nobody is ready, and no mark
        // after it. What the owner sees from here is what a start would deal.
        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.Equal([TableWire.Error, TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad));
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);
        Assert.Equal([TableWire.Snapshot], third.Watch.Commands.Skip(thirdHad));
        Assert.DoesNotContain(LastSnapshot(third), row => row.Ready);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");

        // Its own page gets that snapshot too, and answers it with a cmd 5 ("auto ready"): dropped, by rule (a) — no loop.
        Assert.Equal([TableWire.Snapshot], hidden.Watch.Commands.Skip(hiddenHad));
        await world.ReadyAsync(hidden);
        Assert.Equal([TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad + 1));
        Assert.Equal([TableWire.Snapshot], hidden.Watch.Commands.Skip(hiddenHad));

        // Somebody who IS there says ready: the start deals exactly whom the owner's page shows as ready.
        await world.ReadyAsync(third);
        await world.ReadyAsync(owner);
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1001L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
    }

    [Fact]
    public async Task A_start_the_store_refuses_still_takes_the_mark_of_a_silent_seat_back()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var guest = await world.SitAsync(1003);
        await world.ReadyAsync(hidden);
        await world.ReadyAsync(guest);
        hidden.Watch.LastPingAgo = Silent;
        world.Store.SetSwitch(LowCardPays.Id, open: false);
        var (ownerHad, guestHad) = (owner.Watch.Frames.Count, guest.Watch.Frames.Count);

        await world.ReadyAsync(owner);

        // The hold named the two seats somebody is behind, and was refused. The owner reads the words, the marks that
        // stand (its start button comes back by them: probe S11) — and the table told afresh, without the silent seat's.
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1001L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal([TableWire.Error, TableWire.Ready, TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.Skip(ownerHad));
        Assert.Equal([guest.Uid, guest.Uid], ReadyOf(owner, ownerHad));
        Assert.Equal([(guest.Uid, true)], LastSnapshot(owner).Where(row => row.Ready).Select(row => (row.Uid, row.Ready)));
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], guest.Watch.Commands.Skip(guestHad));
        Assert.Equal([guest.Uid], ReadyOf(guest, guestHad));
    }

    [Fact]
    public async Task A_seat_that_fell_silent_while_its_hold_was_in_flight_loses_its_mark_with_the_void()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        var (ownerHad, guestHad) = (owner.Watch.Frames.Count, guest.Watch.Frames.Count);

        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        guest.Watch.LastPingAgo = Silent;
        world.Store.Gate.SetResult();
        world.Store.Gate = null;
        await turn;

        // Voided before any card; the table waits. The owner reads "busy" and NO mark of the seat that is not there —
        // then the table told afresh, to both pages: nobody is ready, so nobody is shown a start that would deal nothing.
        Assert.Equal(VoidReason.NotDealt, world.Store.VoidReasonOf(world.Store.Rounds.Single()));
        Assert.Equal([TableWire.Error, TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad));
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);
        Assert.Equal([TableWire.Snapshot], guest.Watch.Commands.Skip(guestHad));

        // The next start of the owner holds nothing: nobody is ready.
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.Busy, TableWords.NobodyReady], owner.Errors);
        Assert.Single(world.Store.Calls, call => call.What == "hold");
    }

    // ---- (c) The ownership goes to a seat somebody is behind.

    [Fact]
    public async Task When_the_owner_leaves_the_table_passes_to_the_next_seat_somebody_is_behind_not_to_one_that_is_only_bound()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        var alive = await world.SitAsync(1003);
        hidden.Watch.LastPingAgo = Silent;

        await world.LeaveAsync(owner);

        // By ascending place the next seat is the hidden one: it is passed over.
        Assert.Equal(alive.Uid, (string)alive.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal(alive.Uid, (string)hidden.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal([(hidden.Uid, false), (alive.Uid, true)], LastSnapshot(alive).Select(row => (row.Uid, row.Owner)));
    }

    [Fact]
    public async Task With_nobody_behind_any_seat_the_table_still_passes_to_a_seat_with_a_socket()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var gone = await world.SitAsync(1002);
        var hidden = await world.SitAsync(1003);
        var last = await world.SitAsync(1004);
        hidden.Watch.LastPingAgo = Silent;
        last.Watch.LastPingAgo = Silent;
        await world.DetachAsync(gone);

        await world.LeaveAsync(owner);

        // By ascending place from the owner's: the seat with no socket is passed over, and of the two that are bound
        // and silent the NEXT one takes the table — not the last.
        Assert.Equal(hidden.Uid, (string)hidden.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal(hidden.Uid, (string)last.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    [Fact]
    public async Task A_silent_owner_gives_the_table_to_a_seat_somebody_is_behind_at_the_tables_next_turn()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var first = await world.SitAsync(1002);
        var second = await world.SitAsync(1003);
        owner.Watch.LastPingAgo = Silent;

        // A guest says ready at a table whose owner is not there: it is taken — and then the table is the guest's own. A
        // new owner is not "ready": it starts.
        await world.ReadyAsync(first);
        Assert.Equal(first.Uid, (string)first.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal(first.Uid, (string)owner.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
        Assert.Equal([(owner.Uid, false, false), (first.Uid, true, false), (second.Uid, false, false)], LastSnapshot(second));
        Assert.Equal([TableWire.Ready, TableWire.OwnerChange, TableWire.Snapshot], first.Watch.Commands.TakeLast(3));

        // The other guest says ready, the new owner starts: a round for the two who are there. The old owner watches.
        await world.ReadyAsync(second);
        await world.ReadyAsync(first);
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1002L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_silent_owner_keeps_its_table_while_nobody_else_is_there_either()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var hidden = await world.SitAsync(1002);
        owner.Watch.LastPingAgo = Silent;
        hidden.Watch.LastPingAgo = Silent;

        await world.ReadyAsync(hidden);

        Assert.Empty(owner.Watch.Of(TableWire.OwnerChange));
        Assert.Empty(hidden.Watch.Of(TableWire.OwnerChange));
        Assert.Contains(LastSnapshot(hidden), row => row.Uid == owner.Uid && row.Owner);
    }

    [Fact]
    public async Task A_newcomer_at_a_table_whose_owner_is_not_there_owns_it_from_its_first_snapshot()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        owner.Watch.LastPingAgo = Silent;

        var newcomer = await world.SitAsync(1002);

        Assert.Equal([(owner.Uid, false), (newcomer.Uid, true)], LastSnapshot(newcomer).Select(row => (row.Uid, row.Owner)));
        Assert.Equal(newcomer.Uid, (string)owner.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    [Fact]
    public async Task A_table_of_two_whose_guest_went_silent_shows_nobody_a_ready_that_a_start_would_not_deal_and_does_not_strand_whoever_comes_next()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        guest.Watch.Hide();
        world.Time.Advance(TimeSpan.FromMinutes(1));

        // The owner starts: nobody is ready, and from then on no page shows the guest as ready.
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.DoesNotContain(LastSnapshot(owner), row => row.Ready);
        Assert.DoesNotContain(LastSnapshot(guest), row => row.Ready);

        // The owner gives up and leaves. Nobody is behind the seat that is left: it holds the table for whoever comes...
        await world.LeaveAsync(owner);
        Assert.Equal(guest.Uid, (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);

        // ...and whoever comes owns it at once: a newcomer never waits for an owner who is not there.
        var newcomer = await world.SitAsync(1003);
        Assert.Contains(LastSnapshot(newcomer), row => row.Uid == newcomer.Uid && row.Owner);
        Assert.DoesNotContain(LastSnapshot(newcomer), row => row.Ready);
        Assert.Equal(newcomer.Uid, (string)guest.Watch.Of(TableWire.OwnerChange)[^1]["uid"]!);
    }

    // ---- One read of each seat a decision (review FC2-4).

    [Fact]
    public async Task The_owner_is_asked_once_in_a_lap_of_the_deal_and_a_round_is_never_dealt_without_the_seat_that_started_it()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(second);
        await world.ReadyAsync(third);

        // The value another thread writes: at the limit when it is first read, a millisecond past it at any later read.
        var reads = owner.Watch.PingReads;
        owner.Watch.ThenAnswers(TablePolicy.Default.AliveWithin, Silent, Silent, Silent);
        world.Post(owner, TableWire.Ready);
        await world.Table.DrainAsync(Ct);

        // Up to the hold's answer the owner was asked once, and the hold names it; asked again when the hold is known
        // applied, it is not there any more: the round is voided before any card. Nobody plays a round its owner is not in.
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1001L, 1002L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal(VoidReason.NotDealt, world.Store.VoidReasonOf(world.Store.Rounds.Single()));
        Assert.Empty(second.Watch.Of(LowCardPays.Hand));
        Assert.True(owner.Watch.PingReads - reads >= 2);
    }
}
