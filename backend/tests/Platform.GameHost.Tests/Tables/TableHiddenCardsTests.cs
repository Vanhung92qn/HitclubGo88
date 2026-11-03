using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Hidden cards at the frame's layer (docs/THIET-KE-P6.md §5.4, the frame-level half of check V1): a private frame goes
/// to the binding of ITS seat and to nobody else, a frame "for everybody but one" to every binding but that seat's, and a
/// seat that only watches reads the table's plain snapshot, then the round's own snapshot for a watcher (IWatchedRound: the
/// round as everybody sees it). The non-interference check reads no frame's shape at all: whatever a seat is never shown
/// may be anything, and the bytes that seat reads stay the same.
/// </summary>
public sealed class TableHiddenCardsTests
{
    private static readonly long[] Players = [1001, 1002, 1003, 1004];

    /// <summary>
    /// One round of the card toy at a table of four, the same every time but for the cards: three seats are dealt in, the
    /// fourth watches; seats show, come back on new sockets, the clock runs. What every player's sockets read, in order,
    /// in both codecs, BEFORE the round's result.
    /// </summary>
    private static async Task<Dictionary<long, List<string>>> PlayAsync(params int[] cards)
    {
        var game = new LowCardPays();
        game.Faults.Watches = true;
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4, random: new ScriptedRandom(cards));
        var seats = new Dictionary<long, List<TestSeat>>();
        foreach (var player in Players)
        {
            seats[player] = [await world.SitAsync(player)];
        }

        await world.PastQuietAsync();
        await world.ReadyAsync(seats[1002][0]);
        await world.ReadyAsync(seats[1003][0]);
        await world.ReadyAsync(seats[1001][0]);

        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.SayAsync(seats[1002][^1], LowCardPays.Show);
        seats[1001].Add(await world.RejoinAsync(seats[1001][^1]));
        await world.AdvanceAsync(TimeSpan.FromSeconds(2));
        await world.SayAsync(seats[1003][^1], LowCardPays.Show);
        seats[1004].Add(await world.RejoinAsync(seats[1004][^1]));
        seats[1003].Add(await world.RejoinAsync(seats[1003][^1]));
        await world.SayAsync(seats[1001][^1], LowCardPays.Show);
        await world.SayAsync(seats[1003][^1], LowCardPays.Show);
        seats[1002].Add(await world.RejoinAsync(seats[1002][^1]));
        await world.AdvanceAsync(LowCardPays.TableClock);

