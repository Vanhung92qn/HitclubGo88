using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The life of a table from the first seat to the round after next (docs/THIET-KE-P6.md §5.10), played with the frame's toy
/// games against the fake store: seats, the owner, readiness, the start, the hold before the deal, the round through the
/// game's seam, the settlement before the result, the result phase, who must leave after it.
/// </summary>
public sealed class TableActorLifeCycleTests
{
    private static readonly JsonSerializerOptionsHolder Json = new();

    [Fact]
    public async Task The_first_to_sit_owns_the_table_and_each_newcomer_gets_a_snapshot_while_the_others_are_told()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);

        var first = await world.SitAsync(1001, balance: 500_000);
        var second = await world.SitAsync(1002, balance: 300_000);

        // The newcomer's first frame is the table's snapshot, told as the answer to its join: what follows waits out the quiet.
        Assert.Equal([TableWire.Snapshot], second.Watch.Commands);
        Assert.Equal((0, TablePolicy.Default.SnapshotQuiet), second.Watch.Snapshots.Single());
        var snapshot = second.Watch.Of(TableWire.Snapshot).Single();
        Assert.Equal(
            """{"cmd":202,"b":100,"gS":1,"rmT":0,"aid":1,"Mu":4,"hpwd":false,"tfeg":3000,"ps":[{"uid":"1001","sit":0,"dn":"player1001","m":500000,"C":true,"a":"/rs/static/avatar/avatar_02.png","r":false},{"uid":"1002","sit":1,"dn":"player1002","m":300000,"C":false,"a":"/rs/static/avatar/avatar_03.png","r":false}]}""",
            Json.Text(snapshot));

        // The seat already there is told who sat down, as a row of that snapshot.
        Assert.Equal([TableWire.Snapshot, TableWire.SeatChange], first.Watch.Commands);
        Assert.Equal("""{"cmd":200,"t":1,"p":{"uid":"1002","sit":1,"dn":"player1002","m":300000,"C":false,"a":"/rs/static/avatar/avatar_03.png","r":false}}""", Json.Text(first.Watch.Of(TableWire.SeatChange).Single()));
        Assert.True((bool)first.Watch.Of(TableWire.Snapshot).Single()["ps"]![0]!["C"]!);

        // Every frame named the binding its socket was joined with — the gateway's recipient check has what it compares.
        Assert.All(first.Watch.Named, named => Assert.Same(first.Binding, named));
        Assert.All(second.Watch.Named, named => Assert.Same(second.Binding, named));
        Assert.Equal(2, world.Table.Glance.Free);
    }

    [Fact]
    public async Task Ready_is_told_to_the_whole_table_the_sender_included_and_said_again_it_is_echoed_to_its_sender_alone()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);

        await world.ReadyAsync(guest);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(guest);

        // The first changed the table: everybody is told, the sender included. The others changed nothing: every page
        // shows the mark already. Their sender reads its echo — a page counts itself in by its own echo — and nobody else
        // is told anything.
        Assert.Equal(["1002"], owner.Watch.Of(TableWire.Ready).Select(body => (string)body["uid"]!));
        Assert.Equal(["1002"], third.Watch.Of(TableWire.Ready).Select(body => (string)body["uid"]!));
        Assert.Equal(["1002", "1002", "1002"], guest.Watch.Of(TableWire.Ready).Select(body => (string)body["uid"]!));
    }

    [Fact]
    public async Task A_flood_of_ready_from_one_seat_over_two_sockets_tells_the_others_what_changed_and_no_more()
    {
        // The gateway's review (P6.3a): seventy "ready" of one seat, half of them from a second socket that took the
        // seat over, were seventy frames for the owner — whose watch holds sixty-four while it waits out a quiet.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var had = owner.Watch.Frames.Count;

        for (var said = 0; said < 36; said++)
        {
            await world.ReadyAsync(guest);
        }

        var second = await world.RejoinAsync(guest);
        for (var said = 0; said < 34; said++)
        {
            await world.ReadyAsync(second);
        }

        // The mark; the table told afresh when the mark went with its binding; the mark of the new binding.
        Assert.Equal([TableWire.Ready, TableWire.Snapshot, TableWire.Ready], owner.Watch.Commands.Skip(had));
        Assert.Equal(36, guest.Watch.Of(TableWire.Ready).Count);
        Assert.Equal(34, second.Watch.Of(TableWire.Ready).Count);
    }

    [Fact]
    public async Task The_owner_starts_and_the_hold_is_one_request_for_the_owner_and_every_ready_seat_before_any_card_is_told()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001, balance: 500_000);
        var ready = await world.SitAsync(1002, balance: 300_000);
        var watching = await world.SitAsync(1003, balance: 200_000);
        await world.ReadyAsync(ready);

        // The database is slow: the hold waits at the store's gate. Nothing of a deal exists meanwhile.
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.Empty(ready.Watch.Of(LowCardPays.Hand));
        Assert.True(world.Table.Glance.InPlay);

        world.Store.Gate.SetResult();
        await turn;

        // ONE hold: the round's id from the database's sequence, the game's hold for the seats dealt in, what the game
        // says the round is told, and the login of each seat's socket.
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal(world.Store.Rounds.Single(), hold.RoundId);
        Assert.Equal((world.Table.TableId, LowCardPays.Id, 100L, 100L, 0, 1, """{"round":1}"""), (hold.TableId, hold.GameId, hold.Stake, hold.Hold, hold.RakeBasisPoints, hold.RulesVersion, hold.Parameters));
        Assert.Equal(TableWorld.Host, hold.Host);
        Assert.Equal(
            [new HeldSeat(0, 1001, owner.Session.LoginId), new HeldSeat(1, 1002, ready.Session.LoginId)],
            hold.Seats);
        Assert.Equal((499_900, 100), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
        Assert.Equal((200_000, 0), (world.Store.MainOf(1003), world.Store.StackOf(1003)));

        // Each seat of the deal reads its own card and nobody else's; the seat that was not ready reads that a round is on.
        Assert.Equal(7, (long)owner.Watch.Of(LowCardPays.Hand).Single()["card"]!);
        Assert.Equal(3, (long)ready.Watch.Of(LowCardPays.Hand).Single()["card"]!);
        Assert.Empty(watching.Watch.Of(LowCardPays.Hand));
        var viewer = watching.Watch.Of(TableWire.Snapshot)[^1];
        Assert.Equal(3, (long)viewer["gS"]!);
        Assert.DoesNotContain("re", viewer.Select(pair => pair.Key));
        Assert.DoesNotContain("card", Json.Text(viewer), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_round_is_played_through_the_games_seam_settled_and_only_then_told_from_the_rows_the_settlement_wrote()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 500_000);
        var guest = await world.SitAsync(1002, balance: 300_000);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        var total = world.Store.Total;

        // A command that keeps the round's clock: everybody BUT the seat reads that it showed; the seat reads its own frame.
        await world.AdvanceAsync(TimeSpan.FromSeconds(6));
        await world.SayAsync(guest, LowCardPays.Show);
        Assert.Equal("1002", (string)owner.Watch.Of(LowCardPays.Shown).Single()["uid"]!);
        Assert.Empty(guest.Watch.Of(LowCardPays.Shown));
        Assert.Equal(3, (long)guest.Watch.Of(LowCardPays.YouShowed).Single()["card"]!);
        Assert.Empty(owner.Watch.Of(LowCardPays.YouShowed));

        // A refusal goes to the sender alone, and changes nothing.
        await world.SayAsync(guest, LowCardPays.Show);
        Assert.Equal([LowCardPays.AlreadyShown], guest.Errors);
        Assert.Empty(owner.Errors);

        // The clock was kept: it runs out ten seconds after the deal, not ten seconds after the command.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(3_900));
        Assert.Empty(owner.Watch.Of(LowCardPays.Result));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(100));

        // The settlement: every seat of the deal, its net, the turns the frame counted; and the result built from its rows.
        var settle = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal([new SeatSettlement(0, 100, 0, Turns: 0, MachineTurns: 0), new SeatSettlement(1, -100, 0, Turns: 1, MachineTurns: 0)], settle.Seats);
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(settle.RoundId));
        Assert.Equal(
            """{"cmd":905,"ps":[{"uid":"1001","m":500100,"mX":100,"card":7},{"uid":"1002","m":299900,"mX":-100,"card":3}]}""",
            Json.Text(owner.Watch.Of(LowCardPays.Result).Single()));
        Assert.Equal(Json.Text(owner.Watch.Of(LowCardPays.Result).Single()), Json.Text(guest.Watch.Of(LowCardPays.Result).Single()));
        Assert.Equal((500_100, 0, 299_900, 0), (world.Store.MainOf(1001), world.Store.StackOf(1001), world.Store.MainOf(1002), world.Store.StackOf(1002)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal(1, world.Meter.Sum("tables.rounds", "settled"));
    }

    [Fact]
    public async Task No_round_is_dealt_in_a_result_phase_and_what_was_said_in_it_is_told_when_it_ends()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        var told = owner.Watch.Frames.Count;

        // In the result phase "ready" is kept for the next round: its sender reads its own echo at once (its button goes),
        // nobody else is told yet, and the owner's start is refused — the pages still show the result.
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Equal(told + 1, owner.Watch.Frames.Count);
        Assert.Equal(["1002", "1002"], guest.Watch.Of(TableWire.Ready).Select(body => (string)body["uid"]!));
        Assert.Single(world.Store.Rounds);

        // The phase is the round's own (the first round of this table: four seconds), to the instant.
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1) - TimeSpan.FromMilliseconds(1));
        Assert.Single(owner.Watch.Of(TableWire.Ready));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, owner.Watch.Of(TableWire.Ready).Count);
        Assert.Equal(2, guest.Watch.Of(TableWire.Ready).Count);

        // And now the owner starts the second round: the table's memory came back to the game.
        await world.ReadyAsync(owner);
        Assert.Equal(2, world.Store.Rounds.Count);
        Assert.Equal("""{"round":2}""", ((HoldRequest)world.Store.Calls.Last(call => call.What == "hold").Request!).Parameters);
        await world.AdvanceAsync(LowCardPays.TableClock);
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.Busy, TableWords.Busy], owner.Errors);
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.ReadyAsync(owner);
        Assert.Equal([TableWords.Busy, TableWords.Busy, TableWords.NobodyReady], owner.Errors);
    }

    [Fact]
    public async Task The_owners_start_with_nobody_ready_is_refused_with_its_words_and_no_hold_is_sent()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        await world.SitAsync(1002);

        await world.ReadyAsync(owner);

        Assert.Equal([TableWords.NobodyReady], owner.Errors);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "hold");
        Assert.False(world.Table.Glance.InPlay);
    }

    [Fact]
    public async Task A_seat_the_machine_played_every_turn_of_leaves_when_the_result_phase_ends_and_reads_why()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var idle = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(idle);
        await world.ReadyAsync(third);
        await world.ReadyAsync(owner);

        // Two turns each: the owner and the third seat play theirs, the clock runs out on the second seat's both times.
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
            await world.AdvanceAsync(TakeTurns.Turn);
            await world.SayAsync(third, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        }

        var settle = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal(new SeatSettlement(1, -100, 0, Turns: 2, MachineTurns: 2), settle.Seats[1]);
        Assert.Equal(new SeatSettlement(0, 196, 4, Turns: 2, MachineTurns: 0), settle.Seats[0]);
        Assert.Equal(2, world.Meter.Sum("tables.machine.turns"));
        Assert.Null(idle.LeaveWords);

        await world.AdvanceAsync(TakeTurns.ResultPhase);

        // ONE leave frame, its words, after the binding is over; the row goes to the registry writer; the others are told.
        Assert.Equal(TableWords.PlayedNoMove, idle.LeaveWords);
        Assert.True(idle.Watch.Sealed);
        Assert.Equal(1, idle.Watch.Frames.Count(frame => (long)frame[0]! == TableWire.LeaveRoomResponse));
        Assert.Equal([new SeatKey(world.Table.TableId, 1, 1002)], world.Writes.SeatsEnded);
        Assert.Equal("1002", (string)owner.Watch.Of(TableWire.SeatChange)[^1]["p"]!["uid"]!);
        Assert.Equal(2L, (long)owner.Watch.Of(TableWire.SeatChange)[^1]["t"]!);
        Assert.Null(owner.LeaveWords);
        Assert.Null(third.LeaveWords);
    }

    [Fact]
    public async Task A_seat_that_cannot_cover_the_next_round_leaves_when_the_result_phase_ends_judged_on_what_the_settlement_wrote()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        // Sitting takes three stakes: the guest has exactly that, loses one, and cannot sit through another round.
        var owner = await world.SitAsync(1001, balance: 10_000);
        var guest = await world.SitAsync(1002, balance: 300);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        }

        Assert.Equal(200, world.Store.MainOf(1002));
        await world.AdvanceAsync(TakeTurns.ResultPhase);

        Assert.Equal(TableWords.CannotCoverNextRound, guest.LeaveWords);
        Assert.Null(owner.LeaveWords);
        Assert.Equal(1, world.Table.Glance.Free);
    }

    [Theory]
    [InlineData(400, null)]
    [InlineData(399, TableWords.CannotCoverNextRound)]
    public async Task A_seat_that_ends_a_round_with_exactly_what_the_next_one_holds_stays_and_one_coin_less_leaves(long balance, string? words)
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 10_000);
        var guest = await world.SitAsync(1002, balance);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        }

        // The guest lost one stake: it has 300 - exactly three stakes, what sitting takes - or 299.
        Assert.Equal(balance - 100, world.Store.MainOf(1002));
        await world.AdvanceAsync(TakeTurns.ResultPhase);

        Assert.Equal(words, guest.LeaveWords);
    }

    [Fact]
    public async Task A_seat_is_judged_on_what_its_settlement_wrote_a_winner_whose_balance_was_all_in_the_hold_stays()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 10_000);

        // Everything the guest has goes into the hold: between the hold and the settlement its main balance is 0.
        var guest = await world.SitAsync(1002, balance: 300);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        }

        Assert.Equal(398, world.Store.MainOf(1002));
        await world.AdvanceAsync(TakeTurns.ResultPhase);

        // Judged on the 398 the settlement wrote - not on the 0 the hold left: the seat stays.
        Assert.Null(guest.LeaveWords);
        Assert.Equal(0, world.Table.Glance.Free);
    }

    [Fact]
    public async Task News_of_the_bus_that_is_older_than_a_rounds_own_transactions_neither_puts_a_seats_number_back_nor_decides_who_leaves()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 10_000);
        var guest = await world.SitAsync(1002, balance: 400);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        }

        Assert.Equal(498, world.Store.MainOf(1002));

        // The news of the round's HOLD arrives now, in the result phase: main less the hold, one entry after the balance
        // the guest sat down with. The settlement's own news is lost on the bus. Both transactions told the table
        // themselves, and each is at least one entry further than what the table showed before it.
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(1002, Gold: 100, GoldSeq: 2, Safe: 0, SafeSeq: 0)));
        await world.DrainAsync();
        await world.AdvanceAsync(TakeTurns.ResultPhase);

        // The seat was not judged on 100 - it covers the next round - and still shows what its settlement wrote.
        Assert.Null(guest.LeaveWords);
        var back = await world.RejoinAsync(guest);
        Assert.Equal([9_900L, 498L], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (long)row!["m"]!));

        // News that is truly newer still gets in.
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(1002, Gold: 777, GoldSeq: 4, Safe: 0, SafeSeq: 0)));
        await world.DrainAsync();
        var again = await world.RejoinAsync(back);
        Assert.Equal(777, (long)again.Watch.Of(TableWire.Snapshot).Single()["ps"]![1]!["m"]!);
    }

    [Fact]
    public async Task A_seat_that_lost_exactly_its_hold_is_one_entry_further_and_no_more_so_the_next_news_of_its_balance_is_shown()
    {
        // The toy game's loser pays its whole hold, every round: its settlement posts NOTHING on its main account (the
        // contract's words on SettledSeat), so that account's history is where the hold left it (review FM2-7).
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 10_000);
        var guest = await world.SitAsync(1002, balance: 10_000);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.AdvanceAsync(LowCardPays.TableClock);
        var (loser, winner) = world.Store.MainOf(1001) < world.Store.MainOf(1002) ? (owner, guest) : (guest, owner);
        Assert.Equal((9_900, 10_100), (world.Store.MainOf(loser.Session.PlayerId), world.Store.MainOf(winner.Session.PlayerId)));

        // Both sat down at entry 1 of their accounts; the hold was entry 2 of each. The loser's account has had no entry
        // since: its player moves money in from the safe, which is entry 3 — and the news of it must be shown. The
        // winner's settlement WAS entry 3 of its account: news that calls itself entry 3 there is the round's own, and old.
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(loser.Session.PlayerId, Gold: 5_009_900, GoldSeq: 3, Safe: 0, SafeSeq: 0)));
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(winner.Session.PlayerId, Gold: 1, GoldSeq: 3, Safe: 0, SafeSeq: 0)));
        await world.DrainAsync();

        var back = await world.RejoinAsync(loser);
        var shown = back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().ToDictionary(row => (string)row!["uid"]!, row => (long)row!["m"]!);
        Assert.Equal((5_009_900, 10_100), (shown[loser.Uid], shown[winner.Uid]));
    }

    [Fact]
    public async Task News_that_is_newer_than_the_settlement_changes_what_a_seat_shows_and_still_does_not_decide_who_leaves()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001, balance: 10_000);
        var guest = await world.SitAsync(1002, balance: 400);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        for (var turn = 0; turn < TakeTurns.TurnsEach; turn++)
        {
            await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 1 });
            await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        }

        Assert.Equal(498, world.Store.MainOf(1002));

        // News that IS newer arrives in the result phase and says less than the next round holds (300): the player's
        // money moved elsewhere — or the news is simply wrong. The seat shows it...
        world.Table.TryPost(new BalanceSeen(new PlayerBalances(1002, Gold: 100, GoldSeq: 99, Safe: 0, SafeSeq: 0)));
        await world.DrainAsync();
        await world.AdvanceAsync(TakeTurns.ResultPhase);

        // ...and is not sent away for it: the end of a result phase judges a seat on the balance ITS SETTLEMENT wrote
        // (498, kept apart), never on what it shows. For money that moved since, the next round's hold decides, under
        // its lock (review FM-6).
        Assert.Null(guest.LeaveWords);
        var back = await world.RejoinAsync(guest);
        Assert.Equal([9_900L, 100L], back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Select(row => (long)row!["m"]!));
        await world.PastQuietAsync();
        await world.ReadyAsync(back);
        await world.ReadyAsync(owner);
        Assert.Equal(2, world.Store.Rounds.Count);
        Assert.Equal(198, world.Store.MainOf(1002));
    }

    [Fact]
    public async Task What_a_seat_shows_is_what_its_player_owns_at_the_table_and_does_not_jump_at_the_deal()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 1_000, seats: 2);
        var owner = await world.SitAsync(1001, balance: 500_000);
        var guest = await world.SitAsync(1002, balance: 300_000);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Equal(497_000, world.Store.MainOf(1001));

        // In mid-round the main balance is lower by the hold; the seat still shows main + hold.
        var back = await world.RejoinAsync(guest);
        var rows = back.Watch.Of(TableWire.Snapshot).Single()["ps"]!.AsArray();
        Assert.Equal([500_000L, 300_000L], rows.Select(row => (long)row!["m"]!));
    }

    /// <summary>The text of a decoded body, keys in their order: what a test compares a frame with.</summary>
    private sealed class JsonSerializerOptionsHolder
    {
        private readonly System.Text.Json.JsonSerializerOptions _options = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public string Text(JsonNode node) => node.ToJsonString(_options);
    }
}
