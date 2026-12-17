using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The house-paid leg of a card round (docs/cong/go88/HOP-DONG-CAO-RUA.md §18, approved by the lead 2026-12-17): a game may let the
/// house pay into a round of its tables (<see cref="TableRules.HouseBonusStakes"/>, Cào Rùa's bonus of J♥ Q♥ K♥), and the round's end
/// says what it pays (<see cref="RoundEnd.HousePaid"/>). The table checks it before anything is sent — Σ nets + rake is what the house
/// pays, within the game's bound, nothing at a game that lets the house pay nothing — and the settlement carries it to the store.
/// </summary>
public sealed class TableActorHousePaidTests
{
    private const long Stake = 1_000;

    /// <summary>The hold of the toy game: a hundred stakes a seat.</summary>
    private const long Hold = 100 * Stake;

    private static JsonObject Move => new() { ["n"] = 1L };

    /// <summary>Four seats of the turn game at a 1,000 table, its game letting the house pay <paramref name="houseBonusStakes"/> stakes, one move before the round's end.</summary>
    private static async Task<(TableWorld World, TestSeat[] Seats)> AtTheLastMoveAsync(ToyFaults faults, int houseBonusStakes)
    {
        faults.HoldFor = (stake, _) => 100 * stake;
        faults.RulesAs = rules => rules with { HouseBonusStakes = houseBonusStakes };
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: Stake, seats: 4);
        var seats = new TestSeat[4];
        for (var place = 0; place < 4; place++)
        {
            seats[place] = await world.SitAsync(1001 + place);
        }

        await world.PastQuietAsync();
        await world.ReadyAsync(seats[1]);
        await world.ReadyAsync(seats[2]);
        await world.ReadyAsync(seats[3]);
        await world.ReadyAsync(seats[0]);
        for (var turn = 0; turn < 4 * TakeTurns.TurnsEach - 1; turn++)
        {
            await world.SayAsync(seats[turn % 4], TakeTurns.Take, Move);
        }

