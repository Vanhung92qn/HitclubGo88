using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// "A seat with nobody behind it is never dealt in" (docs/THIET-KE-P6.md §5.10; review FM-2, FC-5; the lead's C5): ONE
/// rule — a socket is bound AND it pinged within <see cref="TablePolicy.AliveWithin"/> — asked of the seat's watch at two
/// moments: before EACH hold attempt, the owner's seat included; and when the hold is KNOWN applied, where a seat that
/// is no longer alive means the round is voided before any card.
/// </summary>
public sealed class TableActorAliveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- (i) Before each hold attempt: who is dealt.

    [Fact]
    public async Task A_seat_whose_watch_dies_between_two_hold_attempts_of_one_deal_is_not_in_the_next_hold()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001, balance: 50_000);
        var poor = await world.SitAsync(1002, balance: 50_000);
        var dying = await world.SitAsync(1003, balance: 50_000);
        var fourth = await world.SitAsync(1004, balance: 50_000);
        await world.ReadyAsync(poor);
        await world.ReadyAsync(dying);
        await world.ReadyAsync(fourth);

        // The first hold will be refused for the seat that cannot cover it. The third seat's socket stopped reading: its
        // watch is one frame from falling behind — the very next frame it is told (that the poor seat left) kills it.
        world.Store.SetMain(1002, 150);
        dying.Watch.Stalled = true;
        dying.Watch.Capacity = 0;
        await world.ReadyAsync(owner);

        var holds = world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
        Assert.Equal(2, holds.Count);
        Assert.Equal([1001L, 1002L, 1003L, 1004L], holds[0].Seats.Select(seat => seat.PlayerId));
        Assert.True(dying.Watch.Behind);

        // The second hold does not name the seat nobody is behind any more: it is not held, not dealt, and it pays nothing.
        Assert.Equal([1001L, 1004L], holds[1].Seats.Select(seat => seat.PlayerId));
        Assert.Equal((50_000, 0), (world.Store.MainOf(1003), world.Store.StackOf(1003)));
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
        Assert.Single(fourth.Watch.Of(LowCardPays.Hand));
        Assert.Empty(dying.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_seat_whose_socket_is_bound_but_has_not_pinged_for_longer_than_the_policy_says_is_not_dealt_in_and_watches_the_round()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var silent = await world.SitAsync(1002);
        var atTheLimit = await world.SitAsync(1003);
        await world.ReadyAsync(silent);
        await world.ReadyAsync(atTheLimit);

        // A hidden tab sends no ping (probe S2) — and still answers a snapshot with "ready" when "auto ready" is on.
        silent.Watch.LastPingAgo = TablePolicy.Default.AliveWithin + TimeSpan.FromMilliseconds(1);
        atTheLimit.Watch.LastPingAgo = TablePolicy.Default.AliveWithin;
        await world.ReadyAsync(owner);

        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal([1001L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal(0, world.Store.StackOf(1002));
        Assert.Empty(silent.Watch.Of(LowCardPays.Hand));
        Assert.Single(atTheLimit.Watch.Of(LowCardPays.Hand));

        // It is told what a seat that watches is told: "a round is on".
        Assert.Equal(3, (long)silent.Watch.Of(TableWire.Snapshot)[^1]["gS"]!);
    }

    [Fact]
    public async Task When_the_only_ready_seat_is_silent_the_owner_reads_that_nobody_is_ready_and_no_hold_is_sent()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var silent = await world.SitAsync(1002);
        await world.ReadyAsync(silent);
        silent.Watch.LastPingAgo = TimeSpan.FromSeconds(30);

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
        Assert.False(world.Table.Glance.InPlay);
    }

    [Fact]
    public async Task An_owner_whose_own_socket_is_silent_deals_nothing_however_its_start_arrived()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        // The one way a hidden page's "ready" can be a START: it was sent by a page that did not know yet that the table
        // had become its own (the client never auto-sends as the owner: TienLenFullScreenGameView.ts:1476).
        owner.Watch.LastPingAgo = TablePolicy.Default.AliveWithin + TimeSpan.FromSeconds(1);
        var (ownerHad, guestHad) = (owner.Watch.Frames.Count, guest.Watch.Frames.Count);
        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
        Assert.False(world.Table.Glance.InPlay);

        // The words, then the ready marks again — to the owner alone (review FC2-5). And, somebody being behind the
        // guest's seat, the table is the guest's from this very turn (review FC2-2: the ownership goes to a seat
        // somebody is behind): 203, a new snapshot, and no mark — a new owner is not "ready".
        Assert.Equal([TableWire.Error, TableWire.Ready, TableWire.OwnerChange, TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad));
        Assert.Equal([TableWire.OwnerChange, TableWire.Snapshot], guest.Watch.Commands.Skip(guestHad));
        Assert.Equal(guest.Uid, (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);

        // Alive again, the page is a guest's: it says ready, and the new owner's start deals.
        owner.Watch.Resume();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.Single(owner.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task An_owner_nobody_is_behind_reads_busy_and_the_marks_again_and_keeps_its_table_while_nobody_else_is_there()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        guest.Watch.LastPingAgo = TimeSpan.FromSeconds(30);
        owner.Watch.LastPingAgo = TimeSpan.FromSeconds(30);
        var (ownerHad, guestHad) = (owner.Watch.Frames.Count, guest.Watch.Frames.Count);

        await world.ReadyAsync(owner);

        // The start of an owner that is not there asks nothing of anybody else: the owner reads its words and the marks
        // as they stood. THEN the turn ends as every turn of a waiting table does, with the table's look at its seats
        // (the idle policy, step P6.4b): the guest is found silent, its mark goes, and both pages are told afresh.
        Assert.Equal([TableWire.Error, TableWire.Ready, TableWire.Snapshot], owner.Watch.Commands.Skip(ownerHad));
        Assert.Equal(guest.Uid, (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.DoesNotContain(owner.Watch.Of(TableWire.Snapshot)[^1]["ps"]!.AsArray(), row => (bool)row!["r"]!);
        Assert.Equal([TableWire.Snapshot], guest.Watch.Commands.Skip(guestHad));
        Assert.Empty(guest.Watch.Of(TableWire.OwnerChange));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
    }

    [Fact]
    public async Task A_start_with_too_few_seats_ready_and_alive_tells_the_owner_the_marks_that_stand_again()
    {
        // A game of three at least: one seat ready is not enough, and its mark is what brings the start button back.
        var game = new LowCardPays(new ToyFaults { RulesAs = rules => rules with { MinimumPlayers = 3 } });
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        var (ownerHad, guestHad, thirdHad) = (owner.Watch.Frames.Count, guest.Watch.Frames.Count, third.Watch.Frames.Count);

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.Equal([TableWire.Error, TableWire.Ready], owner.Watch.Commands.Skip(ownerHad));
        Assert.Equal(guest.Uid, (string)owner.Watch.Of(TableWire.Ready)[^1]["uid"]!);
        Assert.Equal((guestHad, thirdHad), (guest.Watch.Frames.Count, third.Watch.Frames.Count));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
    }

    // ---- (ii) When the hold is known applied: void before any card.

    [Fact]
    public async Task A_seat_that_lost_its_socket_while_the_hold_was_in_flight_is_not_dealt_the_round_is_voided_before_any_card_and_the_table_waits()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        var total = world.Store.Total;

        // The database is slow: the table stands in its hold. Meanwhile the guest's socket closes.
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        guest.Watch.Cancel();
        world.Table.Post(new BindingDetached(guest.Binding));
        world.Store.Gate.SetResult();
        world.Store.Gate = null;
        await turn;

        // The hold came back applied for a seat nobody is behind: ONE void, reason "not dealt", before any card.
        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.NotDealt), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001), world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal(total, world.Store.Total);
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));
        Assert.Equal([(1001L, TableWords.RoundNotDealt), (1002L, TableWords.RoundNotDealt)], world.Store.Notices);

        // The table waits again, nobody was put out, and the owner reads "busy".
        Assert.False(world.Table.Glance.Closed);
        Assert.False(world.Table.Glance.InPlay);
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Null(owner.LeaveWords);
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "voided: NotDealt"));
        Assert.Empty(world.Log.Errors);
        Assert.Equal([TableWire.Error, TableWire.Snapshot], owner.Watch.Commands.TakeLast(2));

        // The guest comes back and says ready: the next start deals, under a new round id.
        var back = await world.RejoinAsync(guest);
        await world.ReadyAsync(back);
        await world.ReadyAsync(owner);
        Assert.Equal(2, world.Store.Rounds.Count);
        Assert.Single(back.Watch.Of(LowCardPays.Hand));

        // The notice is read at the next LOBBY login - after this round, and any number of others, really played. It
        // must be true then (review FM2-1): it names no "round just now", and says whose money went back - that round's.
        Assert.All(world.Store.Notices, notice =>
        {
            Assert.DoesNotContain("vừa rồi", notice.Body, StringComparison.Ordinal);
            Assert.DoesNotContain("Tiền của bạn", notice.Body, StringComparison.Ordinal);
            Assert.Contains("Một ván trước đó chưa kịp chia bài", notice.Body, StringComparison.Ordinal);
            Assert.Contains("Khoản tiền giữ cho ván đó đã được hoàn lại đầy đủ", notice.Body, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task After_a_void_before_any_card_the_owner_reads_busy_and_the_marks_that_stand_and_nobody_else_is_told_a_mark_before_the_table_is_told_afresh()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var stays = await world.SitAsync(1002);
        var goes = await world.SitAsync(1003);
        await world.ReadyAsync(stays);
        await world.ReadyAsync(goes);
        var (ownerHad, staysHad) = (owner.Watch.Frames.Count, stays.Watch.Frames.Count);

        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        goes.Watch.Cancel();
        world.Table.Post(new BindingDetached(goes.Binding));
        world.Store.Gate.SetResult();
        world.Store.Gate = null;
        await turn;

        // The owner: the words, the mark of the seat that is still there (its start button comes back by it: probe
        // S11) — and then the table told afresh, for the mark that went. The seat that stays: only the fresh telling.
        Assert.Equal(VoidReason.NotDealt, world.Store.VoidReasonOf(world.Store.Rounds.Single()));
        Assert.Equal([TableWire.Error, TableWire.Ready, TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.Skip(ownerHad));
        Assert.All(owner.Watch.Of(TableWire.Ready).TakeLast(2), ready => Assert.Equal(stays.Uid, (string)ready["uid"]!));
        Assert.Equal([TableWire.Snapshot, TableWire.Ready], stays.Watch.Commands.Skip(staysHad));
    }

    [Fact]
    public async Task A_seat_that_fell_silent_while_the_hold_was_in_flight_is_not_dealt_either()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);

        // The hold needed a resend: by the time it is known, the guest's last ping is older than the policy allows.
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        guest.Watch.LastPingAgo = TablePolicy.Default.AliveWithin + TimeSpan.FromSeconds(3);
        world.Store.Gate.SetResult();
        world.Store.Gate = null;
        await turn;

        Assert.Equal(VoidReason.NotDealt, world.Store.VoidReasonOf(world.Store.Rounds.Single()));
        Assert.Equal(0, world.Store.StackOf(1002));
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));
        Assert.False(world.Table.Glance.InPlay);
    }

    [Fact]
    public async Task The_void_before_any_card_is_sent_again_until_it_is_known_and_only_an_applied_one_returns_the_table_to_waiting()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("void", Scripted.Unavailable, Scripted.UnknownApplied);
        world.Store.GateOnly = (what, _, _) => what == "hold";
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        guest.Watch.Cancel();
        world.Store.Gate.SetResult();

        Assert.Equal(2, await world.ThroughPausesAsync(turn));

        Assert.Equal(3, world.Store.Calls.Count(call => call.What == "void"));
        Assert.Equal(CardRoundStatus.Voided, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.False(world.Table.Glance.Closed);
        Assert.Equal([TableWords.Busy], owner.Errors);
    }

    [Theory]
    [InlineData(Scripted.Invalid, CardRoundStatus.Quarantined)]
    [InlineData(Scripted.Throws, CardRoundStatus.Playing)]
    [InlineData(Scripted.Conflict, CardRoundStatus.Playing)]
    public async Task A_void_before_any_card_that_is_not_applied_goes_down_the_rungs_the_table_closes_and_nobody_reads_refunded(Scripted failure, CardRoundStatus left)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        world.Store.Script("void", failure);
        world.Store.GateOnly = (what, _, _) => what == "hold";
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        guest.Watch.Cancel();
        world.Store.Gate.SetResult();
        await turn;

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(left, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Equal(TableWords.RoundUnderReview, owner.LeaveWords);
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.Equal((999_900, 100), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
    }
}
