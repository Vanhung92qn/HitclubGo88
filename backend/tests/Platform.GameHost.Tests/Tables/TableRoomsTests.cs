using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The tables of a host as a socket's work loop reaches them (<see cref="TableRooms"/>, <see cref="TableDirectory"/>;
/// docs/THIET-KE-P6.md §5.8, §5.9, §5.12): matchmaking by pool, the seat added database first under a reservation, the
/// join back, the leave, the garbage row — with every table's own loop running, as a host runs them.
/// </summary>
public sealed class TableRoomsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Body(long command, params (string Key, long Value)[] values)
    {
        var body = new JsonObject { ["cmd"] = command };
        foreach (var (key, value) in values)
        {
            body[key] = value;
        }

        return (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
    }

    // ---- Joining a pool.

    [Fact]
    public async Task A_join_into_a_pool_nobody_sits_in_opens_a_table_writes_the_seat_first_and_answers_with_the_tables_own_id()
    {
        await using var host = await Host.StartAsync();

        var joined = await host.JoinAsync(1001);

        var table = host.Directory.Find(joined.Binding.TableId)!;
        Assert.InRange(joined.Binding.TableId, 1, TableWire.FirstPoolNumber - 1);
        Assert.Equal((0, 1001L), (joined.Binding.Seat, joined.Binding.PlayerId));
        Assert.Equal((LowCardPays.Id, 100L, 4), (table.GameId, table.Stake, table.Places));
        Assert.True(host.Store.TableIsOpen(table.TableId));
        Assert.True(host.Store.HasOpenSeat(1001));

        // The row before the seat: the registry was asked to seat BEFORE the table made the seat real (and told anybody).
        Assert.Equal(["standing", "open table", "seat"], host.Store.Calls.Select(call => call.What).Where(what => what != "ids"));
        Assert.Equal([TableWire.Snapshot], joined.Watch.Commands);
        Assert.True(joined.Commands.Commands.ContainsKey(TableWire.Ready) && joined.Commands.Commands.ContainsKey(LowCardPays.Show));
        Assert.Equal(QueueClass.Ordered, joined.Commands.Commands[LowCardPays.Show].Queue);
        Assert.Equal(1, host.Meter.Sum("tables.joins", "joined"));
    }

    [Fact]
    public async Task Two_joins_of_one_pool_at_the_same_instant_sit_at_the_ONE_table_the_first_of_them_opens()
    {
        // Found by the load generator (P6.8): two players tap the same tile together. Neither finds a table; the first
        // opens one — and the second, matched while that table's row is still being written, sits at it rather than
        // opening its own: each would wait alone at an empty table for the same stake (§5.8: a new table only when the
        // pool has none with a place).
        await using var host = await Host.StartAsync();
        host.Store.OpenGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = host.TryJoinAsync(1001);
        var second = host.TryJoinAsync(1002);
        host.Store.OpenGate.SetResult();

        var (a, b) = (Assert.IsType<RoomJoin.Joined>((await first).Join), Assert.IsType<RoomJoin.Joined>((await second).Join));
        Assert.Equal(a.Binding.TableId, b.Binding.TableId);
        Assert.Equal([0, 1], new[] { a.Binding.Seat, b.Binding.Seat }.Order());
        Assert.Single(host.Store.Calls, call => call.What == "open table");
        await host.AssertBookAgreesWithMemoryAsync();
    }

    [Fact]
    public async Task Joins_of_one_pool_that_wait_for_the_same_opening_share_its_answer_a_table_that_could_not_be_opened_is_busy_for_all_of_them()
    {
        // One write of a table for every join waiting on it: a database that does not answer is asked once, not once a
        // join in a row — each waiting its turn behind the others' timeouts.
        await using var host = await Host.StartAsync();
        host.Store.OpenGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Store.NextOpening = new TableOpening.Unavailable();
        var joins = new[] { host.TryJoinAsync(1001), host.TryJoinAsync(1002), host.TryJoinAsync(1003) };
        host.Store.OpenGate.SetResult();

        foreach (var join in joins)
        {
            Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await join).Join).Words);
        }

        Assert.Single(host.Store.Calls, call => call.What == "open table");
        Assert.Equal(0, host.Directory.Count);

        // The next tap opens a table as ever: nothing of the failed opening is left behind.
        host.Store.OpenGate = null;
        Assert.Equal(0, (await host.JoinAsync(1004)).Binding.Seat);
    }

    [Theory]
    [InlineData(4, 18)]
    [InlineData(2, 9)]
    public async Task A_herd_of_joins_of_one_pool_released_at_once_fills_new_tables_one_after_another_and_nobody_reads_busy(int seats, int herd)
    {
        // Found on staging by the card-table load (100 of 200 seated players read "busy"): players re-tap together after a
        // restart or a colour switch, and nothing paces them. A table that the joins coming with this one filled is no
        // limit (§5.8: "không có thì mở bàn mới") — the join goes on to a new table, never to "busy".
        await using var host = await Host.StartAsync();
        host.Store.OpenGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var joins = Enumerable.Range(0, herd).Select(n => host.TryJoinAsync(2001 + n, seats: seats)).ToList();
        host.Store.OpenGate.SetResult();

        var joined = new List<RoomJoin.Joined>();
        foreach (var join in joins)
        {
            joined.Add(Assert.IsType<RoomJoin.Joined>((await join).Join));
        }

        // ⌈herd / seats⌉ tables, every one full but the last: one opening a table.
        var sizes = joined.GroupBy(one => one.Binding.TableId).Select(table => table.Count()).OrderDescending().ToList();
        Assert.Equal((herd + seats - 1) / seats, sizes.Count);
        Assert.All(sizes.SkipLast(1), size => Assert.Equal(seats, size));
        Assert.Equal(sizes.Count, host.Store.Calls.Count(call => call.What == "open table"));
        await host.AssertBookAgreesWithMemoryAsync();
    }

    [Fact]
    public async Task A_join_is_matched_to_a_waiting_table_first_the_fullest_then_to_a_table_in_play_with_a_place_and_only_then_to_a_new_one()
    {
        await using var host = await Host.StartAsync();
        var a = await host.JoinAsync(1001);
        var b = await host.JoinAsync(1002, createNew: true);
        Assert.NotEqual(a.Binding.TableId, b.Binding.TableId);

        // Two waiting tables with one seat each: the lower id; then the fuller one, until it is full.
        var c = await host.JoinAsync(1003);
        var d = await host.JoinAsync(1004);
        var e = await host.JoinAsync(1005);
        Assert.Equal([a.Binding.TableId, a.Binding.TableId, a.Binding.TableId], [c.Binding.TableId, d.Binding.TableId, e.Binding.TableId]);
        Assert.Equal([1, 2, 3], [c.Binding.Seat, d.Binding.Seat, e.Binding.Seat]);

        // The first is full: the other waiting table.
        var f = await host.JoinAsync(1006);
        Assert.Equal(b.Binding.TableId, f.Binding.TableId);

        // No waiting table has a place; a round is on at the second: the newcomer sits there and watches.
        host.Rooms.Command(f.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(b.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Single(f.Watch.Of(LowCardPays.Hand));
        var g = await host.JoinAsync(1007);
        Assert.Equal(b.Binding.TableId, g.Binding.TableId);
        Assert.Equal(3, (long)g.Watch.Of(TableWire.Snapshot).Single()["gS"]!);

        // A waiting table with a place comes BEFORE the table in play, fuller though that one is: whoever sits at a
        // waiting table can be dealt in to its next round at once.
        var w = await host.JoinAsync(1008, createNew: true);
        var x = await host.JoinAsync(1009);
        var y = await host.JoinAsync(1010);
        var z = await host.JoinAsync(1011);
        Assert.Equal([w.Binding.TableId, w.Binding.TableId, w.Binding.TableId], [x.Binding.TableId, y.Binding.TableId, z.Binding.TableId]);

        // No waiting table has a place again: the last place of the table in play.
        var h = await host.JoinAsync(1012);
        Assert.Equal(b.Binding.TableId, h.Binding.TableId);

        // Every table is full: a new one.
        var i = await host.JoinAsync(1013);
        Assert.DoesNotContain(i.Binding.TableId, new[] { a.Binding.TableId, b.Binding.TableId, w.Binding.TableId });
        Assert.Equal(4, host.Directory.Count);
    }

    [Fact]
    public async Task A_host_at_its_limit_of_tables_opens_no_more_and_the_join_reads_busy()
    {
        await using var host = await Host.StartAsync(mostTables: 1);
        await host.JoinAsync(1001);

        var refused = await host.TryJoinAsync(1002, createNew: true);

        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(refused.Join).Words);
        Assert.Single(host.Store.Calls, call => call.What == "open table");
        Assert.Equal(1, host.Directory.Count);
    }

    public static TheoryData<string, string, bool> SeatingAnswers => new()
    {
        { nameof(Seating.SeatedElsewhere), TableWords.SeatedElsewhere, false },
        { nameof(Seating.TableNotOpen), TableWords.Busy, false },
        { nameof(Seating.Unavailable), TableWords.Busy, false },
        { nameof(Seating.Unknown), TableWords.Busy, true },
    };

    [Theory]
    [MemberData(nameof(SeatingAnswers))]
    public async Task Every_answer_of_the_registry_but_seated_gives_the_reservation_back_and_refuses_the_join_with_words(string answer, string words, bool rowMayExist)
    {
        await using var host = await Host.StartAsync();
        var first = await host.JoinAsync(1001);
        var table = host.Directory.Find(first.Binding.TableId)!;
        host.Store.NextSeating = answer switch
        {
            nameof(Seating.SeatedElsewhere) => new Seating.SeatedElsewhere(),
            nameof(Seating.TableNotOpen) => new Seating.TableNotOpen(),
            nameof(Seating.Unavailable) => new Seating.Unavailable(),
            _ => new Seating.Unknown(),
        };

        var refused = await host.TryJoinAsync(1002);

        Assert.Equal(words, Assert.IsType<RoomJoin.Refused>(refused.Join).Words);
        await host.QuietAsync();
        Assert.Equal(3, table.Glance.Free);
        Assert.False(table.Glance.Holds(1002));
        Assert.Empty(refused.Watch.Frames);
        Assert.Empty(first.Watch.Of(TableWire.SeatChange));

        // A row that may exist without a seat is handed to the registry writer to LOOK for: nobody stays shut out by it.
        // (The writer looked when it was told, and is asked again here: the reservation may still have stood then.)
        Assert.Equal(rowMayExist ? [new SeatKey(table.TableId, 1, 1002)] : [], host.Writes.LookedFor);
        Assert.Empty(host.Writes.RowsEnded);
        await host.Writes.LookAsync();
        Assert.Empty(host.Writes.LooksPending);
        Assert.Equal(rowMayExist ? 1 : 0, host.Writes.RowsFound.Count);
        Assert.False(host.Store.HasOpenSeat(1002));
        Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1002)).Join);
    }

    [Theory]
    [InlineData(nameof(TableOpening.Unavailable))]
    [InlineData(nameof(TableOpening.Fenced))]
    [InlineData(nameof(TableOpening.Unknown))]
    public async Task A_table_that_could_not_be_opened_refuses_the_join_with_busy(string answer)
    {
        await using var host = await Host.StartAsync();
        host.Store.NextOpening = answer switch
        {
            nameof(TableOpening.Unavailable) => new TableOpening.Unavailable(),
            nameof(TableOpening.Fenced) => new TableOpening.Fenced(),
            _ => new TableOpening.Unknown(),
        };

        var refused = await host.TryJoinAsync(1001);

        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(refused.Join).Words);
        Assert.Equal(0, host.Directory.Count);
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "seat");
    }

    [Fact]
    public async Task A_join_is_refused_early_and_with_its_words_for_a_balance_below_the_tables_minimum_stranded_table_money_a_seat_elsewhere_or_a_database_that_is_away()
    {
        await using var host = await Host.StartAsync();

        // Sitting at a table of four of the card toy takes three stakes (what a seat can lose there). Read, not decided: the hold decides.
        var poor = await host.TryJoinAsync(1001, balance: 299);
        Assert.Equal("Bạn cần tối thiểu 300 để vào bàn mức cược 100.", Assert.IsType<RoomJoin.Refused>(poor.Join).Words);
        var rich = await host.TryJoinAsync(1002, balance: 1_234_567, stakeIndex: 1);
        Assert.IsType<RoomJoin.Joined>(rich.Join);
        Assert.Equal("Bạn cần tối thiểu 1.500 để vào bàn mức cược 500.", TableWords.NeedsAtLeast(1_500, 500));

        // Table money that no round of an open table holds: refused, and a line says so — a WARNING, at every tap: a
        // round in doubt leaves this for the length of the resolver's grace, and has its own error line (review FM2-6).
        host.Store.Fund(1003, main: 10_000, stack: 700);
        var stranded = await host.TryJoinAsync(1003, fund: false);
        Assert.Equal(TableWords.StrandedStack, Assert.IsType<RoomJoin.Refused>(stranded.Join).Words);
        Assert.Contains(host.Log.Lines, line => line.Level == Microsoft.Extensions.Logging.LogLevel.Warning && line.Line.Contains("1003", StringComparison.Ordinal) && line.Line.Contains("700", StringComparison.Ordinal));
        Assert.Empty(host.Log.Errors);

        // A seat this very host holds for the player (another tab sits there): "elsewhere".
        var again = await host.TryJoinAsync(1002, fund: false);
        Assert.Equal(TableWords.SeatedElsewhere, Assert.IsType<RoomJoin.Refused>(again.Join).Words);

        host.Store.RegistryUnavailable = true;
        var away = await host.TryJoinAsync(1004);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(away.Join).Words);
        Assert.Equal(4, host.Meter.Sum("tables.joins", "refused"));
    }

    [Fact]
    public async Task A_seat_row_of_this_host_that_no_memory_holds_is_garbage_ended_in_the_askers_own_turn_and_the_player_sits_down()
    {
        await using var host = await Host.StartAsync();
        var other = await host.JoinAsync(1001);

        // A death between the row and its confirmation left this: a row at a table of this host, and no seat in memory.
        host.Store.Fund(1002, 10_000);
        var garbage = host.Store.LeaveRow(new SeatKey(other.Binding.TableId, 3, 1002));

        var joined = await host.TryJoinAsync(1002, fund: false);

        var seat = Assert.IsType<RoomJoin.Joined>(joined.Join);
        Assert.Equal(1, seat.Binding.Seat);
        Assert.Contains(host.Store.Calls, call => call.What == "end seat" && (long)call.Request! == garbage);
    }

    [Theory]
    [InlineData(TableWire.FirstPoolNumber + 9_000_000)]
    [InlineData(2_147_483_648)]
    [InlineData(TableWire.FirstPoolNumber)]
    public async Task A_pool_number_that_names_no_pool_this_host_serves_is_refused_with_its_words_and_nothing_is_read(long poolNumber)
    {
        await using var host = await Host.StartAsync();
        host.Store.Fund(1001, 10_000);
        var watch = new RecordingWatch();

        var join = await host.Rooms.JoinAsync(new RoomJoinRequest(new Session(1001, 1, "u", "p"), poolNumber, watch), Ct);

        Assert.Equal(TableWords.StakeNotOpen, Assert.IsType<RoomJoin.Refused>(join).Words);
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "standing");

        // A stake the game does not list, a size it does not serve.
        foreach (var number in new[] { new PoolNumber(LowCardPays.Id, 2, 4, false), new PoolNumber(LowCardPays.Id, 0, 3, false) })
        {
            join = await host.Rooms.JoinAsync(new RoomJoinRequest(new Session(1001, 1, "u", "p"), number.Encode(), watch), Ct);
            Assert.Equal(TableWords.StakeNotOpen, Assert.IsType<RoomJoin.Refused>(join).Words);
        }
    }

    // ---- Joining back.

    [Fact]
    public async Task A_join_by_a_tables_own_id_takes_the_seat_over_for_a_player_who_has_one_and_is_ended_by_closing_the_socket_for_anybody_else()
    {
        await using var host = await Host.StartAsync();
        var first = await host.JoinAsync(1001);
        var tableId = first.Binding.TableId;

        var back = await host.JoinBackAsync(first.Session with { LoginId = 77 }, tableId);

        var joined = Assert.IsType<RoomJoin.Joined>(back.Join);
        Assert.NotSame(first.Binding, joined.Binding);
        Assert.True(first.Watch.Cancelled);
        Assert.Equal([TableWire.Snapshot], back.Watch.Commands);

        // Somebody who has no seat there, and a table nobody has: never a refusal — the page may be AT a table, where the
        // answer to a JoinRoom is not read at all.
        host.Store.Fund(1002, 10_000);
        Assert.IsType<RoomJoin.Close>((await host.JoinBackAsync(new Session(1002, 5, "u", "p"), tableId)).Join);
        Assert.IsType<RoomJoin.Close>((await host.JoinBackAsync(first.Session, tableId + 1_000)).Join);
        Assert.Equal(2, host.Meter.Sum("tables.joins", "closed"));
        Assert.False(joined.Binding == first.Binding);
    }

    [Fact]
    public async Task While_a_table_waits_for_its_hold_whoever_wants_in_waits_five_seconds_and_no_longer_and_a_join_given_up_is_never_applied_afterwards()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // The database is slow: the table stands in its hold.
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();

        // The guest's page reloads and joins back; somebody new asks for a place; the guest's old tab asks to leave.
        var asleep = host.Time.Asleep;
        var back = host.JoinBackAsync(guest.Session with { LoginId = 78 }, table.TableId);
        var newcomer = host.TryJoinAsync(1003);
        var leave = host.Rooms.LeaveAsync(new RoomLeaveRequest(owner.Session, owner.Binding, table.TableId), Ct).AsTask();
        await host.Time.AsleepAsync(asleep + 3, describe: () => "The three asks never waited for the table.");
        Assert.False(back.IsCompleted || newcomer.IsCompleted || leave.IsCompleted);

        host.Time.Advance(TablePolicy.Default.AskPatience);

        // The join back and the leave: the socket is closed (it comes again). The join into the pool: "busy".
        Assert.IsType<RoomJoin.Close>((await back).Join);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await newcomer).Join).Words);
        Assert.Equal(RoomLeave.Close, await leave);

        // A leave that got no answer ends with the owner's SOCKET CLOSED (RoomLeave.Close): the gateway kills its watch and
        // tells the table, which hears of it only after the hold, from its inner lane.
        owner.Watch.Refuses = true;
        host.Rooms.Detached(owner.Binding);

        // The hold ends, applied - for a seat nobody is behind any more: the round is voided BEFORE ANY CARD, every hold is
        // back, the table waits (review FM-2: such a seat was dealt in, and paid for a round its page never drew). What
        // was given up is NOT applied: the guest's first socket is still the one bound, the owner still has its seat,
        // nobody new sits.
        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        await host.QuietAsync();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.NotDealt), (host.Store.StatusOf(host.Store.Rounds.Single()), host.Store.VoidReasonOf(host.Store.Rounds.Single())));
        Assert.Equal((0, 0), (host.Store.StackOf(1001), host.Store.StackOf(1002)));
        Assert.Empty(guest.Watch.Of(LowCardPays.Hand));
        Assert.Empty(owner.Watch.Of(LowCardPays.Hand));
        Assert.False(guest.Watch.Cancelled);
        Assert.Equal(2, table.Glance.Free);
        Assert.False(table.Glance.Holds(1003));
        Assert.True(table.Glance.Holds(1001));
    }

    [Fact]
    public async Task A_sender_whose_share_of_a_tables_lane_is_full_pays_for_it_alone_its_leave_and_its_join_back_end_with_its_socket_closed()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var third = await host.JoinAsync(1003);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();

        // The table stands in its hold; the guest floods it (a budget that failed): its share of the lane fills, no more.
        for (var sent = 0; sent < 500; sent++)
        {
            host.Rooms.Command(guest.Binding, LowCardPays.Show, Body(LowCardPays.Show));
        }

        Assert.Equal(TableMailbox.PlayerShare, table.Waiting);
        Assert.Equal(500 - TableMailbox.PlayerShare, host.Meter.Sum("tables.mailbox.dropped"));

        // Its own leave and its own join back find no room in the lane: the socket is closed at once — never a refusal the
        // client would misread. Nobody waited five seconds for that.
        Assert.Equal(RoomLeave.Close, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, guest.Binding, table.TableId), Ct));
        Assert.IsType<RoomJoin.Close>((await host.JoinBackAsync(guest.Session, table.TableId)).Join);

        // Somebody else's message still gets in — and is handled once the hold has ended.
        var leave = host.Rooms.LeaveAsync(new RoomLeaveRequest(third.Session, third.Binding, table.TableId), Ct).AsTask();
        Assert.False(leave.IsCompleted);
        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        Assert.Equal(RoomLeave.Left, await leave);
        await host.QuietAsync();
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.Single(guest.Watch.Of(LowCardPays.YouShowed));
    }

    // ---- The seat book under faults (check V35): the REAL registry writer, its passes taken by hand on the test's clock.

    [Fact]
    public async Task While_the_seat_book_is_away_a_round_plays_on_and_settles_a_seat_given_up_stays_open_there_and_is_ended_when_it_is_back()
    {
        await using var host = await Host.StartAsync(realWriter: true);
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var watching = await host.JoinAsync(1003);
        var tableId = owner.Binding.TableId;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.Empty(watching.Watch.Of(LowCardPays.Hand));
        await host.AssertBookAgreesWithMemoryAsync();
        var round = host.Store.Rounds.Single();

        // From now no statement of the seat registry gets an answer (a round's money is another door of the store). The
        // seat that only watches leaves: gone from memory and answered at once — its row, handed to the writer, stays open.
        host.Store.RegistryUnavailable = true;
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(watching.Session, watching.Binding, tableId), Ct));
        Assert.False(host.Rooms.IsSeatedAt(1003, tableId));

        // The round waits for none of it: a move is taken and told while the writer sends its statement again and again...
        host.Rooms.Command(guest.Binding, LowCardPays.Show, Body(LowCardPays.Show));
        var away = TimeSpan.Zero;
        while (away < TimeSpan.FromSeconds(5))
        {
            var again = Host.Paused(await host.WriteAsync());
            host.Advance(again);
            away += again;
        }

        Assert.Single(guest.Watch.Of(LowCardPays.YouShowed));
        Assert.Single(owner.Watch.Of(LowCardPays.Shown));
        host.Rooms.Command(owner.Binding, LowCardPays.Show, Body(LowCardPays.Show));
        await host.QuietAsync();
        Assert.Single(owner.Watch.Of(LowCardPays.YouShowed));
        Assert.Single(guest.Watch.Of(LowCardPays.Shown));

        // ...and twenty seconds of it see the round's clock run out, the round SETTLED and told, and the table waiting again.
        while (away < TimeSpan.FromSeconds(20))
        {
            var again = Host.Paused(await host.WriteAsync());
            host.Advance(again);
            away += again;
        }

        await host.QuietAsync();
        Assert.Equal(CardRoundStatus.Settled, host.Store.StatusOf(round));
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        Assert.False(host.Directory.Find(tableId)!.Glance.InPlay);

        // Meanwhile the row is open, the statement still the writer's first — and nobody sits down anywhere: a standing
        // cannot be read.
        Assert.True(host.Store.HasOpenSeat(1003));
        Assert.Equal(1, host.Writer!.Queued);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1003, fund: false, createNew: true)).Join).Words);

        // The seat registry answers again: within the longest pause of the writer the row is ended, the book says what
        // memory says, and the player sits down at another table.
        host.Store.RegistryUnavailable = false;
        await host.WrittenWithinAsync(TablePolicy.Default.RegistryRetryMost);
        Assert.False(host.Store.HasOpenSeat(1003));
        await host.AssertBookAgreesWithMemoryAsync();
        var elsewhere = await host.JoinAsync(1003, createNew: true);
        Assert.NotEqual(tableId, elsewhere.Binding.TableId);
        await host.AssertBookAgreesWithMemoryAsync();
        Assert.Empty(host.Log.Errors);
    }

    [Theory]
    [InlineData("open table")]
    [InlineData("seat")]
    [InlineData("seat, applied and its answer lost")]
    [InlineData("end seat")]
    [InlineData("close table")]
    public async Task A_fault_at_any_one_statement_of_the_seat_book_leaves_the_book_and_memory_agreeing_within_a_bound_and_everybody_free_to_sit(string failing)
    {
        await using var host = await Host.StartAsync(realWriter: true);
        var owner = await host.JoinAsync(1001);
        var tableId = owner.Binding.TableId;

        // Player 1002 comes and goes, and the table's last seat goes after it: every statement of the protocol runs —
        // a table opened, a seat written, a seat ended, a table closed — and ONE of them fails once.
        if (failing == "seat, applied and its answer lost")
        {
            host.Store.NextSeating = new Seating.Unknown();
        }
        else
        {
            host.Store.RegistryFails(failing);
        }

        var coming = await host.TryJoinAsync(1002, createNew: failing == "open table");
        if (coming.Join is RoomJoin.Joined joined)
        {
            Assert.True(failing is "end seat" or "close table", $"A join sat down although \"{failing}\" failed.");
            Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(coming.Session, joined.Binding, joined.Binding.TableId), Ct));
        }
        else
        {
            // The join read "busy", and nothing of it stays in memory.
            Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(coming.Join).Words);
            await host.QuietAsync();
            Assert.False(host.Rooms.IsSeatedAt(1002, tableId));
        }

        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(owner.Session, owner.Binding, tableId), Ct));

        // Within a bound known beforehand — the first pause of a statement that is sent again — the writer is done, and
        // the book says what memory says: nobody sits anywhere, no table is open.
        await host.WrittenWithinAsync(TablePolicy.Default.RegistryRetryFirst);
        await host.AssertBookAgreesWithMemoryAsync();
        Assert.Equal(0, host.Store.OpenSeats);
        Assert.Equal((0, 0), (host.Writer!.Queued, host.Writer.Looking));

        // And both players sit down again, wherever they ask.
        Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1002, createNew: true)).Join);
        Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1001, createNew: true)).Join);
        await host.AssertBookAgreesWithMemoryAsync();
        Assert.Empty(host.Log.Errors);
    }

    [Fact]
    public async Task A_join_whose_socket_dies_between_its_insert_and_its_confirmation_leaves_a_row_the_writer_ends_and_its_player_free_to_sit()
    {
        await using var host = await Host.StartAsync(realWriter: true);
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // A third player's place is reserved and its INSERT on the way — slow — when the owner starts: the table stands
        // in its hold, and takes nothing from its lane until the ledger answers.
        host.Store.SeatGate = new TaskCompletionSource();
        using var socket = new CancellationTokenSource();
        var joining = host.TryJoinAsync(1003, socket: socket.Token);
        await host.Store.SeatArrived.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();

        // The row COMMITS; its confirmation waits in that lane — and the socket that asked is gone.
        host.Store.SeatGate.SetResult();
        host.Store.SeatGate = null;
        await StagedClock.InRealTimeAsync(() => host.Store.HasOpenSeat(1003), () => "The seat's row was never written.");
        await socket.CancelAsync();
        Assert.IsType<RoomJoin.Refused>((await joining).Join);

        // The row is nobody's seat: the join handed it over by its id, and the writer ends it — while the table still
        // stands in its hold: the writer asks no table for anything.
        Assert.Equal(1, host.Writer!.Queued);
        Assert.Null(await host.Writer.WorkAsync(Ct));
        Assert.False(host.Store.HasOpenSeat(1003));

        // The hold is answered: the round is dealt to its two seats, and the confirmation nobody waits for makes no seat.
        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        await host.QuietAsync();
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.DoesNotContain(1003L, table.Glance.Seated);

        // The player sits down elsewhere at once; and the place kept for it here is free again when its reservation runs out.
        var elsewhere = await host.JoinAsync(1003, createNew: true);
        Assert.NotEqual(table.TableId, elsewhere.Binding.TableId);
        host.Advance(TablePolicy.Default.Reservation);
        await host.QuietAsync();
        Assert.False(table.Glance.Holds(1003));
        await host.AssertBookAgreesWithMemoryAsync();
        Assert.Empty(host.Log.Errors);
    }

    [Fact]
    public async Task A_row_between_its_insert_and_its_confirmation_is_held_by_its_reservation_no_login_and_no_second_join_of_its_player_ends_it()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // One tab of player 1003: its place reserved, its row COMMITTED, its confirmation waiting behind the table's hold.
        host.Store.SeatGate = new TaskCompletionSource();
        var joining = host.TryJoinAsync(1003);
        await host.Store.SeatArrived.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();
        host.Store.SeatGate.SetResult();
        host.Store.SeatGate = null;
        var key = new SeatKey(table.TableId, 2, 1003);
        await StagedClock.InRealTimeAsync(() => host.Store.OpenRowOf(key) is not null, () => "The seat's row was never written.");
        var row = host.Store.OpenRowOf(key)!.Value;
        Assert.False(joining.IsCompleted);

        // Another tab of that player logs in: it is sent to that table — and taps a tile: "seated elsewhere". No seat
        // keeps the row yet; the reservation alone says it is no garbage (review FC2-6), and nothing ends it.
        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await host.Store.ReadStandingAsync(1003, Ct)).Value;
        Assert.Equal(table.TableId, (await host.Rooms.LastRoomAsync(standing, Ct))?.RoomId);
        Assert.Equal(TableWords.SeatedElsewhere, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1003, fund: false)).Join).Words);
        Assert.Equal(row, host.Store.OpenRowOf(key));
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "end seat");

        // The hold is answered and the confirmation taken: the seat is real, and the row it keeps is open.
        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        Assert.IsType<RoomJoin.Joined>((await joining).Join);
        await host.QuietAsync();
        Assert.True(table.Glance.Keeps(row));
        Assert.Equal(row, host.Store.OpenRowOf(key));
    }

    [Fact]
    public async Task A_host_that_stops_hands_every_seat_and_every_table_to_its_writer_and_the_writer_says_when_all_of_it_is_written()
    {
        await using var host = await Host.StartAsync(realWriter: true);
        var owner = await host.JoinAsync(1001);
        await host.JoinAsync(1002);
        await host.JoinAsync(1003, createNew: true);

        // One statement will get no answer at first: what a stopping host waits for is the writing, not the handing over.
        host.Store.RegistryFails("end seat");
        await host.Directory.StopAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(TableWords.Upgraded, owner.LeaveWords);

        // Three seats and two tables were handed over; nothing of it is written yet.
        var written = host.Writer!.WhenWrittenAsync(Ct);
        Assert.Equal(5, host.Writer.Queued);
        Assert.False(written.IsCompleted);
        Assert.Equal(TablePolicy.Default.RegistryRetryFirst, await host.Writer.WorkAsync(Ct));
        Assert.False(written.IsCompleted);

        host.Advance(TablePolicy.Default.RegistryRetryFirst);
        Assert.Null(await host.Writer.WorkAsync(Ct));
        await written.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        // Every row is ended and every table closed — each table after its own seats.
        Assert.Equal(0, host.Store.OpenSeats);
        await host.AssertBookAgreesWithMemoryAsync();
        var calls = host.Store.Calls.Where(call => call.What is "end seat" or "close table").ToList();
        foreach (var closed in calls.Where(call => call.What == "close table"))
        {
            Assert.DoesNotContain(calls.Skip(calls.IndexOf(closed)), call => call.What == "end seat" && host.Store.KeyOf((long)call.Request!).TableId == (long)closed.Request!);
        }
    }

    // ---- A loop that died (review FM2-2): what no table's code may cause still leaves its round where the resolver looks.

    [Fact]
    public async Task A_table_whose_loop_died_is_forgotten_and_its_rows_are_handed_over_so_that_the_round_it_left_is_ended_without_a_restart()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var tableId = owner.Binding.TableId;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        var round = host.Store.Rounds.Single();

        // What the seam forbids and nothing of a table's own code does: a watch that THROWS. The command's failure is
        // told to its sender through that very watch — and that second throw has no handler left: the loop dies.
        guest.Watch.Throws = new InvalidOperationException("the watch broke its seam");
        host.Rooms.Command(guest.Binding, LowCardPays.Show, Body(LowCardPays.Show));
        await StagedClock.InRealTimeAsync(() => host.Directory.Find(tableId) is null, () => "The table whose loop died was never forgotten.");

        // The directory says so, and hands over what the table kept: its seats' rows, then its own. The round is
        // "playing" under a CLOSED row — where the resolver of rounds in doubt looks.
        Assert.Contains(host.Log.Errors, line => line.Contains("its loop ended", StringComparison.Ordinal));
        Assert.Equal(2, host.Writes.RowsEnded.Count);
        Assert.Equal([tableId], host.Writes.TablesClosed);
        Assert.False(host.Store.TableIsOpen(tableId));
        Assert.Equal(CardRoundStatus.Playing, host.Store.StatusOf(round));

        host.Time.Advance(TimeSpan.FromSeconds(30));
        var swept = (StoreAnswer<DoubtSweep>.Done)await host.Store.SweepRoundsInDoubtAsync(TimeSpan.FromSeconds(30), TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, Ct);
        Assert.Equal(new DoubtSweep(1, 0, 0), swept.Value);
        Assert.Equal((0, 0), (host.Store.StackOf(1001), host.Store.StackOf(1002)));
    }

    // ---- A sitting is its row (review FC-2), and what anybody may read of a table while it changes (FC-4, FC-9).

    [Fact]
    public async Task A_seat_ended_that_is_still_on_its_way_to_the_database_never_ends_the_row_of_the_same_players_next_sitting()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var tableId = owner.Binding.TableId;
        var first = host.Store.OpenRowOf(new SeatKey(tableId, guest.Binding.Seat, 1002))!.Value;

        // The registry writer is behind (a database blip): the guest's removal is handed over and not written yet.
        host.Writes.Late = true;
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, guest.Binding, tableId), Ct));
        Assert.Equal([first], host.Writes.RowsEnded);
        Assert.True(host.Store.HasOpenSeat(1002));

        // The player taps the tile again: the row no memory holds is ended in the asker's own turn, and the player sits
        // down at the same table, at the same place - a NEW sitting, a new row.
        var again = await host.JoinAsync(1002);
        Assert.Equal((tableId, guest.Binding.Seat), (again.Binding.TableId, again.Binding.Seat));
        var second = host.Store.OpenRowOf(new SeatKey(tableId, again.Binding.Seat, 1002))!.Value;
        Assert.NotEqual(first, second);

        // The writer catches up and writes what it still holds: the row it was handed, and no other.
        await host.Writes.CatchUpAsync();

        // The new sitting still has its row, and the owner's next start deals instead of closing the table on a "fault".
        Assert.Equal(second, host.Store.OpenRowOf(new SeatKey(tableId, again.Binding.Seat, 1002)));
        host.Rooms.Command(again.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Single(again.Watch.Of(LowCardPays.Hand));
        Assert.False(host.Directory.Find(tableId)!.Glance.Closed);
        Assert.Empty(host.Log.Errors);
    }

    // ---- The look for a row that MAY exist (review FC2-1): the garbage rule's own question, and a look never dropped.

    [Fact]
    public async Task A_look_that_arrives_after_its_player_sat_down_again_at_the_same_place_does_not_end_the_new_sitting()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var tableId = owner.Binding.TableId;
        var key = new SeatKey(tableId, 1, 1002);

        // The seat's INSERT commits and its answer is lost; the registry writer is behind (the same blip of the
        // database): it is told to look, and has not looked yet.
        host.Writes.Late = true;
        host.Store.NextSeating = new Seating.Unknown();
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1002)).Join).Words);
        var first = host.Store.OpenRowOf(key)!.Value;
        Assert.Equal([key], host.Writes.LooksPending);
        await host.QuietAsync();

        // The player taps again: the garbage rule ends the row nobody keeps, in the asker's own turn, and the player
        // sits down at the same table, at the same place — a NEW sitting, a new row.
        var again = await host.JoinAsync(1002);
        Assert.Equal((tableId, 1), (again.Binding.TableId, again.Binding.Seat));
        var second = host.Store.OpenRowOf(key)!.Value;
        Assert.NotEqual(first, second);

        // The writer catches up, its look included. The open row it reads for that player at that place is the new
        // sitting's: a seat keeps it. Nothing is ended, and the look is over.
        await host.Writes.CatchUpAsync();
        Assert.Equal(second, host.Store.OpenRowOf(key));
        Assert.Empty(host.Writes.RowsFound);
        Assert.Empty(host.Writes.LooksPending);

        // The owner's next start deals, instead of closing the table on a seat that lost its row.
        host.Rooms.Command(again.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Single(again.Watch.Of(LowCardPays.Hand));
        Assert.False(host.Directory.Find(tableId)!.Glance.Closed);
        Assert.Empty(host.Log.Errors);
    }

    [Fact]
    public async Task A_look_that_meets_the_reservation_of_its_own_join_is_asked_again_and_ends_the_row_without_the_player_asking()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // A third player's join has its place reserved and its INSERT on the way — slow, as everything is just now...
        host.Store.SeatGate = new TaskCompletionSource();
        var joining = host.TryJoinAsync(1003);
        await host.Store.SeatArrived.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        Assert.True(table.Glance.Holds(1003));

        // ...and the owner starts: the table stands in its hold, and takes nothing from its lane until the ledger answers.
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();

        // The INSERT commits and its answer is lost. The join gives its reservation back — a message in the lane of a
        // table that stands — and tells the writer to look. Its player reads "busy", and goes away.
        host.Store.NextSeating = new Seating.Unknown();
        host.Store.SeatGate.SetResult();
        host.Store.SeatGate = null;
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await joining).Join).Words);
        var key = new SeatKey(table.TableId, 2, 1003);
        var row = host.Store.OpenRowOf(key)!.Value;

        // The writer looked when it was told, and looks again: the reservation still stands, so the row is not garbage
        // YET. Nothing is ended — and the look is KEPT.
        await host.Writes.LookAsync();
        Assert.True(table.Glance.Holds(1003));
        Assert.Equal(row, host.Store.OpenRowOf(key));
        Assert.Equal([key], host.Writes.LooksPending);

        // The hold ends; the table takes the release. Asked again, the look ends the row — by its id — and nobody had
        // to come back and ask for it.
        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        await host.QuietAsync();
        Assert.False(table.Glance.Holds(1003));
        await host.Writes.LookAsync();
        Assert.Equal([row], host.Writes.RowsFound);
        Assert.False(host.Store.HasOpenSeat(1003));
        Assert.Empty(host.Writes.LooksPending);

        // The place is free in the database too: the next join into that pool sits there.
        var next = await host.JoinAsync(1004);
        Assert.Equal((table.TableId, 2), (next.Binding.TableId, next.Binding.Seat));
    }

    [Fact]
    public async Task A_look_the_database_did_not_answer_is_kept_and_asked_again()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var key = new SeatKey(owner.Binding.TableId, 1, 1002);
        host.Writes.Late = true;
        host.Store.NextSeating = new Seating.Unknown();
        Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1002)).Join);
        await host.QuietAsync();
        var row = host.Store.OpenRowOf(key)!.Value;

        // The writer looks while the database is still away: neither its read nor an ending is answered. That is no
        // answer: the look stays.
        host.Writes.Late = false;
        host.Store.RegistryUnavailable = true;
        await host.Writes.LookAsync();
        Assert.Equal([key], host.Writes.LooksPending);
        Assert.Equal(row, host.Store.OpenRowOf(key));

        host.Store.RegistryUnavailable = false;
        await host.Writes.LookAsync();
        Assert.Equal([row], host.Writes.RowsFound);
        Assert.Empty(host.Writes.LooksPending);
        Assert.False(host.Store.HasOpenSeat(1002));
    }

    [Fact]
    public async Task A_row_of_another_slot_or_another_epoch_is_not_this_hosts_to_judge_whatever_its_ids_say()
    {
        await using var host = await Host.StartAsync();
        await host.JoinAsync(1001);
        var row = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1001, Ct)).Value.Seat!;

        // The garbage rule is for rows of THIS host's slot under THIS epoch. An older epoch's rows are the sweep's to
        // end; a newer epoch's are the seats of the host that replaced this one; another slot's are that slot's.
        Assert.Equal(RowHeld.BySeat, host.Directory.HeldAs(row));
        Assert.Equal(RowHeld.NotOurs, host.Directory.HeldAs(row with { TableEpoch = row.TableEpoch + 1 }));
        Assert.Equal(RowHeld.NotOurs, host.Directory.HeldAs(row with { TableEpoch = row.TableEpoch - 1 }));
        Assert.Equal(RowHeld.NotOurs, host.Directory.HeldAs(row with { Slot = row.Slot + 1 }));
        Assert.Equal(RowHeld.No, host.Directory.HeldAs(row with { Id = row.Id + 1_000 }));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task An_open_row_of_this_slot_under_another_epoch_is_left_alone_a_login_is_sent_nowhere_and_a_join_reads_seated_elsewhere(int epochs)
    {
        await using var host = await Host.StartAsync();
        await host.JoinAsync(1001);

        // A table of this very slot, opened under another epoch — by the start before this one (its rows are the
        // sweep's to end, with whatever it owes their players), or by the start that REPLACED this host (they are its
        // seats: ending one leaves a seat in that host's memory without its row, and its next hold refuses the table).
        var theirs = host.Store.OpenTable(TableWorld.Host with { Epoch = TableWorld.Host.Epoch + epochs }, LowCardPays.Id, 100, 4);
        host.Store.Fund(1002, 1_000_000);
        var row = host.Store.LeaveRow(new SeatKey(theirs, 0, 1002));
        var standing = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1002, Ct)).Value;
        Assert.Equal(TableWorld.Host.Epoch + epochs, standing.Seat!.TableEpoch);

        // A login: no table of this host to go back to — and nothing is ended.
        Assert.Null(await host.Rooms.LastRoomAsync(standing, Ct));

        // A tile: the player HAS a seat, as far as anybody here can tell.
        Assert.Equal(TableWords.SeatedElsewhere, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1002, fund: false)).Join).Words);

        Assert.Equal(row, host.Store.OpenRowOf(new SeatKey(theirs, 0, 1002)));
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "end seat");
    }

    [Fact]
    public async Task A_join_whose_place_is_taken_in_the_database_asks_the_next_table_before_it_says_busy()
    {
        await using var host = await Host.StartAsync();
        var first = await host.JoinAsync(1001);
        var table = host.Directory.Find(first.Binding.TableId)!;

        // A row nobody keeps sits at the place memory calls free: a removal still on its way to the database, or a row
        // the writer is still looking for.
        host.Store.LeaveRow(new SeatKey(table.TableId, 1, 7_777));

        var joined = await host.JoinAsync(1002);

        // The reservation went back to the table it was matched to, and the join sat at the next one — here a new table.
        Assert.NotEqual(table.TableId, joined.Binding.TableId);
        Assert.Equal(2, host.Directory.Count);
        await host.QuietAsync();
        Assert.Equal(3, table.Glance.Free);
        Assert.False(table.Glance.Holds(1002));
        Assert.Empty(host.Writes.LookedFor);
    }

    [Fact]
    public async Task A_join_whose_place_is_taken_in_the_database_reads_busy_only_when_no_other_table_can_take_it()
    {
        await using var host = await Host.StartAsync(mostTables: 1);
        var first = await host.JoinAsync(1001);
        var table = host.Directory.Find(first.Binding.TableId)!;
        host.Store.LeaveRow(new SeatKey(table.TableId, 1, 7_777));

        var refused = await host.TryJoinAsync(1002);

        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(refused.Join).Words);
        await host.QuietAsync();
        Assert.Equal(3, table.Glance.Free);
        Assert.False(host.Store.HasOpenSeat(1002));
    }

    [Fact]
    public async Task A_row_that_no_seat_in_memory_keeps_is_garbage_whoever_sits_at_its_table_and_is_ended_by_its_own_id()
    {
        await using var host = await Host.StartAsync();
        var seated = await host.JoinAsync(1001);
        var standing = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1001, Ct)).Value;
        var row = standing.Seat!;

        // The row the seat keeps: the login is sent back to it.
        Assert.NotNull(await host.Rooms.LastRoomAsync(standing, Ct));

        // A row of the same player, table and place that is NOT the one the seat keeps (an earlier sitting's, read late):
        // no sitting in memory is that row. It is garbage, ended by ITS id - and the seat's own row is not touched.
        var stale = standing with { Seat = row with { Id = row.Id + 1_000 } };
        Assert.Null(await host.Rooms.LastRoomAsync(stale, Ct));
        Assert.Contains(host.Store.Calls, call => call.What == "end seat" && (long)call.Request! == row.Id + 1_000);
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "end seat" && (long)call.Request! == row.Id);
        Assert.True(host.Store.HasOpenSeat(1001));
        Assert.True(host.Rooms.IsSeatedAt(1001, seated.Binding.TableId));
    }

    [Fact]
    public async Task A_seat_the_table_takes_away_inside_a_deal_is_not_seated_from_that_moment_however_long_the_next_hold_takes()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var poor = await host.JoinAsync(1002);
        var third = await host.JoinAsync(1003);
        var table = host.Directory.Find(owner.Binding.TableId)!;
        host.Rooms.Command(poor.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(third.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // The first hold is refused for the seat that cannot cover it; the SECOND hold - for the other two - finds the
        // database slow, and the table stands in it.
        host.Store.SetMain(1002, 50);
        host.Writes.Late = true;
        host.Store.GateOnly = (what, _, nth) => what == "hold" && nth == 2;
        host.Store.Gate = new TaskCompletionSource();
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.Store.ArrivedAsync();

        // The seat was taken away before that hold was sent, and its socket read its leave frame. A frame its page still
        // sends while it leaves is a frame of a player with NO seat here (dropped, never a 1012 in mid change of scene),
        // its next login is not sent back, and its place is free - while the table still waits for the database.
        Assert.Equal(TableWords.CannotCoverNextRound, poor.LeaveWords);
        Assert.False(host.Rooms.IsSeatedAt(1002, table.TableId));
        Assert.True(host.Rooms.IsSeatedAt(1003, table.TableId));
        Assert.Equal(2, table.Glance.Free);
        var standing = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1002, Ct)).Value;
        Assert.Null(await host.Rooms.LastRoomAsync(standing, Ct));

        host.Store.Gate.SetResult();
        host.Store.Gate = null;
        await host.QuietAsync();
        Assert.Single(third.Watch.Of(LowCardPays.Hand));
    }

    [Fact]
    public async Task A_seat_its_game_lets_go_in_mid_round_is_gone_for_its_player_at_once_while_its_place_and_its_row_stay_until_the_round_has_settled()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var tableId = owner.Binding.TableId;
        var table = host.Directory.Find(tableId)!;
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        var row = host.Store.OpenRowOf(new SeatKey(tableId, guest.Binding.Seat, 1002))!.Value;

        // This game lets a seat of the deal go: the guest leaves in mid-round.
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, guest.Binding, tableId), Ct));

        // For the player the seat is gone: a tap its leaving page still sends is dropped (not answered by closing its
        // socket), its next login is not sent back there, a join back by the table's id ends with the socket closed.
        Assert.False(host.Rooms.IsSeatedAt(1002, tableId));
        var standing = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1002, Ct)).Value;
        Assert.Null(await host.Rooms.LastRoomAsync(standing, Ct));
        Assert.IsType<RoomJoin.Close>((await host.JoinBackAsync(guest.Session with { LoginId = 91 }, tableId)).Join);

        // For the round the seat is still there: its hold is in it. The place is not free, the row is NOT garbage (the
        // login above did not end it), and the player cannot sit elsewhere while that money is held.
        Assert.Equal(row, host.Store.OpenRowOf(new SeatKey(tableId, guest.Binding.Seat, 1002)));
        Assert.Equal(2, table.Glance.Free);
        Assert.Equal(TableWords.SeatedElsewhere, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1002, fund: false, createNew: true)).Join).Words);

        // The round ends by its clock and its result phase passes: now the seat is given up, and its row with it.
        host.Advance(LowCardPays.TableClock);
        await StagedClock.InRealTimeAsync(() => host.Store.StatusOf(host.Store.Rounds.Single()) == CardRoundStatus.Settled, () => "The round never settled.");
        await host.QuietAsync();
        host.Advance(TimeSpan.FromSeconds(30));
        await StagedClock.InRealTimeAsync(() => !host.Store.HasOpenSeat(1002), () => "The seat that left was never given up.");
        Assert.Equal([row], host.Writes.RowsEnded);
        Assert.Equal(3, table.Glance.Free);
    }

    // ---- Leaving, commands, a socket that ended.

    [Fact]
    public async Task A_leave_is_answered_left_refused_in_mid_round_for_a_seat_of_the_deal_and_left_for_a_table_that_is_not_there()
    {
        await using var host = await Host.StartAsync(game: TakeTurns.Id);
        var owner = await host.JoinAsync(1001, game: TakeTurns.Id);
        var guest = await host.JoinAsync(1002, game: TakeTurns.Id);
        var third = await host.JoinAsync(1003, game: TakeTurns.Id);
        var table = host.Directory.Find(owner.Binding.TableId)!;

        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(third.Session, third.Binding, table.TableId), Ct));
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(third.Session, null, 999_999), Ct));

        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        Assert.Equal(RoomLeave.RefusedWhilePlaying, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, guest.Binding, table.TableId), Ct));
        Assert.True(table.Glance.Holds(1002));
        Assert.False(host.Store.HasOpenSeat(1003));
    }

    [Fact]
    public async Task A_room_command_goes_to_the_table_of_its_binding_and_to_that_tables_game_two_games_may_mean_two_things_by_one_number()
    {
        await using var host = await Host.StartAsync();
        var a = await host.JoinAsync(1001);
        var b = await host.JoinAsync(1002);
        var c = await host.JoinAsync(2001, game: TakeTurns.Id);
        var d = await host.JoinAsync(2002, game: TakeTurns.Id);
        Assert.NotEqual(a.Binding.TableId, c.Binding.TableId);
        foreach (var seat in new[] { b, a, d, c })
        {
            host.Rooms.Command(seat.Binding, TableWire.Ready, Body(TableWire.Ready));
            await host.QuietAsync();
        }

        // 900 is "show" at one table and "take two" at the other.
        host.Rooms.Command(b.Binding, 900, Body(900));
        host.Rooms.Command(c.Binding, 900, Body(900, ("n", 2)));
        await host.QuietAsync();

        Assert.Single(a.Watch.Of(LowCardPays.Shown));
        Assert.Equal(2, (long)d.Watch.Of(TakeTurns.Took).Single()["n"]!);
        Assert.Empty(c.Watch.Of(LowCardPays.Shown));
        Assert.Empty(a.Watch.Of(TakeTurns.Took));
    }

    [Fact]
    public async Task Whether_a_player_is_seated_at_a_table_is_answered_from_memory_and_stops_being_true_the_moment_the_seat_is_taken_away()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var tableId = owner.Binding.TableId;

        // Two tabs: the seat is the second socket's; a room frame from the first — bound to nothing — finds its player
        // seated there, and the gateway closes that socket so that its page comes back and takes the seat over.
        var second = Assert.IsType<RoomJoin.Joined>((await host.JoinBackAsync(guest.Session with { LoginId = 9 }, tableId)).Join);
        Assert.True(host.Rooms.IsSeatedAt(1002, tableId));
        Assert.False(host.Rooms.IsSeatedAt(1002, tableId + 1));
        Assert.False(host.Rooms.IsSeatedAt(1003, tableId));

        // A leave from the replaced tab does not touch the seat: still seated.
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, null, tableId), Ct));
        Assert.True(host.Rooms.IsSeatedAt(1002, tableId));

        // The seat is given up: from the very answer on, a frame the page still sends on that socket while it leaves
        // (probe S8: for up to 2.6 s) is a frame of a socket bound to nothing whose player has NO seat here — dropped and
        // counted by the gateway, not answered by closing the socket in the middle of its change of scene (the lead, C15).
        Assert.Equal(RoomLeave.Left, await host.Rooms.LeaveAsync(new RoomLeaveRequest(guest.Session, second.Binding, tableId), Ct));
        Assert.False(host.Rooms.IsSeatedAt(1002, tableId));
        Assert.True(host.Rooms.IsSeatedAt(1001, tableId));
        Assert.NotNull(owner);
    }

    [Fact]
    public async Task A_socket_that_ended_is_told_to_its_table_and_a_waiting_tables_owner_passes_the_ownership_on()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);

        host.Rooms.Detached(owner.Binding);
        await host.QuietAsync();

        Assert.Equal("1002", (string)guest.Watch.Of(TableWire.OwnerChange).Single()["uid"]!);
    }

    // ---- The last room of a login.

    [Fact]
    public async Task A_login_is_sent_back_to_a_seat_memory_holds_a_garbage_row_is_ended_there_and_a_seat_on_another_slot_only_when_that_slot_is_ready()
    {
        await using var host = await Host.StartAsync();
        var seated = await host.JoinAsync(1001);
        var standing = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1001, Ct)).Value;

        Assert.Equal(new TableLastRoom(seated.Binding.TableId, TableWorld.Host.Slot, LowCardPays.Id), await host.Rooms.LastRoomAsync(standing, Ct));

        // No seat: nothing.
        host.Store.Fund(1002, 10_000);
        Assert.Null(await host.Rooms.LastRoomAsync(((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1002, Ct)).Value, Ct));

        // A row this host's memory does not hold: ended in this very call, and the login is answered as one without a seat.
        host.Store.LeaveRow(new SeatKey(seated.Binding.TableId, 2, 1002));
        var garbage = ((StoreAnswer<PlayerStanding>.Done)await host.Store.ReadStandingAsync(1002, Ct)).Value;
        Assert.NotNull(garbage.Seat);
        Assert.Null(await host.Rooms.LastRoomAsync(garbage, Ct));
        Assert.False(host.Store.HasOpenSeat(1002));

        // A seat another table server holds: the login is sent there when that slot holds its tables and answers, and not otherwise.
        var elsewhere = garbage with { Seat = garbage.Seat! with { Slot = 2 } };
        Assert.Null(await host.Rooms.LastRoomAsync(elsewhere, Ct));
        host.ReadySlots.Add(2);
        Assert.Equal(new TableLastRoom(seated.Binding.TableId, 2, LowCardPays.Id), await host.Rooms.LastRoomAsync(elsewhere, Ct));
    }

    // ---- The host retiring and stopping.

    [Fact]
    public async Task A_retiring_host_takes_no_new_seat_closes_its_waiting_tables_and_forgets_a_table_once_it_has_closed()
    {
        await using var host = await Host.StartAsync();
        var alone = await host.JoinAsync(1001);
        var tableId = alone.Binding.TableId;

        host.Directory.Retire();
        await StagedClock.InRealTimeAsync(() => host.Directory.Count == 0, () => "The waiting table never closed.");

        Assert.Equal(TableWords.Upgraded, alone.LeaveWords);
        Assert.Null(host.Directory.Find(tableId));
        Assert.False(host.Directory.TakesSeats);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>((await host.TryJoinAsync(1002)).Join).Words);
        Assert.False(host.Rooms.IsSeatedAt(1001, tableId));
        Assert.False(host.Store.TableIsOpen(tableId));
    }

    [Fact]
    public async Task A_host_that_stops_voids_every_round_still_running_closes_every_table_and_returns_when_every_loop_has_ended()
    {
        await using var host = await Host.StartAsync();
        var owner = await host.JoinAsync(1001);
        var guest = await host.JoinAsync(1002);
        var idle = await host.JoinAsync(1003, createNew: true);
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();
        var round = host.Store.Rounds.Single();

        await host.Directory.StopAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop), (host.Store.StatusOf(round), host.Store.VoidReasonOf(round)));
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords, idle.LeaveWords));
        Assert.Equal(0, host.Directory.Count);
        Assert.Equal(0, host.Store.OpenSeats);
        Assert.Equal((1_000_000, 0), (host.Store.MainOf(1001), host.Store.StackOf(1001)));
    }

    [Fact]
    public async Task A_table_that_finds_its_host_fenced_stops_and_the_directory_says_so_and_takes_no_more_seats()
    {
        await using var host = await Host.StartAsync(game: TakeTurns.Id);
        var owner = await host.JoinAsync(1001, game: TakeTurns.Id);
        var guest = await host.JoinAsync(1002, game: TakeTurns.Id);
        host.Time.Advance(TablePolicy.Default.SnapshotQuiet);
        host.Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
        host.Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
        await host.QuietAsync();

        // Another start of the slot took it. The round's last move reaches the ledger and finds the fence.
        host.Store.Fence();
        foreach (var (seat, points) in new[] { (owner, 3), (guest, 1), (owner, 3), (guest, 1) })
        {
            host.Rooms.Command(seat.Binding, TakeTurns.Take, Body(TakeTurns.Take, ("n", points)));
            await host.QuietAsync();
        }

        await StagedClock.InRealTimeAsync(() => host.Directory.Count == 0, () => "The fenced table never stopped.");
        Assert.True(host.Directory.Fenced);
        Assert.False(host.Directory.TakesSeats);
        Assert.Null(owner.LeaveWords);
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "void");
    }

    // ---- Booking a table of a game that buys in (cmd 315, 316; docs/THIET-KE-VI-BAN.md §8 K4).

    /// <summary>The low-card game at tables of the table stack, its tables listed one by one as Liêng's: chips from 10 to 100 stakes.</summary>
    private static LowCardPays BuysIn() =>
        new(new ToyFaults { RulesAs = rules => rules with { BuyIn = new BuyInRules(LeastStakes: 10, MostStakes: 100), Listing = TableListing.EveryTable } });

    private static long PoolOf(int game, int stakeIndex = 0, int seats = 4) => new PoolNumber(game, stakeIndex, seats, CreateNew: false).Encode();

    private static readonly TimeSpan BookingKept = TablePolicy.Default.Booking + TablePolicy.Default.BookingGrace;

    [Fact]
    public async Task A_booking_of_a_pool_opens_a_table_keeps_a_place_there_for_the_booking_and_the_join_of_the_tables_own_id_takes_it()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        host.Store.Fund(1001, 1_000_000);

        var (booking, session) = await host.BookAsync(1001, PoolOf(LowCardPays.Id));

        var booked = Assert.IsType<RoomBooking.Booked>(booking);
        var table = host.Directory.Find(booked.Ticket.RoomId)!;
        Assert.Equal(new TableTicket(table.TableId, TableWorld.Host.Slot, LowCardPays.Id, 100, 4, LeastBuyIn: 1_000, MostBuyIn: 10_000), booked.Ticket);
        Assert.Equal(TablePolicy.Default.Booking, booked.For);
        await host.QuietAsync();
        Assert.Equal((1001L, 3), (Assert.Single(table.Glance.Reserved), table.Glance.Free));
        Assert.False(host.Store.HasOpenSeat(1001));

        // The popup's time and its grace, less a second: the place is still kept, and "VÀO BÀN" takes it.
        host.Advance(BookingKept - TimeSpan.FromSeconds(1));
        var joined = Assert.IsType<RoomJoin.Joined>((await host.JoinBackAsync(session, table.TableId)).Join);

        Assert.Equal((table.TableId, 0, 1001L), (joined.Binding.TableId, joined.Binding.Seat, joined.Binding.PlayerId));
        Assert.True(host.Store.HasOpenSeat(1001));
        await host.QuietAsync();
        Assert.Empty(table.Glance.Reserved);
        Assert.Equal((1, 1), (host.Meter.Sum("tables.bookings", "booked"), host.Meter.Sum("tables.joins", "joined")));
        await host.AssertBookAgreesWithMemoryAsync();
    }

    [Fact]
    public async Task A_booked_place_nobody_takes_is_given_back_when_its_time_runs_out_and_a_join_after_that_is_a_join_back()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        var owner = await host.JoinAsync(1001);
        host.Store.Fund(1002, 1_000_000);
        var (booking, session) = await host.BookAsync(1002, owner.Binding.TableId);
        Assert.IsType<RoomBooking.Booked>(booking);
        var table = host.Directory.Find(owner.Binding.TableId)!;

        host.Advance(BookingKept);
        await host.QuietAsync();
        Assert.Equal((0, 3), (table.Glance.Reserved.Length, table.Glance.Free));

        // A booking that ran out is no booking (review round 2, L4): the join of the table's own id is a join back — of a
        // player with no seat there, its socket closed, never refused — and no row is written for it.
        var late = await host.JoinBackAsync(session, table.TableId);

        Assert.IsType<RoomJoin.Close>(late.Join);
        Assert.DoesNotContain(host.Store.Calls, call => call.What == "seat" && ((SeatKey)call.Request!).PlayerId == 1002);
        await host.AssertBookAgreesWithMemoryAsync();
    }

    [Fact]
    public async Task The_join_of_a_booked_table_passes_the_entry_gate_again_on_a_fresh_read_and_a_refusal_gives_the_place_back()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        var owner = await host.JoinAsync(1001);
        host.Store.Fund(1002, 1_000_000);
        var (booking, session) = await host.BookAsync(1002, owner.Binding.TableId);
        Assert.IsType<RoomBooking.Booked>(booking);

        // Table money came after the booking (a seat elsewhere that ended under a round): the join is refused with its words
        // — the page is at the table list — and the place is free again (review round 2, L3).
        host.Store.Fund(1002, 1_000_000, stack: 500);
        var joining = await host.JoinBackAsync(session, owner.Binding.TableId);

        Assert.Equal(TableWords.StrandedStack, Assert.IsType<RoomJoin.Refused>(joining.Join).Words);
        Assert.False(host.Store.HasOpenSeat(1002));
        await host.QuietAsync();
        Assert.Equal((0, 3), (host.Directory.Find(owner.Binding.TableId)!.Glance.Reserved.Length, host.Directory.Find(owner.Binding.TableId)!.Glance.Free));
    }

    [Fact]
    public async Task A_booking_given_back_frees_its_place_at_once_and_a_table_with_no_place_left_reads_its_words()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        var owner = Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1001, seats: 2)).Join);
        var tableId = owner.Binding.TableId;
        host.Store.Fund(1002, 1_000_000);
        host.Store.Fund(1003, 1_000_000);

        Assert.IsType<RoomBooking.Booked>((await host.BookAsync(1002, tableId)).Booking);
        Assert.Equal(TableWords.TableFull, Assert.IsType<RoomBooking.Refused>((await host.BookAsync(1003, tableId)).Booking).Words);

        // 316 of a table the player booked nothing at is nothing; of the one it booked, the place is free again.
        host.Rooms.Unbook(1002, tableId + 1);
        Assert.Equal(TableWords.TableFull, Assert.IsType<RoomBooking.Refused>((await host.BookAsync(1003, tableId)).Booking).Words);
        host.Rooms.Unbook(1002, tableId);
        Assert.IsType<RoomBooking.Booked>((await host.BookAsync(1003, tableId)).Booking);
        Assert.Equal((2, 2), (host.Meter.Sum("tables.bookings", "booked"), host.Meter.Sum("tables.bookings", "refused")));
    }

    [Fact]
    public async Task A_booking_is_refused_with_its_words_for_a_table_that_is_not_here_a_pool_of_a_game_that_does_not_buy_in_and_on_where_its_player_stands()
    {
        await using var host = await Host.StartAsync(games: [BuysIn(), new TakeTurns()]);
        var other = Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1001, game: TakeTurns.Id)).Join);
        var owner = await host.JoinAsync(1002);
        host.Store.Fund(1003, 1_000_000);
        host.Store.Fund(1004, 999);
        host.Store.Fund(1005, 1_000_000, stack: 500);

        async Task<string> WordsAsync(long playerId, long roomId) =>
            Assert.IsType<RoomBooking.Refused>((await host.BookAsync(playerId, roomId)).Booking).Words;

        Assert.Equal(TableWords.TableGone, await WordsAsync(1003, 47_000));
        Assert.Equal(TableWords.StakeNotOpen, await WordsAsync(1003, PoolOf(TakeTurns.Id)));
        Assert.Equal(TableWords.SeatedElsewhere, await WordsAsync(1002, other.Binding.TableId));
        Assert.Equal(TableWords.StakeNotOpen, await WordsAsync(1003, PoolOf(LowCardPays.Id, seats: 3)));
        Assert.Equal(TableWords.NeedsAtLeast(1_000, 100), await WordsAsync(1004, owner.Binding.TableId));
        Assert.Equal(TableWords.StrandedStack, await WordsAsync(1005, PoolOf(LowCardPays.Id)));
        Assert.Equal(TableWords.SeatedElsewhere, await WordsAsync(1001, owner.Binding.TableId));
        await host.QuietAsync();
        Assert.Equal(3, host.Directory.Find(owner.Binding.TableId)!.Glance.Free);
    }

    [Fact]
    public async Task A_table_of_a_game_that_holds_per_round_is_booked_by_its_own_id_and_the_join_takes_that_place_though_a_fuller_table_waits()
    {
        // docs/THIET-KE-BOT-GAME-BAI.md §4.7: a bot is sent to ONE table — a person's — where a join into the pool would be
        // matched to the fullest table that waits there, the bots' own.
        await using var host = await Host.StartAsync(game: TakeTurns.Id, games: [new TakeTurns()]);
        var person = await host.JoinAsync(1001, game: TakeTurns.Id);
        var fuller = await host.JoinAsync(1002, game: TakeTurns.Id, createNew: true);
        host.Store.Fund(1003, 1_000_000);
        var (next, nextSession) = await host.BookAsync(1003, fuller.Binding.TableId);
        Assert.IsType<RoomBooking.Booked>(next);
        Assert.Equal(fuller.Binding.TableId, Assert.IsType<RoomJoin.Joined>((await host.JoinBackAsync(nextSession, fuller.Binding.TableId)).Join).Binding.TableId);
        Assert.Equal(fuller.Binding.TableId, Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1004, game: TakeTurns.Id)).Join).Binding.TableId);

        host.Store.Fund(1005, 1_000_000);
        var (booking, session) = await host.BookAsync(1005, person.Binding.TableId);
        Assert.Equal(person.Binding.TableId, Assert.IsType<RoomBooking.Booked>(booking).Ticket.RoomId);
        var joined = Assert.IsType<RoomJoin.Joined>((await host.JoinBackAsync(session, person.Binding.TableId)).Join);

        Assert.Equal((person.Binding.TableId, 1005L), (joined.Binding.TableId, joined.Binding.PlayerId));
        await host.QuietAsync();
        Assert.Equal([1001L, 1005], host.Directory.Find(person.Binding.TableId)!.Glance.Seated.Order());
        await host.AssertBookAgreesWithMemoryAsync();
    }

    [Fact]
    public async Task A_players_new_booking_gives_its_earlier_place_back()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        var first = Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1001, seats: 2)).Join);
        var second = Assert.IsType<RoomJoin.Joined>((await host.TryJoinAsync(1002, stakeIndex: 1, seats: 2)).Join);
        host.Store.Fund(1003, 1_000_000);

        Assert.IsType<RoomBooking.Booked>((await host.BookAsync(1003, first.Binding.TableId)).Booking);
        Assert.IsType<RoomBooking.Booked>((await host.BookAsync(1003, second.Binding.TableId)).Booking);

        await host.QuietAsync();
        Assert.Equal(
            (1, 0, 0, 1003L),
            (host.Directory.Find(first.Binding.TableId)!.Glance.Free, host.Directory.Find(first.Binding.TableId)!.Glance.Reserved.Length,
                host.Directory.Find(second.Binding.TableId)!.Glance.Free, Assert.Single(host.Directory.Find(second.Binding.TableId)!.Glance.Reserved)));
    }

    [Fact]
    public async Task A_booking_of_the_players_own_table_keeps_nothing_and_its_join_is_a_join_back()
    {
        await using var host = await Host.StartAsync(games: [BuysIn()]);
        var owner = await host.JoinAsync(1001);

        var (booking, session) = await host.BookAsync(1001, owner.Binding.TableId);

        Assert.Equal(owner.Binding.TableId, Assert.IsType<RoomBooking.Booked>(booking).Ticket.RoomId);
        await host.QuietAsync();
        Assert.Empty(host.Directory.Find(owner.Binding.TableId)!.Glance.Reserved);
        var back = Assert.IsType<RoomJoin.Joined>((await host.JoinBackAsync(session, owner.Binding.TableId)).Join);
        Assert.Equal((owner.Binding.Seat, 1001L), (back.Binding.Seat, back.Binding.PlayerId));
        Assert.NotSame(owner.Binding, back.Binding);
        Assert.Single(host.Store.OpenRows);
    }

    /// <summary>One host's tables with their loops running: the directory, the rooms, the clock, the pool of round ids — over the fake store and a clock the test moves.</summary>
    private sealed class Host : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly TableWorldParts _parts = new();
        private long _lastLogin = 100;

        private Host(int mostTables, bool realWriter, IReadOnlyList<ITableGame>? games)
        {
            Store = new FakeTableStore(Time);
            var clock = new TableClock(Time);
            Clock = clock;
            var ids = new RoundIdPool(Store, RetryJitter.None, Time, Log);
            Writes = new RecordingWrites(Store, row => Directory!.HeldAs(row));
            Metrics = new TableMetrics(_parts);
            Meter = new MeterRecorder(Metrics.Meter);
            Writer = realWriter ? new RegistryWriter(Store, row => Directory!.HeldAs(row), RetryJitter.None, Time, TablePolicy.Default, Metrics, Log) : null;
            IRegistryWrites writes = Writer is null ? Writes : Writer;
            var services = new TableServices(Store, ids, clock, new ScriptedRandom(7, 3, 11, 5), writes, RetryJitter.None, Time, TablePolicy.Default, Metrics, Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
            };
            Directory = new TableDirectory(TableWorld.Host, games ?? [new LowCardPays(), new TakeTurns()], services, mostTables);
            Rooms = new TableRooms(Directory, Store, writes, slot => ReadySlots.Contains(slot), Time, TablePolicy.Default, Metrics, Log);
            _ = clock.RunAsync(_stop.Token);
            _ = ids.RunAsync(_stop.Token);
            Ids = ids;
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public RecordingWrites Writes { get; }

        /// <summary>
        /// The REAL registry writer, in a host started with one — in place of <see cref="Writes"/>, which writes at once
        /// or not at all. Its loop does not run: a test takes its passes by hand (<see cref="WriteAsync"/>), on the
        /// clock the test moves.
        /// </summary>
        public RegistryWriter? Writer { get; }

        public RecordingLogger Log { get; } = new();

        public TableMetrics Metrics { get; }

        public MeterRecorder Meter { get; }

        public TableDirectory Directory { get; }

        public TableRooms Rooms { get; }

        public RoundIdPool Ids { get; }

        public TableClock Clock { get; }

        public HashSet<int> ReadySlots { get; } = [];

        /// <summary>
        /// The clock moves, and the deadlines that came due are told HERE as well as by the clock's own loop. That loop
        /// reads "how long until the nearest deadline" and then falls asleep for that long, on another thread — and it does
        /// so at the very moment a test that waited for its table to come to rest moves the clock: both are set off by
        /// the end of the same turn. A clock moved between the loop's two steps (or while the fake clock is waking its
        /// timers for the other thread) leaves the loop asleep past the deadline — on a clock only a test moves, for
        /// good: two red runs in ten of the table tests on a loaded machine, each a wait that ran its fifteen seconds
        /// out. Telling twice does no harm: a deadline is taken from the clock once.
        /// </summary>
        public void Advance(TimeSpan by)
        {
            Time.Advance(by);
            Clock.FireDue();
        }

        /// <param name="realWriter">True: the tables and the rooms hand their work to the real <see cref="RegistryWriter"/>.</param>
        /// <param name="games">The games of the host's tables: the two toy games, unless a test brings its own.</param>
        public static async Task<Host> StartAsync(
            int mostTables = TableDirectory.DefaultMostTables, int game = LowCardPays.Id, bool realWriter = false, IReadOnlyList<ITableGame>? games = null)
        {
            var host = new Host(mostTables, realWriter, games);
            await StagedClock.InRealTimeAsync(() => host.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled.");
            Assert.NotNull(host.Directory.Game(game));
            return host;
        }

        /// <summary>A JoinRoom that names a pool, as a socket's work loop passes it on.</summary>
        /// <param name="socket">The token of the socket that asks, when a test ends that socket in mid-join.</param>
        public async Task<Joining> TryJoinAsync(
            long playerId, long balance = 1_000_000, int game = LowCardPays.Id, int stakeIndex = 0, int seats = 4, bool createNew = false, bool fund = true, CancellationToken? socket = null)
        {
            if (fund)
            {
                Store.Fund(playerId, balance);
            }

            var session = new Session(playerId, ++_lastLogin, "user" + playerId, "player" + playerId);
            var watch = new RecordingWatch(Time);
            var join = await Rooms.JoinAsync(new RoomJoinRequest(session, new PoolNumber(game, stakeIndex, seats, createNew).Encode(), watch), socket ?? Ct);
            return new Joining(join, session, watch);
        }

        public async Task<Joined> JoinAsync(long playerId, int game = LowCardPays.Id, bool createNew = false)
        {
            var joining = await TryJoinAsync(playerId, game: game, createNew: createNew);
            var joined = Assert.IsType<RoomJoin.Joined>(joining.Join);
            return new Joined(joining.Session, joined.Binding, joining.Watch, joined.Commands);
        }

        /// <summary>A BOOK_ROOM (cmd 315) of a table's own id or of a pool number, as the zone's handler passes it on — of a new session of the player.</summary>
        public async Task<(RoomBooking Booking, Session Session)> BookAsync(long playerId, long roomId)
        {
            var session = new Session(playerId, ++_lastLogin, "user" + playerId, "player" + playerId);
            return (await Rooms.BookAsync(new RoomBookRequest(session, roomId), Ct), session);
        }

        /// <summary>A JoinRoom that names a table's own id.</summary>
        public async Task<Joining> JoinBackAsync(Session session, long tableId)
        {
            var watch = new RecordingWatch(Time);
            return new Joining(await Rooms.JoinAsync(new RoomJoinRequest(session, tableId, watch), Ct), session, watch);
        }

        /// <summary>ONE pass of the real writer, taken once the tables have come to rest: when it wants the next one, or null when nothing of it waits.</summary>
        public async Task<TimeSpan?> WriteAsync()
        {
            await QuietAsync();
            return await Writer!.WorkAsync(Ct);
        }

        /// <summary>
        /// The real writer's passes until nothing of it waits, the clock moved by exactly what each pass asks for: how
        /// long that took on the host's clock. A writer that needs longer than <paramref name="within"/> fails the test.
        /// </summary>
        public async Task<TimeSpan> WrittenWithinAsync(TimeSpan within)
        {
            var took = TimeSpan.Zero;
            while (await WriteAsync() is { } again)
            {
                Assert.True(took + again <= within, $"The registry writer was not done within {within}: after {took} it asks for {again} more.");
                Advance(Paused(again));
                took += again;
            }

            return took;
        }

        /// <summary>The pause a pass of the writer asks for — never none: a writer that wants its next pass at once, with a statement the database did not answer, spins.</summary>
        public static TimeSpan Paused(TimeSpan? again)
        {
            var pause = Assert.NotNull(again);
            Assert.True(pause > TimeSpan.Zero, "The registry writer asks for its next pass at once: it would spin on a database that does not answer.");
            return pause;
        }

        /// <summary>
        /// THE SEAT BOOK AND THE HOST'S MEMORY AGREE (docs/THIET-KE-P6.md §5.8; check V35): no seat row is open that no
        /// seat in memory keeps, no seat in memory is without its open row, and a table's row is open exactly while the
        /// host holds the table.
        /// </summary>
        public async Task AssertBookAgreesWithMemoryAsync()
        {
            await QuietAsync();
            var open = Store.OpenRows;
            var tables = Store.TableIds.ToDictionary(id => id, id => Directory.Find(id) is { Glance.Closed: false } table ? table : null);
            Assert.All(open, row => Assert.True(
                tables[row.Key.TableId]?.Glance.Keeps(row.Id) == true,
                $"Seat row {row.Id} (player {row.Key.PlayerId}, table {row.Key.TableId}) is open and no seat in memory keeps it."));
            foreach (var (id, table) in tables)
            {
                Assert.True(Store.TableIsOpen(id) == table is not null, $"Table {id}: its row is {(Store.TableIsOpen(id) ? "open" : "closed")} and the host {(table is null ? "does not hold" : "holds")} it.");
                Assert.All(table?.Glance.Rows ?? [], row => Assert.True(open.Contains((row, Store.KeyOf(row))) && Store.KeyOf(row).TableId == id, $"A seat of table {id} keeps row {row}, which is not open there."));
            }
        }

        /// <summary>Until no table has a message waiting or in hand: what was sent has been handled.</summary>
        public Task QuietAsync() => StagedClock.InRealTimeAsync(
            () => Directory.Count == 0 || Enumerable.Range(48_000, 400).Select(id => Directory.Find(id)).All(table => table is null || table.Idle),
            () => "The tables never came to rest.");

        public async ValueTask DisposeAsync()
        {
            Directory.Dispose();
            await _stop.CancelAsync();
            _stop.Dispose();
            Meter.Dispose();
            _parts.Dispose();
        }
    }

    private sealed record Joining(RoomJoin Join, Session Session, RecordingWatch Watch);

    private sealed record Joined(Session Session, RoomBinding Binding, RecordingWatch Watch, RoomCommandTable Commands)
    {
        public string? LeaveWords => new TestSeat(Session, Binding, Watch).LeaveWords;
    }

    /// <summary>The meters of one host of these tests.</summary>
    private sealed class TableWorldParts : System.Diagnostics.Metrics.IMeterFactory
    {
        private readonly List<System.Diagnostics.Metrics.Meter> _meters = [];

        public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options)
        {
            var meter = new System.Diagnostics.Metrics.Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }
}
