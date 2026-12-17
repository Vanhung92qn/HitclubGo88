using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using XiToRules = Games.XiTo;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// Xì Tố's bots at a REAL table (docs/THIET-KE-BOT-GAME-BAI.md §5.7): they book, buy their chips, choose their card inside the
/// choice's clock, bet on the truth their table shows them, leave with their chips; they wait at a pool with chips of their own, and
/// a round staged for a person is played to the last street and held there. No machine plays a turn of theirs, nothing is made or lost.
/// </summary>
public sealed partial class CardBotTableTests
{
    /// <param name="gameId">The version: Sunwin's 7, or the generation-B clients' 2007 — three streets, no cap — on their wire.</param>
    /// <param name="wire">The host's wire: the bots read the frames of either.</param>
    [Theory]
    [InlineData(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin)]
    [InlineData(global::Games.XiTo.XiToVariants.UncappedThreeStreetsGameId, TableWireKind.GenerationB)]
    public async Task At_a_xito_table_the_bots_book_buy_their_chips_choose_a_card_bet_and_leave_with_them_once_the_round_is_settled(int gameId, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new XiToGame(gameId, wire), new XiToBotGame(gameId), seats: 5, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        var client = new XiToBotPlayer(Person, global::Games.XiTo.XiToVariants.Of(gameId).Rules, new XiToRules.NoviceBrain(), new XiToRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(XiToWire.Finish), "the round's result");

        Assert.Empty(world.Log.Errors);
        var boughtIn = Payloads(person.Watch).Where(payload => payload["cmd"]?.GetValue<long>() == TableWire.BuyIn).Select(payload => PlayerOf(payload["uid"]!)).ToHashSet();
        var deal = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == XiToWire.Deal);
        var dealtBots = deal["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).Where(Bots.Contains).ToHashSet();
        Assert.NotEmpty(dealtBots);
        Assert.Superset(dealtBots, boughtIn);

        // Every bot chose its own card: no 802 by the machine's clock, no turn of a bot played by the machine.
        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        Assert.All(SettledSeats(world, settled).Where(seat => seat.Seat != person.Binding.Seat), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Equal(coins, world.Store.Total);

        // Their round played, the bots leave — and their chips go back to their wallets when their sittings' rows end.
        await world.RunAsync(
            director,
            person: null,
            () => !world.Seated(tableId).Any(Bots.Contains) && dealtBots.All(bot => world.Store.StackOf(bot) == 0),
            "the bots gone, their chips cashed out");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task At_a_xito_table_the_slowest_bot_chooses_its_card_before_the_choices_clock_ends()
    {
        await using var world = await World.StartAsync(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin), new XiToBotGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId), seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        // A think of 12 s and the deal's own wait would take a bot past the 12.5 s of the choice, but for its latest.
        var client = new XiToBotPlayer(Person, global::Games.XiTo.CappedFourStreets.CappedFourStreetsRules.Rules, new XiToRules.NoviceBrain(), new XiToRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(world.Director(botsPerTable: 3, 3, think: 12_000), (person, client), () => Commands(person.Watch).Contains(XiToWire.Finish), "the round's result");

        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        Assert.All(SettledSeats(world, settled).Where(seat => seat.Seat != person.Binding.Seat), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The same slowest bot on a machine short of processors, made sure: each bot's brain takes 50 ms of real time over every frame,
    /// before its seat reads the clock. The test's clock waits for the seats (World.AtRestAsync); one that moved on while a seat
    /// had not run read the bot's clock seconds late, and the choice went to the machine.
    /// </summary>
    [Fact]
    public async Task At_a_xito_table_the_slowest_bot_chooses_its_card_in_time_even_with_a_brain_slow_in_real_time()
    {
        await using var world = await World.StartAsync(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin), new SlowBrains(new XiToBotGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId), TimeSpan.FromMilliseconds(50)), seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var client = new XiToBotPlayer(Person, global::Games.XiTo.CappedFourStreets.CappedFourStreetsRules.Rules, new XiToRules.NoviceBrain(), new XiToRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(world.Director(botsPerTable: 3, 3, think: 12_000), (person, client), () => Commands(person.Watch).Contains(XiToWire.Finish), "the round's result");

        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        Assert.All(SettledSeats(world, settled).Where(seat => seat.Seat != person.Binding.Seat), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task At_a_xito_pool_the_bots_keep_their_chips_and_a_staged_round_is_held_at_its_last_street()
    {
        await using var world = await World.StartAsync(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin), new XiToBotGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId), seats: 5);
        world.FundBots(40);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a Xì Tố round held for a person");

        var seated = world.Tables().SelectMany(table => table.Glance.Seated).ToList();
        Assert.All(seated, bot => Assert.True(world.Store.StackOf(bot) > 0, $"Bot {bot} waits with no chips."));

        var held = world.Tables().Where(table => table.Glance.Held).Select(table => (table.TableId, Round: RoundAt(world, table.TableId))).ToList();
        await world.RunFor(director, TimeSpan.FromMinutes(5));
        Assert.All(held, table => Assert.True(world.Directory.Find(table.TableId)!.Glance.Held, $"Table {table.TableId} no longer holds its round."));
        Assert.All(held, table => Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(table.Round)));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_bot_of_XiTo_beside_a_person_bets_on_the_truth_never_blind()
    {
        var game = new SeeingXiToBots();
        await using var world = await World.StartAsync(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin), game, seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var client = new XiToBotPlayer(Person, global::Games.XiTo.CappedFourStreets.CappedFourStreetsRules.Rules, new XiToRules.NoviceBrain(), new XiToRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(world.Director(botsPerTable: 3, 3), (person, client), () => Commands(person.Watch).Contains(XiToWire.Finish), "the round's result");

        Assert.Contains(MovesIn(person.Watch, XiToWire.Turn), move => Bots.Contains(move.Player));
        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    /// <summary>The deal's lever and the bots' intent together: a round drawn as given reaches the bots, and the person wins it.</summary>
    [Fact]
    public async Task Rounds_the_levers_give_away_reach_the_bots_of_XiTo_and_the_person_wins_them()
    {
        var levers = new FixedLevers(Person, percent: 100, winDeals: false);
        await using var world = await World.StartAsync(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin), new XiToBotGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId), seats: 5, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new XiToBotPlayer(Person, global::Games.XiTo.CappedFourStreets.CappedFourStreetsRules.Rules, new XiToRules.BaselineBrain(), new XiToRules.CryptoShuffleSource(), buyIn: 30_000);
        await world.RunAsync(world.Director(botsPerTable: 2, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 6, "six rounds");

        var nets = PersonsNets(world);
        Assert.True(nets.Length >= 6, $"{nets.Length} rounds settled.");
        Assert.True(nets.Count(net => net > 0) >= nets.Length - 1, $"The person's nets: {string.Join(", ", nets)}.");
        Assert.True(levers.Given >= 6, $"{levers.Given} deals drawn as given.");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>A game's bots whose brain takes <paramref name="slow"/> of real time over every frame: a seat the processor comes to late.</summary>
    private sealed class SlowBrains(ICardBotGame game, TimeSpan slow) : ICardBotGame
    {
        public int GameId => game.GameId;

        public TimeSpan MostThink => game.MostThink;

        public TimeSpan DealAnimation => game.DealAnimation;

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new SlowPlayer(game.NewPlayer(playerId, skill, buyIn), slow);

        private sealed class SlowPlayer(ICardBotPlayer player, TimeSpan slow) : ICardBotPlayer
        {
            public bool InRound => player.InRound;

            public bool NearTheEnd => player.NearTheEnd;

            public int RoundsPlayed => player.RoundsPlayed;

            public void Read(JsonArray frame)
            {
                // The seat's loop reads its frames before its clock (CardBotSeat.Drain): blocked here, it reads the clock late.
                Thread.Sleep(slow);
                player.Read(frame);
            }

            public void ClockRenewed() => player.ClockRenewed();

            public void See(CardBotSight sight) => player.See(sight);

            public CardBotIntent? Want(DateTimeOffset now) => player.Want(now);

            public void Sent(CardBotIntent intent, DateTimeOffset now) => player.Sent(intent, now);

            public string? TakeRefusal() => player.TakeRefusal();
        }
    }

    /// <summary>Xì Tố's bots with a brain that only counts.</summary>
    private sealed class SeeingXiToBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => XiToWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => XiToClock.DealAnimation;

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new XiToBotPlayer(playerId, global::Games.XiTo.CappedFourStreets.CappedFourStreetsRules.Rules, new CountingBrain(this), new XiToRules.CryptoShuffleSource(), buyIn, new XiToRules.SuperExpertBrain());

        private sealed class CountingBrain(SeeingXiToBots game) : XiToRules.ISeatBrain
        {
            public XiToRules.Card Reveal(XiToRules.Card first, XiToRules.Card second, XiToRules.IShuffleSource random) => first;

            public XiToRules.Move Decide(XiToRules.SeatMemory memory, XiToRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return memory.ToCall == 0 ? XiToRules.Move.Check : XiToRules.Move.Fold;
            }
        }
    }
}
