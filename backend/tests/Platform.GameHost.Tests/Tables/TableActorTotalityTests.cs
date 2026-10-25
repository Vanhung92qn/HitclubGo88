using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A player's input never ends a round (docs/THIET-KE-P6.md §5.2, check V31). Three layers: what does not come from a seat
/// of the deal through its current binding never reaches a game's rules; a game's rules answer anything with a step or a
/// refusal; and whatever still throws while a player's message is handled is the failure of THAT message — the round is
/// swapped only when a whole step succeeded, the sender reads "busy", and the table goes on. The fuzz at the end fires
/// tens of thousands of arbitrary frames at tables that STAY in mid-round — the clock moving under them, several
/// messages in the mailbox at once, seats dropping, coming back and asking to leave in between — and compares each
/// with a twin that got everything but the garbage (review FC-10).
/// </summary>
public sealed class TableActorTotalityTests
{
    /// <summary>The seeds of the fuzz: a CI run plays 3 seeds × 40 rounds × 250 frames = 30,000 frames, every one at a table in mid-round. Deterministic: a failure names its seed, its round and its step.</summary>
    private static readonly int[] FuzzSeeds = [20261010, 4, 977];

    private const int FuzzRounds = 40;
    private const int FuzzFrames = 250;

    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest)> InMidRoundAsync(ToyFaults faults)
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        return (world, owner, guest);
    }

    [Fact]
    public async Task A_command_whose_handling_throws_fails_alone_the_sender_reads_busy_and_the_round_goes_on_as_it_was()
    {
        var faults = new ToyFaults();
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;
        var guestRead = guest.Watch.Frames.Count;

        // The game's rules throw on this command — with a message that names a card, as real rules' messages do.
        faults.Handle = (_, _) => new InvalidOperationException("the ace of spades is not in hand");
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        faults.Handle = null;

        // That command failed: its sender reads "busy", nobody else reads anything, and nothing was voided or closed.
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Equal(guestRead, guest.Watch.Frames.Count);
        Assert.False(world.Table.Glance.Closed);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "settle" or "quarantine");
        Assert.Equal((1, 0), (world.Meter.Sum("tables.command.faults"), world.Meter.Sum("tables.actor.faults")));

        // The line names the fault's type and place, the table, the round, the player and the command — never its message.
        var error = Assert.Single(world.Log.Errors);
        Assert.Contains("System.InvalidOperationException", error, StringComparison.Ordinal);
        Assert.Contains("player 1001", error, StringComparison.Ordinal);
        Assert.Contains("command 900", error, StringComparison.Ordinal);
        Assert.DoesNotContain("spades", error, StringComparison.Ordinal);

        // The round is the value it was: the same turn, under the same clock (it comes due 4 s after the deal, not later).
        await world.AdvanceAsync(TakeTurns.Turn - TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(1));
        Assert.Empty(guest.Watch.Of(TakeTurns.Took));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal("1001", (string)guest.Watch.Of(TakeTurns.Took).Single()["uid"]!);
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        Assert.Equal(2, guest.Watch.Of(TakeTurns.Took).Count);
    }

    public static TheoryData<string> WrongSteps => ["no round after it", "an end that does not balance", "an end that takes more than the hold", "an end that leaves a seat out",
        "a frame of its own for a seat that is not of the deal", "a clock for a seat that is not of the deal", "a clock of no time", "a frame the client cannot hold",
        "a round that goes on with no clock", "an end whose rake is not the sum of its seats' rake", "an end with a rake below zero at a seat",];

    private static RoundStep.Moved Wrong(string what, ITableRound round, int stranger)
    {
        var record = new RoundRecord(1, new byte[] { 1 });
        var result = new NoResult();
        var frame = new ToyFrame(new JsonObject { ["cmd"] = 913, ["uid"] = "1001" });
        var none = new ClockRequest.None();

        // A clock that is RIGHT, for a step that is wrong in something else: each step fails for its own reason.
        var clock = new ClockRequest.For(0, TimeSpan.FromSeconds(1), new ClockToken(9));
        return what switch
        {
            "no round after it" => new RoundStep.Moved(null!, [], none, null, null),
            "an end that does not balance" => new RoundStep.Moved(round, [], none, null, new RoundEnd([new(0, 100, 0), new(1, -50, 0)], 100, 0, TimeSpan.FromSeconds(5), record, null, result)),
            "an end that takes more than the hold" => new RoundStep.Moved(round, [], none, null, new RoundEnd([new(0, 301, 0), new(1, -301, 0)], 300, 0, TimeSpan.FromSeconds(5), record, null, result)),
            "an end that leaves a seat out" => new RoundStep.Moved(round, [], none, null, new RoundEnd([new(0, 0, 0)], 0, 0, TimeSpan.FromSeconds(5), record, null, result)),
            "a frame of its own for a seat that is not of the deal" => new RoundStep.Moved(round, [new Narration.Public(frame), new Narration.Private(new ToySeatFrame(stranger, new JsonObject { ["cmd"] = 911, ["secret"] = 1 }))], clock, null, null),
            "a clock for a seat that is not of the deal" => new RoundStep.Moved(round, [new Narration.Public(frame)], new ClockRequest.For(stranger, TimeSpan.FromSeconds(1), new ClockToken(9)), null, null),
            "a clock of no time" => new RoundStep.Moved(round, [new Narration.Public(frame)], new ClockRequest.For(0, TimeSpan.Zero, new ClockToken(9)), null, null),
            // Balanced with what the seats paid (98 + 2 = 100) and saying another rake; and a seat paid a rake below zero
            // that the nets make up for. Nothing but the two checks of the rake itself stops either.
            "an end whose rake is not the sum of its seats' rake" => new RoundStep.Moved(round, [], none, null, new RoundEnd([new(0, 98, 2), new(1, -100, 0)], 100, 1, TimeSpan.FromSeconds(5), record, null, result)),
            "an end with a rake below zero at a seat" => new RoundStep.Moved(round, [], none, null, new RoundEnd([new(0, 102, -2), new(1, -100, 0)], 100, -2, TimeSpan.FromSeconds(5), record, null, result)),
            "a frame the client cannot hold" => new RoundStep.Moved(round, [new Narration.Public(frame), new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = 913, ["n"] = 9_007_199_254_740_993 }))], clock, null, null),

            // Not over, and nothing that would ever end it: the seat to act may have nobody behind it.
            _ => new RoundStep.Moved(round, [new Narration.Public(frame)], none, null, null),
        };
    }

    [Theory]
    [MemberData(nameof(WrongSteps))]
    public async Task A_wrong_step_answered_to_a_players_command_is_that_commands_failure_and_nothing_of_it_is_told_or_kept(string what)
    {
        var faults = new ToyFaults();
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;
        var viewer = await world.SitAsync(1003);
        var read = (owner.Watch.Frames.Count, guest.Watch.Frames.Count, viewer.Watch.Frames.Count);

        faults.HandleStep = round => Wrong(what, round, stranger: viewer.Place);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        faults.HandleStep = null;

        // Not one frame of the step went out — not even those before the one that was wrong — and the sender reads "busy".
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Equal((read.Item1 + 1, read.Item2, read.Item3), (owner.Watch.Frames.Count, guest.Watch.Frames.Count, viewer.Watch.Frames.Count));
        Assert.False(world.Table.Glance.Closed);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "settle");
        Assert.Equal((1, 0), (world.Meter.Sum("tables.command.faults"), world.Meter.Sum("tables.actor.faults")));

        // The round goes on from where it was: the owner's turn still.
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        Assert.Equal("1001", (string)guest.Watch.Of(TakeTurns.Took).Single()["uid"]!);
    }

    [Theory]
    [MemberData(nameof(WrongSteps))]
    public async Task The_same_wrong_step_answered_to_the_rounds_own_clock_is_a_fault_of_the_table_and_its_round_is_voided(string what)
    {
        var faults = new ToyFaults();
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;
        var viewer = await world.SitAsync(1003);

        faults.ElapsedStep = round => Wrong(what, round, stranger: viewer.Place);
        await world.AdvanceAsync(TakeTurns.Turn);

        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(guest.Watch.Of(TakeTurns.Took));
        Assert.Empty(viewer.Watch.Of(TakeTurns.Secret));
        Assert.Equal((0, 1), (world.Meter.Sum("tables.command.faults"), world.Meter.Sum("tables.actor.faults")));
    }

    [Fact]
    public async Task A_round_that_answers_its_own_clock_by_keeping_it_has_no_clock_left_and_is_a_fault_of_the_table()
    {
        var faults = new ToyFaults();
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;

        // "Keep" is right for a command that ends no turn. For the clock that just came due there is nothing to keep:
        // the round would stand in "playing" with no clock and no end, for as long as its seats stay.
        faults.ElapsedStep = round => new RoundStep.Moved(round, [new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = 915, ["uid"] = "1001" }))], new ClockRequest.Keep(), null, null);
        await world.AdvanceAsync(TakeTurns.Turn);

        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));
        Assert.Empty(guest.Watch.Of(915));
        Assert.Equal((0, 1), (world.Meter.Sum("tables.command.faults"), world.Meter.Sum("tables.actor.faults")));
    }

    [Fact]
    public async Task A_command_that_ends_no_turn_keeps_the_clock_that_runs_and_the_round_goes_on_under_it()
    {
        var faults = new ToyFaults();
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;

        // The other side of the same check: "keep" with a clock running is a step like any other.
        faults.HandleStep = round => new RoundStep.Moved(round, [new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = 915, ["uid"] = "1001" }))], new ClockRequest.Keep(), null, null);
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        faults.HandleStep = null;

        Assert.Empty(owner.Errors);
        Assert.Single(guest.Watch.Of(915));
        Assert.Equal(0, world.Meter.Sum("tables.command.faults"));

        // The clock is the one the deal started: it comes due 4 s after the deal, not 4 s after the command.
        await world.AdvanceAsync(TakeTurns.Turn - TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(1));
        Assert.Empty(guest.Watch.Of(TakeTurns.Took));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Single(guest.Watch.Of(TakeTurns.Took));
    }

    [Fact]
    public async Task What_does_not_come_from_a_seat_of_the_deal_through_its_current_binding_never_reaches_a_games_rules()
    {
        var faults = new ToyFaults();
        var reached = 0;
        faults.Handle = (_, _) =>
        {
            reached++;
            return null;
        };
        var (world, owner, guest) = await InMidRoundAsync(faults);
        await using var _ = world;
        var viewer = await world.SitAsync(1003);
        var replaced = guest;
        guest = await world.RejoinAsync(guest);
        var move = new JsonObject { ["n"] = 2 };

        // A seat that watches; a socket that was replaced; a binding of another table; a binding nobody ever made.
        await world.SayAsync(viewer, TakeTurns.Take, move.DeepClone().AsObject());
        await world.SayAsync(replaced, TakeTurns.Take, move.DeepClone().AsObject());
        var elsewhere = world.Open();
        var stranger = await world.SitAsync(2001, at: elsewhere);
        world.Table.TryPost(new RoomCommandReceived(stranger.Binding, TakeTurns.Take, move.DeepClone().AsObject()));
        world.Table.TryPost(new RoomCommandReceived(new RoomBinding(world.Table.TableId, owner.Place, owner.PlayerId), TakeTurns.Take, move.DeepClone().AsObject()));
        // A command no game of this table has, and the frame's own in mid-round.
        await world.SayAsync(owner, 253, move.DeepClone().AsObject());
        await world.SayAsync(guest, TableWire.Ready);
        await world.DrainAsync();

        Assert.Equal(0, reached);
        Assert.Empty(owner.Errors);
        Assert.Empty(guest.Watch.Of(TakeTurns.Took));
        Assert.Equal(3, world.Meter.Sum("tables.moves", "dropped: not bound"));
        Assert.Equal(2, world.Meter.Sum("tables.moves", "dropped: not in a round"));
        Assert.Equal(1, world.Meter.Sum("tables.moves", "dropped: not waiting"));

        // The real seat's real move is the first thing the rules see.
        await world.SayAsync(owner, TakeTurns.Take, move);
        Assert.Equal(1, reached);
    }

    // ---- V31: the fuzz.

    [Fact]
    public async Task Arbitrary_frames_fired_at_tables_in_mid_round_end_no_round_and_change_nothing_but_what_the_valid_moves_among_them_change()
    {
        var tally = new FuzzTally();
        foreach (var seed in FuzzSeeds)
        {
            var random = new Random(seed);
            for (var round = 0; round < FuzzRounds; round++)
            {
                var deal = random.Next();
                var fuzzed = await FuzzedTable.StartAsync(deal);
                var clean = await FuzzedTable.StartAsync(deal);
                await using var first = fuzzed.World;
                await using var second = clean.World;
                var where = $"seed {seed}, round {round}";

                for (var frames = 0; frames < FuzzFrames;)
                {
                    frames += await FuzzStepAsync(random, fuzzed, clean, tally, $"{where}, after {frames} frame(s)");
                }

                await FinishAndCompareAsync(fuzzed, clean, tally, where);
            }
        }

        // The run saw what it claims. Every frame was fired at a table IN MID-ROUND (a step asserts it before it posts);
        // thousands of them reached a game's rules and were refused there; the clock moved under them and the machine
        // played; the mailbox held several messages at once; and seats left, dropped and came back in between.
        Assert.True(tally.Frames >= FuzzSeeds.Length * FuzzRounds * FuzzFrames, $"{tally.Frames} frames");
        Assert.True(tally.RefusedByTheRules >= 2_000, $"{tally.RefusedByTheRules} garbage frames reached a game's rules");
        Assert.True(tally.Shared >= 250, $"{tally.Shared} well-formed moves");
        Assert.True(tally.Garbage > tally.Shared * 10, $"{tally.Garbage} garbage frames, {tally.Shared} well-formed moves");
        Assert.True(tally.MovesByPlayers >= FuzzSeeds.Length * FuzzRounds && tally.MovesByTheMachine >= FuzzSeeds.Length * FuzzRounds, $"{tally.MovesByPlayers} moves of players, {tally.MovesByTheMachine} of the machine, in mid-stream");
        Assert.True(tally.ClockMoves >= 2_000 && tally.MovesRacingTheClock >= 20, $"the clock moved {tally.ClockMoves} times; {tally.MovesRacingTheClock} time(s) a well-formed move waited in the mailbox behind a clock that had come due");
        Assert.True(tally.DrainsOfSeveral >= 5_000, $"{tally.DrainsOfSeveral} drains of a mailbox that held several messages");
        Assert.True(tally.Detaches >= 250 && tally.JoinsBack >= 400 && tally.Leaves >= 300 && tally.SitsAgain >= 80, $"{tally.Detaches} detaches, {tally.JoinsBack} joins back, {tally.Leaves} leaves, {tally.SitsAgain} seats taken again");
    }

    /// <summary>
    /// One step of the fuzz, on a table and its twin: maybe the clock moves (what comes due waits in the internal lane),
    /// then one to three things are posted — frames, mostly garbage, and now and then a seat that drops, comes back or
    /// asks to leave — and only then do the tables take their turns. The twin gets everything that is NOT garbage: the
    /// clock, the seats' comings and goings, and every well-formed move of a seat of the deal through its current binding
    /// (in turn or not). Returns the number of frames posted.
    /// </summary>
    private static async Task<int> FuzzStepAsync(Random random, FuzzedTable fuzzed, FuzzedTable clean, FuzzTally tally, string where)
    {
        FuzzedTable[] both = [fuzzed, clean];

        // Mid-round, both of them, before anything of this step is posted.
        var taken = clean.Game.Faults.Taken.Count;
        Assert.True(fuzzed.World.Table.Glance.InPlay && clean.World.Table.Glance.InPlay && taken < FuzzedTable.Turns && fuzzed.World.Store.Calls.All(call => call.What != "settle"), where);

        // The seat that watches left earlier: now and then it sits down again (a new seat, a new row).
        if (!fuzzed.Seated(FuzzedTable.Viewer) && random.Next(100) < 25)
        {
            foreach (var side in both)
            {
                side.Bound(FuzzedTable.Viewer, await side.World.SitAsync(FuzzedTable.Viewer));
            }

            tally.SitsAgain++;
        }

        // The round must still be on when the stream ends: this step may take what is left before the LAST turn, no more.
        var room = FuzzedTable.Turns - 1 - taken;
        var clockMoved = false;
        var race = false;
        if (room >= 1 && random.Next(100) < 30)
        {
            // Under four seconds: one clock at most comes due in a step. After a long stretch, every other time, the
            // seat whose turn it WAS moves in the same breath: its move waits behind a clock that may have come due.
            var far = random.Next(100) < 15;
            var by = TimeSpan.FromMilliseconds(far ? random.Next(1_000, 3_900) : random.Next(1, 60));
            race = far && random.Next(2) == 0;
            foreach (var side in both)
            {
                side.World.Time.Advance(by);
                side.World.Clock.FireDue();
            }

            room--;
            clockMoved = true;
            tally.ClockMoves++;
        }

        var errorsBefore = FuzzedTable.Players.ToDictionary(player => player, player => (Fuzzed: fuzzed.Errors(player), Clean: clean.Errors(player)));
        var echoesBefore = fuzzed.OwnReadyEchoes(FuzzedTable.Viewer);
        var expectedErrors = new Dictionary<long, int>();
        var expectedEchoes = 0;
        var posted = 0;
        var frames = 0;
        var shared = 0;
        var joins = new List<(long Player, PendingJoin Fuzzed, PendingJoin Clean)>();
        var leaves = new List<(long Player, TableAsk<LeaveAnswer> Fuzzed, TableAsk<LeaveAnswer> Clean)>();
        var text = new List<string>();

        for (var things = 1 + random.Next(3); things > 0; things--)
        {
            var pick = random.Next(100);
            var player = FuzzedTable.Players[random.Next(FuzzedTable.Players.Length)];
            var comingBack = joins.Any(join => join.Player == player);
            if (pick < 2 && fuzzed.Current(player) is not null)
            {
                // The socket ended: the gateway kills its watch and tells the table.
                foreach (var side in both)
                {
                    var seat = side.Current(player)!;
                    seat.Watch.Cancel();
                    side.World.Table.Post(new BindingDetached(seat.Binding));
                    side.Unbound(player);
                }

                // The table's own lane goes first, and the watch is dead already: what this step posted for the player
                // BEFORE its socket ended is handled after it — through a binding that holds nothing — and answered to nobody.
                tally.RefusedByTheRules -= expectedErrors.GetValueOrDefault(player);
                expectedErrors.Remove(player);
                expectedEchoes = player == FuzzedTable.Viewer ? 0 : expectedEchoes;
                tally.Detaches++;
                posted++;
                text.Add($"detach {player}");
            }
            else if (pick < 4 && fuzzed.Seated(player) && !comingBack)
            {
                // A new socket of the player. Its binding is known only when the table has answered: whatever this step
                // still sends for the player goes through bindings that hold nothing any more.
                var pending = both.Select(side => side.World.PostRejoin(side.Last(player))).ToArray();
                foreach (var side in both)
                {
                    side.Unbound(player);
                }

                joins.Add((player, pending[0], pending[1]));
                tally.JoinsBack++;
                posted++;
                text.Add($"join back {player}");
            }
            else if (pick < 6 && !comingBack)
            {
                // LeaveRoom, from the seat's own socket or — the seat having none — from one bound to nothing.
                var asks = both.Select(side => side.World.PostLeave(side.Last(player).Session, side.Current(player)?.Binding)).ToArray();
                leaves.Add((player, asks[0], asks[1]));
                if (player == FuzzedTable.Viewer)
                {
                    // A seat that watches may go at any moment; a seat of the deal may not (this game lets none go).
                    foreach (var side in both)
                    {
                        side.Gone(player);
                    }
                }

                tally.Leaves++;
                posted++;
                text.Add($"leave {player}");
            }
            else
            {
                var (sender, command, body) = fuzzed.NextFrame(random, inTurn: FuzzedTable.Players[taken % 3], aimed: room > 0, now: race);
                race = false;
                var current = sender is not null && ReferenceEquals(fuzzed.Current(sender.PlayerId), sender);
                var ofTheDeal = current && sender!.PlayerId != FuzzedTable.Viewer;
                if (ofTheDeal && FuzzedTable.IsWellFormedMove(command, body) && room == 0)
                {
                    // One move too many for a round that must outlast the stream: it becomes garbage (three keys).
                    body["x"] = 1;
                }

                var target = sender ?? fuzzed.Outsider(random);
                text.Add($"{target.PlayerId}{(current ? "" : " (bound to nothing)")} sends {command} {body.ToJsonString()}");
                fuzzed.World.Table.TryPost(new RoomCommandReceived(target.Binding, command, body));
                posted++;
                frames++;
                if (ofTheDeal && FuzzedTable.IsWellFormedMove(command, body))
                {
                    // Not garbage: the twin gets it too, through the same player's binding there. In turn it is a move;
                    // out of turn — or behind a clock that came due in this very drain — the rules refuse it, on both.
                    clean.World.Table.TryPost(new RoomCommandReceived(clean.Current(sender!.PlayerId)!.Binding, command, body.DeepClone().AsObject()));
                    room--;
                    shared++;
                }
                else
                {
                    tally.Garbage++;
                    if (ofTheDeal && command == TakeTurns.Take)
                    {
                        // It reaches the rules — a seat of the deal, the game's own command — and is refused there.
                        expectedErrors[sender!.PlayerId] = expectedErrors.GetValueOrDefault(sender.PlayerId) + 1;
                        tally.RefusedByTheRules++;
                    }
                    else if (current && sender!.PlayerId == FuzzedTable.Viewer && command == TableWire.Ready)
                    {
                        // A seat that watches says "ready" for the next round: its own page hears it at once.
                        expectedEchoes++;
                    }
                }
            }
        }

        tally.Frames += frames;
        tally.Shared += shared;
        tally.DrainsOfSeveral += posted > 1 ? 1 : 0;
        await fuzzed.World.DrainAsync();
        await clean.World.DrainAsync();
        foreach (var side in both)
        {
            side.SettleOutsiders();
        }

        // A clock that came due in this very drain went first (the internal lane): a well-formed move posted with it
        // was handled BEHIND the machine's.
        tally.MovesRacingTheClock += clockMoved && shared > 0 && clean.Game.Faults.Taken.Skip(taken).Any(move => move.Machine) ? 1 : 0;
        var said = $"{where}: [{string.Join("; ", text)}]";

        // Whoever came back is bound again, on both tables or on neither; whoever asked to leave was answered alike.
        foreach (var (player, onFuzzed, onClean) in joins)
        {
            var seats = (Fuzzed: await fuzzed.World.JoinedAsync(onFuzzed), Clean: await clean.World.JoinedAsync(onClean));
            Assert.True(seats.Fuzzed is not null && seats.Clean is not null, $"{said}: player {player} did not come back");
            fuzzed.Bound(player, seats.Fuzzed);
            clean.Bound(player, seats.Clean);
        }

        foreach (var (player, onFuzzed, onClean) in leaves)
        {
            var answers = (Fuzzed: (await fuzzed.World.AnswerOfAsync(onFuzzed)).Answer, Clean: (await clean.World.AnswerOfAsync(onClean)).Answer);
            Assert.True(answers.Fuzzed == answers.Clean && answers.Fuzzed is { } answer && answer.Left == (player == FuzzedTable.Viewer), $"{said}: the leave of {player} was answered {answers}");
        }

        // The game is where the twin's is: the same moves, by the same seats, the same of them the machine's.
        Assert.True(clean.Game.Faults.Taken.SequenceEqual(fuzzed.Game.Faults.Taken), $"{said}: the rounds differ — [{string.Join(", ", fuzzed.Game.Faults.Taken)}] against [{string.Join(", ", clean.Game.Faults.Taken)}]");

        // Frame by frame: what the twin's sockets read for the well-formed moves, plus one refusal for each garbage
        // frame that a refusal answers, for its sender alone — and one echo for each "ready" of the seat that watches.
        foreach (var player in FuzzedTable.Players)
        {
            var errors = (Fuzzed: fuzzed.Errors(player) - errorsBefore[player].Fuzzed, Clean: clean.Errors(player) - errorsBefore[player].Clean);
            Assert.True(errors.Fuzzed == errors.Clean + expectedErrors.GetValueOrDefault(player), $"{said}: player {player} read {errors.Fuzzed} error(s); its twin read {errors.Clean}");
        }

        var echoes = fuzzed.OwnReadyEchoes(FuzzedTable.Viewer) - echoesBefore;
        Assert.True(echoes == expectedEchoes, $"{said}: {echoes} echo(es) of its own ready were told to the seat that watches");
        return frames;
    }

    /// <summary>
    /// The stream is over and the round is still on: the clock plays it out on both tables, and then everything is
    /// compared — the money, the settlement, and every frame every socket of every player ever read.
    /// </summary>
    private static async Task FinishAndCompareAsync(FuzzedTable fuzzed, FuzzedTable clean, FuzzTally tally, string where)
    {
        var moves = clean.Game.Faults.Taken;
        Assert.True(moves.Count < FuzzedTable.Turns, where);
        tally.MovesByPlayers += moves.Count(move => !move.Machine);
        tally.MovesByTheMachine += moves.Count(move => move.Machine);

        for (var turns = 0; turns < FuzzedTable.Turns && clean.World.Store.Calls.All(call => call.What != "settle"); turns++)
        {
            await fuzzed.World.AdvanceAsync(TakeTurns.Turn + TablePolicy.Default.SnapshotQuiet);
            await clean.World.AdvanceAsync(TakeTurns.Turn + TablePolicy.Default.SnapshotQuiet);
        }

        // No fault of any kind, no round ended but by its settlement, no coin lost.
        Assert.True(fuzzed.World.Meter.Sum("tables.actor.faults") == 0 && fuzzed.World.Meter.Sum("tables.command.faults") == 0, where);
        Assert.True(!fuzzed.World.Table.Glance.Closed, where);
        Assert.DoesNotContain(fuzzed.World.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Empty(fuzzed.World.Log.Errors);
        Assert.Equal(clean.World.Store.Total, fuzzed.World.Store.Total);
        Assert.Equal(CardRoundStatus.Settled, clean.World.Store.StatusOf(clean.World.Store.Rounds.Single()));
        Assert.Equal(clean.World.Store.Rounds.Select(clean.World.Store.StatusOf), fuzzed.World.Store.Rounds.Select(fuzzed.World.Store.StatusOf));
        Assert.Equal(
            clean.World.Store.Calls.Where(call => call.What == "settle").Select(call => string.Join(';', ((SettleRequest)call.Request!).Seats)),
            fuzzed.World.Store.Calls.Where(call => call.What == "settle").Select(call => string.Join(';', ((SettleRequest)call.Request!).Seats)));
        Assert.Equal(clean.Game.Faults.Taken, fuzzed.Game.Faults.Taken);

        // Every socket every player ever had read exactly what its twin read at the table that got no garbage — plus the
        // refusals of its own garbage (counted step by step) and, for the seat that watches, the echoes of its "ready".
        foreach (var player in FuzzedTable.Players)
        {
            var mine = fuzzed.Watches(player);
            var twins = clean.Watches(player);
            Assert.True(mine.Count == twins.Count, $"{where}, player {player}");
            for (var socket = 0; socket < mine.Count; socket++)
            {
                Assert.Equal(
                    twins[socket].Frames.Where(told => !IsError(told)).Select(told => told.ToJsonString()),
                    mine[socket].Frames.Where(told => !IsError(told) && !(player == FuzzedTable.Viewer && IsOwnReady(told, player))).Select(told => told.ToJsonString()));
                Assert.Equal((twins[socket].Cancelled, twins[socket].Sealed), (mine[socket].Cancelled, mine[socket].Sealed));
            }
        }

        // And a socket that holds nothing here read nothing from the moment it held nothing.
        foreach (var (seat, read) in fuzzed.Outsiders)
        {
            Assert.True(seat.Watch.Frames.Count == read, $"{where}: a socket of player {seat.PlayerId} that was bound to nothing read {seat.Watch.Frames.Count - read} frame(s)");
        }
    }

    private static bool IsError(JsonNode frame) => frame[1] is JsonObject body && body["cmd"] is JsonValue cmd && cmd.TryGetValue<long>(out var command) && command == TableWire.Error;

    private static bool IsOwnReady(JsonNode frame, long playerId) =>
        frame[1] is JsonObject body && body["cmd"] is JsonValue cmd && cmd.TryGetValue<long>(out var command) && command == TableWire.Ready && (string?)body["uid"] == TableWire.Uid(playerId);

    /// <summary>A result that is never asked for: a wrong end never gets as far as its settlement.</summary>
    private sealed class NoResult : IRoundResult
    {
        public TableFrame Tell(ImmutableArray<SeatPayout> settled) => throw new InvalidOperationException("A wrong end was settled.");
    }

    /// <summary>What the fuzz did, counted: the run asserts at its end that it saw what it claims.</summary>
    private sealed class FuzzTally
    {
        public int Frames { get; set; }

        /// <summary>Frames only the fuzzed table got.</summary>
        public int Garbage { get; set; }

        /// <summary>Well-formed moves of a seat of the deal through its current binding: both tables got them.</summary>
        public int Shared { get; set; }

        /// <summary>Garbage that reached a game's rules: the game's command, from a seat of the deal, through its current binding.</summary>
        public int RefusedByTheRules { get; set; }

        public int ClockMoves { get; set; }

        /// <summary>Well-formed moves posted behind a clock moved in the same step: the internal lane goes first.</summary>
        public int MovesRacingTheClock { get; set; }

        /// <summary>Drains of a mailbox that held more than one message.</summary>
        public int DrainsOfSeveral { get; set; }

        public int Detaches { get; set; }

        public int JoinsBack { get; set; }

        public int Leaves { get; set; }

        public int SitsAgain { get; set; }

        /// <summary>Moves the rounds took while frames were being fired at them.</summary>
        public int MovesByPlayers { get; set; }

        public int MovesByTheMachine { get; set; }
    }

    /// <summary>
    /// One table of the turn game in mid-round — three seats of the deal and one that watches — with every socket each
    /// of its players ever had, and which of them holds the player's seat now.
    /// </summary>
    private sealed class FuzzedTable
    {
        /// <summary>The seat that watches the round.</summary>
        public const long Viewer = 1004;

        /// <summary>The turns of a round: three seats of the deal, two each.</summary>
        public const int Turns = 3 * TakeTurns.TurnsEach;

        /// <summary>The three seats of the deal, in the order they act, then the one that watches.</summary>
        public static readonly long[] Players = [1001, 1002, 1003, Viewer];

        private static readonly long[] Commands = [TakeTurns.Take, TakeTurns.Take, TakeTurns.Take, TableWire.Ready, 253, 254, 0, -1, 1L << 40, 901, 913, 102];
        private static readonly string[] Keys = ["n", "n", "cs", "x", "uid"];
        private readonly Dictionary<long, TestSeat?> _current = [];
        private readonly Dictionary<long, List<TestSeat>> _sockets = [];
        private readonly HashSet<long> _gone = [];

        private FuzzedTable(TableWorld world, TakeTurns game)
        {
            World = world;
            Game = game;
        }

        public TableWorld World { get; }

        public TakeTurns Game { get; }

        /// <summary>Sockets that hold nothing at this table, with what each had read when it came to hold nothing.</summary>
        public List<(TestSeat Seat, int Read)> Outsiders { get; } = [];

        public static async Task<FuzzedTable> StartAsync(int deal)
        {
            var game = new TakeTurns();
            var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4, random: new ScriptedRandom(deal % 1_000, deal / 7 % 1_000, deal / 13 % 1_000));
            var table = new FuzzedTable(world, game);
            var owner = await world.SitAsync(1001);
            var second = await world.SitAsync(1002);
            var third = await world.SitAsync(1003);
            var viewer = await world.SitAsync(Viewer);
            table.Bound(1001, owner);
            table.Bound(1002, second);
            table.Bound(1003, third);
            table.Bound(Viewer, viewer);

            // A socket of the second seat that was replaced, and a seat of another table: bound to nothing here from the start.
            var back = await world.RejoinAsync(second);
            table.Unbound(1002);
            table.Bound(1002, back);
            var elsewhere = await world.SitAsync(2001, at: world.Open());
            await world.PastQuietAsync();
            await world.ReadyAsync(back);
            await world.ReadyAsync(third);
            await world.ReadyAsync(owner);
            table.Outsiders.Add((elsewhere, elsewhere.Watch.Frames.Count));
            Assert.Empty(game.Faults.Taken);
            return table;
        }

        /// <summary>The socket that holds the player's seat now, or null: it dropped, it is being replaced, or the player has no seat.</summary>
        public TestSeat? Current(long player) => _current.GetValueOrDefault(player);

        /// <summary>The player has a seat here (somebody behind it or not).</summary>
        public bool Seated(long player) => !_gone.Contains(player);

        /// <summary>The last socket the player had here: whose session a new socket of the player carries on.</summary>
        public TestSeat Last(long player) => _sockets[player][^1];

        /// <summary>Every socket the player ever had here, in order.</summary>
        public IReadOnlyList<RecordingWatch> Watches(long player) => [.. _sockets[player].Select(seat => seat.Watch)];

        public void Bound(long player, TestSeat seat)
        {
            _current[player] = seat;
            _gone.Remove(player);
            if (!_sockets.TryGetValue(player, out var sockets))
            {
                _sockets[player] = sockets = [];
            }

            sockets.Add(seat);
        }

        /// <summary>The socket that held the seat holds nothing from now (how much it had read by then is settled when the tables have taken their turns).</summary>
        public void Unbound(long player)
        {
            if (_current.GetValueOrDefault(player) is { } seat)
            {
                Outsiders.Add((seat, -1));
            }

            _current[player] = null;
        }

        /// <summary>The player's seat is given up.</summary>
        public void Gone(long player)
        {
            Unbound(player);
            _gone.Add(player);
        }

        /// <summary>Errors every socket of the player has read.</summary>
        public int Errors(long player) => _sockets[player].Sum(seat => seat.Watch.Frames.Count(IsError));

        /// <summary>Echoes of its own "ready" every socket of the player has read.</summary>
        public int OwnReadyEchoes(long player) => _sockets[player].Sum(seat => seat.Watch.Frames.Count(told => IsOwnReady(told, player)));

        /// <summary>A socket that holds nothing here.</summary>
        public TestSeat Outsider(Random random) => Outsiders[random.Next(Outsiders.Count)].Seat;

        /// <summary>
        /// The tables have taken their turns: whoever stopped holding a seat in this step has read all it will ever read
        /// (a socket that was replaced is cancelled when the table handles the join back; one that dropped, at once).
        /// </summary>
        public void SettleOutsiders()
        {
            for (var index = 0; index < Outsiders.Count; index++)
            {
                if (Outsiders[index].Read < 0)
                {
                    Outsiders[index] = (Outsiders[index].Seat, Outsiders[index].Seat.Watch.Frames.Count);
                }
            }
        }

        /// <summary>
        /// The next frame: a sender — a seat of the deal through its current socket, in turn or not, the seat that
        /// watches, or (null) a socket that holds nothing — a command and a body, mostly garbage.
        /// </summary>
        /// <param name="inTurn">The player whose turn the twin says it is.</param>
        /// <param name="aimed">The round has room for a move: one may be aimed.</param>
        /// <param name="now">Aim one now (when there is room).</param>
        public (TestSeat? Sender, long Command, JsonObject Body) NextFrame(Random random, long inTurn, bool aimed, bool now)
        {
            if (aimed && (now || random.Next(1_000) < 12))
            {
                // What the turn game takes as a move, from the seat whose turn the twin says it is.
                return (Current(inTurn), TakeTurns.Take, new JsonObject { ["cmd"] = TakeTurns.Take, ["n"] = (long)random.Next(1, 4) });
            }

            var sender = random.Next(6) switch
            {
                0 => Current(inTurn),
                1 or 2 => Current(Players[random.Next(3)]),
                3 => Current(Viewer),
                _ => null,
            };
            var command = Commands[random.Next(Commands.Length)];
            var body = new JsonObject { ["cmd"] = command };
            for (var keys = random.Next(4); keys > 0; keys--)
            {
                body[Keys[random.Next(Keys.Length)]] = Value(random, depth: 0);
            }

            return (sender, command, body);
        }

        /// <summary>The frame is exactly what the turn game takes as a move — whoever sends it, and whoever's turn it is.</summary>
        public static bool IsWellFormedMove(long command, JsonObject body) =>
            command == TakeTurns.Take && body.Count == 2 && body["n"] is JsonValue points && points.TryGetValue<long>(out var n) && n is >= 1 and <= 3;

        private static JsonNode? Value(Random random, int depth) => random.Next(depth < 2 ? 14 : 10) switch
        {
            0 => (long)random.Next(1, 4),
            1 => (long)random.Next(-5, 60),
            2 => 1L << 40,
            3 => -(1L << 50),
            4 => 2.5,
            5 => 1e15,
            6 => "2",
            7 => "",
            8 => new string('9', random.Next(1, 300)),
            9 => random.Next(2) == 0,
            10 => null,
            11 => new JsonArray([.. Enumerable.Range(0, random.Next(4)).Select(_ => Value(random, depth + 1))]),
            12 => new JsonObject { ["n"] = Value(random, depth + 1), ["cmd"] = Value(random, depth + 1) },
            _ => new JsonArray(new JsonArray((long)random.Next(52)), (long)random.Next(52)),
        };
    }
}
