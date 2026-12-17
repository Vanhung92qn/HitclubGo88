using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;
using CatteRules = Games.Catte;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// Catte's bots at a REAL table (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §4.9; contract docs/cong/go88/HOP-DONG-CATTE.md §11): the
/// generation-B wire alone, the only one Catte's tables are told on; the person — the owner — starts.
/// </summary>
public sealed partial class CardBotTableTests
{
    /// <param name="skill">1 the novice · 2 the baseline · 3 the expert — one Catte brain to its seat for each, and the super-expert on the truth.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task At_a_catte_table_the_bots_play_their_cards_a_round_the_table_takes_and_leave_once_played(short skill)
    {
        await using var world = await World.StartAsync(new CatteGame(), new CatteBotGame(), seats: 6, wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        // The person — the owner — starts, and the round is played to its end: every bot plays its cards, face up or face down.
        var client = new CatteBotPlayer(Person, new CatteRules.NoviceBrain(), new CatteRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(CatteWire.Finish), "the round's result");

        Assert.Empty(world.Log.Errors);
        var dealt = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == CatteWire.Deal)["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).ToHashSet();
        Assert.Equal(4, dealt.Count);
        Assert.Superset(Bots.ToHashSet(), dealt);
        if (!CatteInstantWin(person.Watch))
        {
            Assert.Superset(Bots.ToHashSet(), PlayedBy(person.Watch));
        }

        // No machine played a bot's turn; the person's socket was told no other seat's card face down.
        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        var held = ((HoldRequest)world.Store.Calls.First(call => call.What == "hold" && call.RoundId == settled).Request!).Seats;
        var botSeats = held.Where(seat => Bots.Contains(seat.PlayerId)).Select(seat => seat.Seat).ToHashSet();
        Assert.All(SettledSeats(world, settled).Where(seat => botSeats.Contains(seat.Seat)), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.All(Played(person.Watch).Where(played => played["iGC"] is not null), played => Assert.Equal(Person, PlayerOf(played["uid"]!)));
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_bot_of_Catte_beside_a_person_plays_every_card_on_the_truth_never_blind()
    {
        var game = new SeeingCatteBots();
        await using var world = await World.StartAsync(new CatteGame(), game, seats: 6, wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        world.FundBots(3);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new CatteBotPlayer(Person, new CatteRules.NoviceBrain(), new CatteRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(CatteWire.Finish) && !CatteInstantWin(person.Watch), "a round played to its result");

        // Every card a bot played was decided by the super-expert on the truth: its own brain, the only other, was never asked.
        Assert.Contains(PlayedBy(person.Watch), Bots.Contains);
        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    /// <summary>
    /// The whole way at a Catte table of two (§4.9, part F): the levers draw a deal as given, the table tells its bot so with the truth,
    /// the bot lets the person have the round — and the person, no better than the baseline, takes it.
    /// </summary>
    [Fact]
    public async Task Catte_rounds_the_levers_give_away_reach_the_bots_and_the_person_wins_them()
    {
        var levers = new FixedLevers(Person, percent: 100, winDeals: false);
        await using var world = await World.StartAsync(new CatteGame(), new CatteBotGame(), seats: 2, dealer: new TableDealer(levers, NullLogger.Instance), wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new CatteBotPlayer(Person, new CatteRules.BaselineBrain(), new CatteRules.CryptoShuffleSource());
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 6, "six rounds");

        var nets = PersonsNets(world);
        Assert.True(nets.Length >= 6, $"{nets.Length} rounds settled.");
        Assert.True(nets.Count(net => net > 0) >= nets.Length - 1, $"The person's nets: {string.Join(", ", nets)}.");
        Assert.True(levers.Given >= 6, $"{levers.Given} deals drawn as given.");
        Assert.Empty(world.Log.Errors);
    }

    // The round the watch saw end was a win at the deal: its 1801 has no fP (CatteFrames.InstantWin).
    private static bool CatteInstantWin(RecordingWatch watch) =>
        Payloads(watch).Last(payload => payload["cmd"]?.GetValue<long>() == CatteWire.Finish)["fP"] is null;

    // Every card the watch was told played: the fP of each 1802 but the first turn's.
    private static IEnumerable<JsonObject> Played(RecordingWatch watch) =>
        Payloads(watch).Where(payload => payload["cmd"]?.GetValue<long>() == CatteWire.Turn).Select(payload => payload["fP"]).OfType<JsonObject>();

    private static HashSet<long> PlayedBy(RecordingWatch watch) => [.. Played(watch).Select(played => PlayerOf(played["uid"]!))];

    /// <summary>Catte's bots with a brain that only counts: it is asked only for a card decided without the truth.</summary>
    private sealed class SeeingCatteBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => CatteWire.CanonicalGameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => CatteClock.DealAnimation;

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new CatteBotPlayer(playerId, new CountingBrain(this), new CatteRules.CryptoShuffleSource(), new CatteRules.SuperExpertBrain(playouts: 2));

        private sealed class CountingBrain(SeeingCatteBots game) : CatteRules.ISeatBrain
        {
            private readonly CatteRules.BaselineBrain _plays = new();

            public CatteRules.Move Decide(CatteRules.SeatMemory memory, CatteRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return _plays.Decide(memory, random);
            }
        }
    }
}