        // The round ended in its settlement, as every round does: after this point the cards are everybody's to see.
        Assert.Single(seats[1004][^1].Watch.Of(LowCardPays.Result));
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));

        // The seat that watches was shown the round twice — when the deal left it out, and when it came back — as a watcher.
        Assert.Equal([1004L, 1004L], game.Faults.Watched);
        return Players.ToDictionary(
            player => player,
            player => seats[player]
                .SelectMany(seat => seat.Watch.Frames.Select((frame, index) => (frame, index, seat.Watch)))
                .TakeWhile(told => !IsResult(told.frame))
                .Select(told => Convert.ToHexString(told.Watch.Bytes[told.index]) + "|" + Convert.ToHexString(told.Watch.JsonBytes[told.index]))
                .ToList());
    }

    private static bool IsResult(JsonNode frame) => frame[1] is JsonObject body && (long?)body["cmd"] == LowCardPays.Result;

    [Theory]
    // The cards of the three seats of the deal, twice: what the player named never sees is different the second time.
    [InlineData(1001, new[] { 20, 31, 9 }, new[] { 20, 44, 2 })]
    [InlineData(1002, new[] { 20, 31, 9 }, new[] { 5, 31, 50 })]
    [InlineData(1003, new[] { 20, 31, 9 }, new[] { 51, 0, 9 })]
    [InlineData(1004, new[] { 20, 31, 9 }, new[] { 1, 2, 3 })]
    public async Task Whatever_the_cards_a_seat_is_never_shown_are_the_bytes_that_seats_sockets_read_before_the_result_are_the_same(long player, int[] cards, int[] others)
    {
        var first = await PlayAsync(cards);
        var second = await PlayAsync(others);

        Assert.Equal(first[player], second[player]);

        // The check saw what it claims: the seat's own hand and its view on coming back (a seat of the deal), the plain
        // snapshot and the round's snapshot for a watcher twice (the seat that watches), and what the others did — and the
        // runs DID differ for somebody else.
        Assert.True(first[player].Count >= (player == 1004 ? 7 : 8), $"player {player} read {first[player].Count} frames before the result");
        Assert.Contains(Players, other => other != player && !first[other].SequenceEqual(second[other]));
    }

    [Fact]
    public async Task A_seat_that_watches_reads_the_tables_plain_snapshot_when_it_comes_back_and_the_game_is_asked_for_no_view_of_it()
    {
        var game = new LowCardPays();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var watching = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        var back = await world.RejoinAsync(watching);
        var dealt = await world.RejoinAsync(guest);

        var snapshot = back.Watch.Of(TableWire.Snapshot).Single();
        Assert.Equal(["cmd", "b", "gS", "rmT", "aid", "Mu", "hpwd", "tfeg", "ps"], snapshot.Select(pair => pair.Key));
        Assert.Equal(3, (long)snapshot["gS"]!);
        Assert.Equal([1], game.Faults.Viewed);
        Assert.Equal(3, (long)dealt.Watch.Of(TableWire.Snapshot).Single()["card"]!);
    }

    [Fact]
    public async Task A_round_that_answers_with_the_view_of_another_seat_fails_that_join_back_and_nothing_of_the_view_is_told()
    {
        var game = new TakeTurns();
        await using var world = await TableWorld.CreateAsync(game, stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        // A wrong game: asked for the guest's view, it hands out a frame that names the OWNER's seat (the guest's cards in it).
        var ownerRead = owner.Watch.Frames.Count;
        game.Faults.ViewNames = _ => owner.Place;
        var back = await world.TryRejoinAsync(guest);

        // The join back failed (its socket is closed and comes again); the frame went to nobody.
        Assert.Null(back);
        Assert.Equal(ownerRead, owner.Watch.Frames.Count);
        Assert.Equal(1, world.Meter.Sum("tables.command.faults"));
        Assert.False(world.Table.Glance.Closed);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");

        // The seat is exactly as it was (review FC-6): the socket that worked still holds it - its watch is not
        // cancelled, and its next move reaches the rules - and the watch of the join that failed was told nothing, then
        // or afterwards: not the snapshot, not a frame of the round, not a frame of the seat itself.
        Assert.False(guest.Watch.Cancelled);
        Assert.Empty(world.LastJoinBack!.Frames);
        game.Faults.ViewNames = null;
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        Assert.Equal(["1001", "1002"], guest.Watch.Of(TakeTurns.Took).Select(took => (string)took["uid"]!));
        Assert.Empty(guest.Errors);
        Assert.Empty(world.LastJoinBack.Frames);
        Assert.Equal(0, world.Meter.Sum("tables.machine.turns"));
    }

    // ---- The audience itself: who hears a narration is decided in one function.

    [Fact]
    public void A_private_frame_reaches_its_seats_binding_alone_a_frame_for_all_but_one_everybody_else_and_a_public_one_everybody()
    {
        var audience = new TableAudience(tableId: 77, places: 4);
        var watches = Enumerable.Range(0, 4).Select(_ => new RecordingWatch()).ToArray();
        var bindings = new[] { audience.Bind(0, 1001, watches[0]), audience.Bind(1, 1002, watches[1]), audience.Bind(3, 1004, watches[3]) };
        ImmutableArray<DealtSeat> deal = [new(0, 1001), new(1, 1002)];

        var telling = TableAudience.Prepare(
            [
                new Narration.Private(new ToySeatFrame(1, new JsonObject { ["cmd"] = 901, ["card"] = 44 })),
                new Narration.AllExcept(1, new ToyFrame(new JsonObject { ["cmd"] = 902 })),
                new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = 903 })),
            ],
            deal);
        audience.Deliver(telling);

        Assert.Equal([902L, 903L], watches[0].Commands);
        Assert.Equal([901L, 903L], watches[1].Commands);
        Assert.Empty(watches[2].Frames);
        Assert.Equal([902L, 903L], watches[3].Commands);
        Assert.All(watches[1].Named, named => Assert.Same(bindings[1], named));

        // A private frame for a seat that is not of the deal is a fault of the game: nothing of the step is made ready.
        Assert.Throws<InvalidOperationException>(() => TableAudience.Prepare(
            [new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = 903 })), new Narration.Private(new ToySeatFrame(3, new JsonObject { ["cmd"] = 901, ["card"] = 1 }))],
            deal));
        Assert.Equal(2, watches[3].Frames.Count);
    }

    [Fact]
    public void A_binding_is_known_by_what_it_IS_not_by_what_it_says_and_a_seat_bound_anew_drops_what_waited_for_the_old_one()
    {
        var audience = new TableAudience(tableId: 77, places: 2);
        var old = new RecordingWatch();
        var first = audience.Bind(1, 1002, old);
        Assert.Equal(1, audience.SeatOf(first));
        Assert.Null(audience.SeatOf(new RoomBinding(77, 1, 1002)));
        Assert.Null(audience.SeatOf(new RoomBinding(78, 1, 1002)));
        Assert.Null(audience.SeatOf(new RoomBinding(77, 9, 1002)));

        var fresh = new RecordingWatch();
        var second = audience.Bind(1, 1002, fresh);

        Assert.True(old.Cancelled);
        Assert.Null(audience.SeatOf(first));
        Assert.Equal(1, audience.SeatOf(second));
        audience.Tell(1, TableFrames.Error("x"));
        Assert.Empty(old.Frames);
        Assert.Single(fresh.Frames);

        // The seat is taken away: the last frame is told through the binding that was current, and then there is none.
        audience.Seal(1, TableFrames.SeatTaken("bye"));
        Assert.True(fresh.Sealed);
        Assert.Same(second, fresh.Named[^1]);
        Assert.Null(audience.Of(1));
        audience.Tell(1, TableFrames.Error("y"));
        Assert.Equal(2, fresh.Frames.Count);
        Assert.Equal([5L, 4L], fresh.Frames.Select(frame => (long)frame[0]!));
    }
}
