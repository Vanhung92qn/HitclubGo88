using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Lieng;
using Platform.Protocol;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The whole truth of a round, to a MACHINE alone (<see cref="IMachineWatch.SeeTruth"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.9,
/// part F: the super-expert that sees every hand). A sandbox feature the owner asked for (CLAUDE.md §"Bối cảnh" 4): a bot's
/// brain sees every seat's cards, so it can play to win or to let the user win — but the WIRE stays honest, a person at the
/// table is never told another seat's cards. The truth is assembled from the game's own per-seat views (<c>ViewOf</c>),
/// handed in process, and reaches only a watch that is a machine.
/// </summary>
public sealed class TableGodViewTests
{
    private static long? CardOf(JsonNode? frame) =>
        frame is JsonArray array && array.Count > 1 && array[1] is JsonObject body && FrameValues.TryInteger(body["card"], out var card)
            ? card
            : null;

    [Fact]
    public async Task A_machine_at_a_dealt_table_sees_every_hand_while_a_person_sees_only_its_own()
    {
        // Seat 0 is dealt the 7 (the person's card), seat 1 the 3 (the machine's): ScriptedRandom's draws in deal order.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4, random: new ScriptedRandom(7, 3));
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        Assert.Equal(0, person.Place);
        Assert.Equal(1, machine.Place);

        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);

        // The machine was shown the whole truth at the deal: a view for each dealt seat, each reading as that seat would —
        // its own card in it. So the machine sees the person's 7, a card it was never dealt.
        var truth = Assert.Single(machine.Machine!.Truths);
        Assert.Equal([0, 1], truth.Select(view => view.Seat).Order());
        Assert.Equal(7L, CardOf(truth.Single(view => view.Seat == 0).Frame));
        Assert.Equal(3L, CardOf(truth.Single(view => view.Seat == 1).Frame));

        // The person is no machine, so the table never hands it the truth, and no frame it is told carries the machine's
        // card (the 3): a person sees only its own hand on the wire, whatever a bot sees in process.
        Assert.Null(person.Machine);
        Assert.Contains(person.Watch.Frames, frame => CardOf(frame) == 7L);
        Assert.DoesNotContain(person.Watch.Frames, frame => CardOf(frame) == 3L);
        Assert.False(machine.Machine.Gives);
    }

    /// <summary>The machine reads "your turn" with the truth of that very turn in hand: the table shows it before it tells the step.</summary>
    [Fact]
    public async Task The_truth_of_a_step_comes_before_its_frames()
    {
        await using var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4, random: new ScriptedRandom(7, 3));
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);

        // Every frame the machine was told by the time it was shown a truth: the secret of its deal was not among them yet.
        Assert.Equal(1, machine.Machine!.TruthsBefore(TakeTurns.Secret));
        Assert.Contains(machine.Watch.Frames, frame => CardOf(frame) is null && frame[1]?["secret"] is not null);
    }

    /// <summary>A view a game cannot build is the machines' loss alone (it never reaches the round): they are shown nothing, and the round goes on.</summary>
    [Fact]
    public async Task A_truth_that_cannot_be_built_costs_the_round_nothing()
    {
        var faults = new ToyFaults { ViewOf = _ => new InvalidOperationException("A view that cannot be built.") };
        await using var world = await TableWorld.CreateAsync(new LowCardPays(faults), stake: 100, seats: 4, random: new ScriptedRandom(7, 3));
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);

        Assert.Empty(machine.Machine!.Truths);
        Assert.Contains(person.Watch.Frames, frame => CardOf(frame) == 7L);
        Assert.Contains(world.Log.Errors, line => line.Contains("whole truth", StringComparison.Ordinal));
        await world.SayAsync(person, LowCardPays.Show);
        Assert.Single(machine.Watch.Of(LowCardPays.Shown));
    }

    [Fact]
    public async Task A_round_the_dealer_drew_as_given_away_is_told_to_the_machines_with_the_truth()
    {
        var dealer = new TableDealer(new AlwaysGives(), NullLogger.Instance);
        await using var world = await TableWorld.CreateAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake: 1_000, seats: 4, random: new SeededRandom(5), dealer: dealer);
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);

        Assert.NotEmpty(machine.Machine!.Truths);
        Assert.True(machine.Machine.Gives);
    }

    /// <summary>Every deal is a round given away to the deal's first seat.</summary>
    private sealed class AlwaysGives : IDealLevers
    {
        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) =>
            new(0, [.. seats.Select(_ => 0)], null, null, new DealGive(100, Auto: false, Net: 0, LostInARow: 0, [0]));

        public void Steered(DealSteered steered)
        {
        }

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_whole_truth_is_shown_again_at_every_step_so_a_bot_decides_on_the_hands_as_they_are()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4, random: new ScriptedRandom(7, 3));
        var person = await world.SitAsync(1001);
        var machine = await world.SitAsync(2001, machine: true);
        await world.ReadyAsync(machine);
        await world.ReadyAsync(person);
        Assert.Single(machine.Machine!.Truths);

        // A move changes the round: the machine is shown the whole truth again, so it never decides on a stale picture.
        await world.SayAsync(machine, LowCardPays.Show);
        Assert.Equal(2, machine.Machine.Truths.Count);
        Assert.Equal([0, 1], machine.Machine.Truths[^1].Select(view => view.Seat).Order());
    }
}