        Assert.Equal((CardRoundStatus.Playing, Hold), (world.Store.StatusOf(world.Store.Rounds.Single()), world.Store.StackOf(1001)));
        return (world, seats);
    }

    /// <summary>The round's end as the game made it, with other money: the record and the result stay the game's own.</summary>
    private static Func<RoundEnd, RoundEnd> Paying(long[] nets, long[] rakes, long collected, long housePaid) => end => end with
    {
        Seats = [.. nets.Select((net, seat) => new SeatResult(seat, net, rakes[seat]))],
        Collected = collected,
        Rake = rakes.Sum(),
        HousePaid = housePaid,
    };

    [Fact]
    public async Task A_round_the_house_pays_into_is_settled_with_what_it_pays_and_the_house_pays_no_rake()
    {
        // Seat 0 takes the stake of the three others less 2 % of it; seat 2, a loser, holds J♥ Q♥ K♥: the house pays it three
        // stakes, no part of the rake's base. Σ nets + rake = 2,940 − 1,000 + 2,000 − 1,000 + 60 = 3,000, what the house pays.
        long[] nets = [2_940, -1_000, 2_000, -1_000];
        var faults = new ToyFaults { EndAs = Paying(nets, rakes: [60, 0, 0, 0], collected: 3_000, housePaid: 3_000) };
        var (world, seats) = await AtTheLastMoveAsync(faults, houseBonusStakes: 3);
        await using var _ = world;
        var total = world.Store.Total;

        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        var round = world.Store.Rounds.Single();
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round));
        var request = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal((3_000L, 60L, 3_000L), (request.Collected, request.Rake, request.HousePaid));
        Assert.Equal((60L, -3_000L), (world.Store.HouseRake, world.Store.HouseCapital));
        Assert.Equal(nets.Select(net => 1_000_000 + net), Enumerable.Range(0, 4).Select(seat => world.Store.MainOf(1001 + seat)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal(nets, seats[0].Watch.Of(TakeTurns.Result).Single()["ps"]!.AsArray().Select(row => (long)row!["mX"]!));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_round_the_house_pays_nothing_into_states_nothing_of_the_house()
    {
        long[] nets = [2_940, -1_000, -1_000, -1_000];
        var faults = new ToyFaults { EndAs = Paying(nets, rakes: [60, 0, 0, 0], collected: 3_000, housePaid: 0) };
        var (world, seats) = await AtTheLastMoveAsync(faults, houseBonusStakes: 3);
        await using var _ = world;

        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Equal(0, ((SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!).HousePaid);
        Assert.Equal(0, world.Store.HouseCapital);
    }

    public static TheoryData<string, long[], long, int> WrongHouse => new()
    {
        // what, the nets (seat 0 pays the rake of 60 on a base of 3,000), what the house pays, the game's bound in stakes
        { "the nets and the rake one coin above what the house pays", [2_941, -1_000, 2_000, -1_000], 3_000, 3 },
        { "the nets and the rake one coin below what the house pays", [2_939, -1_000, 2_000, -1_000], 3_000, 3 },
        { "the house paying below zero", [2_940, -1_000, -1_000, -1_001], -1, 3 },
        { "the house paying one coin above its game's bound", [2_940, -1_000, 2_001, -1_000], 3_001, 3 },
        { "the house paying at a game that lets it pay nothing", [2_940, -1_000, 2_000, -1_000], 3_000, 0 },
    };

    [Theory]
    [MemberData(nameof(WrongHouse))]
    public async Task An_end_whose_house_leg_does_not_hold_stops_at_the_table_before_anything_is_sent(string what, long[] nets, long housePaid, int houseBonusStakes)
    {
        var faults = new ToyFaults { EndAs = Paying(nets, rakes: [60, 0, 0, 0], collected: 3_000, housePaid) };
        var (world, seats) = await AtTheLastMoveAsync(faults, houseBonusStakes);
        await using var _ = world;

        // On a player's move it is that command's failure: the mover reads "busy" and the round goes on as it was.
        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        Assert.True(world.Store.Calls.All(call => call.What != "settle"), what);
        Assert.Equal([TableWords.Busy], seats[3].Errors);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));

        // On the round's own clock: a fault of the table, and the round is voided — every hold back, the house untouched.
        await world.AdvanceAsync(TakeTurns.Turn);

        var round = world.Store.Rounds.Single();
        Assert.True(world.Store.Calls.All(call => call.What != "settle"), what);
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.All(Enumerable.Range(0, 4), seat => Assert.Equal((1_000_000, 0), (world.Store.MainOf(1001 + seat), world.Store.StackOf(1001 + seat))));
        Assert.Equal(0, world.Store.HouseCapital);
    }

    /// <summary>
    /// Every card game a host serves lets the house pay nothing into its rounds but Cào Rùa (604, three stakes, a later step): the
    /// leg is additive, and every other game's settlement is what it was (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.6, item 1).
    /// </summary>
    [Fact]
    public async Task Every_card_game_on_a_host_but_cao_rua_lets_the_house_pay_nothing()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [TableHostOptions.SlotKey] = "1",
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app",
        });
        builder.Services.AddLogging().AddMetrics().AddSingleton(TimeProvider.System);
        builder.AddModules(CardTableModules.Of(builder.Configuration));
        await using var provider = builder.Services.BuildServiceProvider();

        var games = provider.GetServices<ITableGame>().ToList();
        Assert.Contains(games, game => game.GameId == 1);
        Assert.All(
            games.Where(game => game.GameId != Platform.Protocol.CaoRua.CaoRuaWire.CanonicalGameId),
            game => Assert.True(game.Rules.HouseBonusStakes == 0, $"game {game.GameId} lets the house pay {game.Rules.HouseBonusStakes} stakes"));
    }
}
