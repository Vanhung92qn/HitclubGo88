using Games.TienLen;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Phom;
using Platform.Protocol.Poker;
using Platform.Protocol.SamLoc;
using Platform.Protocol.TienLen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using LiengRules = Games.Lieng;
using MauBinhRules = Games.MauBinh;
using MauBinhFlatScoops = Games.MauBinh.FlatScoops.FlatScoopsRules;
using PhomRules = Games.Phom;
using PokerRules = Games.Poker;
using SamLocRules = Games.SamLoc;
using SamLocFoursOnly = Games.SamLoc.FoursOnly.FoursOnlyRules;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// The super-expert at a REAL table (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): what the table shows a machine reaches the
/// bot's brain through its own reader, at every turn of a round, and a person's socket is told nothing of it.
/// </summary>
public sealed partial class CardBotTableTests
{
    [Fact]
    public async Task A_bot_beside_a_person_decides_every_turn_on_the_truth_its_table_shows_it_never_blind()
    {
        var game = new SeeingBots();
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish) && !InstantWin(person.Watch), "a round played to its result");

        var bots = MovesIn(person.Watch, TienLenWire.Move).Where(move => Bots.Contains(move.Player)).ToList();
        Assert.NotEmpty(bots);
        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    [Fact]
    public async Task A_bot_of_Sam_beside_a_person_answers_and_decides_on_the_truth_never_blind()
    {
        var game = new SeeingSamBots();
        await using var world = await World.StartAsync(new SamLocGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 5);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new SamLocBotPlayer(Person, SamLocFoursOnly.Rules, new SamLocRules.NoviceBrain(SamLocFoursOnly.Rules), new SamLocRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(SamLocWire.Finish), "a round played to its result");

        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    [Fact]
    public async Task A_bot_of_Lieng_beside_a_person_bets_on_the_truth_never_blind()
    {
        var game = new SeeingLiengBots();
        await using var world = await World.StartAsync(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var client = new LiengBotPlayer(Person, global::Games.Lieng.OneBettingRound.OneBettingRoundRules.Rules, new LiengRules.NoviceBrain(), new LiengRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(world.Director(botsPerTable: 3, 3), (person, client), () => Commands(person.Watch).Contains(LiengWire.Finish), "the round's result");

        Assert.Contains(MovesIn(person.Watch, LiengWire.Turn), move => Bots.Contains(move.Player));
        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    [Fact]
    public async Task A_bot_of_Mau_Binh_beside_a_person_lays_out_on_the_truth_never_blind_and_the_last_bot_answers_the_persons_rows()
    {
        var game = new SeeingMauBinhBots();
        await using var world = await World.StartAsync(new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 4);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;

        // A person who takes their time: longer than any other bot's while over its rows (the world's bots: at most 45 s), within
        // what the last bot waits. Its rows still come after the person's: the rows it answers.
        var client = new LatePlayer(
            new MauBinhBotPlayer(Person, MauBinhFlatScoops.Rules, new MauBinhRules.BaselineArranger(MauBinhFlatScoops.Rules), new MauBinhRules.CryptoRandomSource()),
            MauBinhBotPlayer.LastBotWaits - TimeSpan.FromSeconds(4));
        await world.RunAsync(world.Director(botsPerTable: 3), (person, client), () => Commands(person.Watch).Contains(MauBinhWire.Finish), "the round's result");

        var order = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == MauBinhWire.Deal)["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).ToList();
        Assert.Contains(Person, order);
        Assert.True(order.Count >= 3, $"Only {order.Count} dealt in.");
        var lastBot = order.Last(player => player != Person);
        var arranged = Payloads(person.Watch)
            .Where(payload => payload["cmd"]?.GetValue<long>() == MauBinhWire.Arranged || payload["cmd"]?.GetValue<long>() == MauBinhWire.Declare)
            .Select(payload => PlayerOf(payload["uid"]!))
            .ToList();

        // Told "done" by the frames of those before it; the rows that close the round are told by its result.
        Assert.Contains(Person, arranged);
        Assert.False(arranged.IndexOf(lastBot) is >= 0 and var at && at < arranged.IndexOf(Person), $"The last bot {lastBot} laid out before the person: {string.Join(", ", arranged)}.");

        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    [Fact]
    public async Task A_bot_of_Poker_beside_a_person_bets_on_the_truth_never_blind()
    {
        var game = new SeeingPokerBots();
        await using var world = await World.StartAsync(new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var client = new PokerBotPlayer(Person, new PokerRules.NoviceBrain(), new PokerRules.CryptoShuffleSource(), buyIn: 6_000);
        await world.RunAsync(world.Director(botsPerTable: 3, 3), (person, client), () => Commands(person.Watch).Contains(PokerWire.Finish), "the round's result");

        Assert.Contains(MovesIn(person.Watch, PokerWire.Turn), move => Bots.Contains(move.Player));
        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    [Fact]
    public async Task A_bot_of_Phom_beside_a_person_decides_on_the_truth_never_blind()
    {
        var game = new SeeingPhomBots();
        await using var world = await World.StartAsync(new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), game, seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new PhomBotPlayer(Person, PhomRules.FlatEats.FlatEatsRules.Rules, new PhomRules.NoviceBrain(), new PhomRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(PhomWire.Finish), "the round's result");

        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    /// <summary>
    /// The whole way at a real table (§4.9, part F): the levers draw a deal as given, the table tells its machines so with the truth,
    /// their brain lets the person have the round — and the person, no better than the baseline, takes it. Sâm at the table of two:
    /// where a given round goes the person's nearly every time (the arena: 60 of 60), so that a bot not told would show at once.
    /// </summary>
    [Fact]
    public async Task Rounds_the_levers_give_away_reach_the_bots_and_the_person_wins_them()
    {
        var levers = new FixedLevers(Person, percent: 100, winDeals: false);
        await using var world = await World.StartAsync(new SamLocGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new SamLocBotGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId), seats: 2, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new SamLocBotPlayer(Person, SamLocFoursOnly.Rules, new SamLocRules.BaselineBrain(SamLocFoursOnly.Rules), new SamLocRules.CryptoShuffleSource());
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 6, "six rounds");

        var nets = PersonsNets(world);
        Assert.True(nets.Length >= 6, $"{nets.Length} rounds settled.");
        Assert.True(nets.Count(net => net > 0) >= nets.Length - 1, $"The person's nets: {string.Join(", ", nets)}.");
        Assert.True(levers.Given >= 6, $"{levers.Given} deals drawn as given.");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The same at a Poker table with one bot: a person no better than the baseline, dealt the round's strongest hand, finds no bot in its way —
    /// it folds what beats the person only on the river, and raises nothing, so a given round takes small pots.
    /// </summary>
    [Fact]
    public async Task Poker_rounds_the_levers_give_away_reach_the_bots_and_the_person_wins_them()
    {
        var levers = new FixedLevers(Person, percent: 100, winDeals: false);
        await using var world = await World.StartAsync(new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), new PokerBotGame(), seats: 5, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new PokerBotPlayer(Person, new PokerRules.BaselineBrain(), new PokerRules.CryptoShuffleSource(), buyIn: 13_000);
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 5, "five rounds");

        var nets = PersonsNets(world);
        Assert.True(nets.Length >= 5, $"{nets.Length} rounds settled.");
        Assert.True(nets.Count(net => net > 0) >= nets.Length - 1, $"The person's nets: {string.Join(", ", nets)}.");
        Assert.True(levers.Given >= 5, $"{levers.Given} deals drawn as given.");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>The rounds not given at a Poker table: the strongest hand at the showdown is at a bot's seat.</summary>
    [Fact]
    public async Task Poker_rounds_not_given_deal_the_strongest_hand_of_the_table_to_a_bot()
    {
        var levers = new FixedLevers(Person, percent: 0, winDeals: true);
        await using var world = await World.StartAsync(new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), new PokerBotGame(), seats: 5, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new PokerBotPlayer(Person, new PokerRules.BaselineBrain(), new PokerRules.CryptoShuffleSource(), buyIn: 13_000);
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 3, "three rounds");

        Assert.True(levers.WonReached >= 3 && levers.WonReached == levers.Won, $"{levers.WonReached} of {levers.Won} deals had a bot's hand the strongest.");
        Assert.Equal(0, levers.Given);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>The rounds not given (§4.9, part F): every deal has the strongest hand of the table at a bot's seat.</summary>
    [Fact]
    public async Task Rounds_not_given_deal_the_strongest_hand_of_the_table_to_a_bot()
    {
        var levers = new FixedLevers(Person, percent: 0, winDeals: true);
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 2, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new BaselineBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 3, "three rounds");

        Assert.True(levers.WonReached >= 3 && levers.WonReached == levers.Won, $"{levers.WonReached} of {levers.Won} deals had a bot's hand the strongest.");
        Assert.Equal(0, levers.Given);
        Assert.Empty(world.Log.Errors);
    }

    // What the person came to in each round settled: their net, in the rounds that dealt them in.
    private static long[] PersonsNets(World world) =>
        [.. world.Store.Calls
            .Where(call => call.What == "settle" && DealtIn(world, call.RoundId).Contains(Person))
            .Select(call =>
            {
                var seat = ((HoldRequest)world.Store.Calls.First(hold => hold.What == "hold" && hold.RoundId == call.RoundId).Request!).Seats.Single(held => held.PlayerId == Person).Seat;
                return ((SettleRequest)call.Request!).Seats.Single(line => line.Seat == seat).Net;
            })];

    /// <summary>The levers on one person's deals as a test sets them; what it was told of the deals they steered.</summary>
    private sealed class FixedLevers(long person, int percent, bool winDeals) : IDealLevers
    {
        private int _given;
        private int _won;
        private int _wonReached;

        public int Given => Volatile.Read(ref _given);

        public int Won => Volatile.Read(ref _won);

        public int WonReached => Volatile.Read(ref _wonReached);

        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats)
        {
            var people = seats.Select((dealt, at) => (dealt, at)).Where(seat => seat.dealt.PlayerId == person).Select(seat => seat.at).ToImmutableArray();
            return people.IsEmpty || people.Length == seats.Length
                ? null
                : new DealSteer(0, [.. seats.Select(_ => 0)], null, null, new DealGive(percent, Auto: false, 0, 0, people, winDeals));
        }

        public void Steered(DealSteered steered)
        {
            if (steered.Lever == DealLever.Give)
            {
                Interlocked.Increment(ref _given);
            }
            else if (steered.Lever == DealLever.Win)
            {
                Interlocked.Increment(ref _won);
                if (steered.Seats.MaxBy(seat => seat.Strength).PlayerId != person)
                {
                    Interlocked.Increment(ref _wonReached);
                }
            }
        }

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    /// <summary>A person's seat that says its words at once and makes its moves <paramref name="late"/> after they come due.</summary>
    private sealed class LatePlayer(ICardBotPlayer inner, TimeSpan late) : ICardBotPlayer
    {
        private DateTimeOffset? _due;

        public bool InRound => inner.InRound;

        public bool NearTheEnd => inner.NearTheEnd;

        public int RoundsPlayed => inner.RoundsPlayed;

        public void Read(JsonArray frame) => inner.Read(frame);

        public CardBotIntent? Want(DateTimeOffset now)
        {
            if (inner.Want(now) is not { } intent || intent.Pace == CardBotPace.Word)
            {
                return inner.Want(now);
            }

            _due ??= now + late;
            return now >= _due ? intent : null;
        }

        public void Sent(CardBotIntent intent, DateTimeOffset now)
        {
            _due = null;
            inner.Sent(intent, now);
        }

        public string? TakeRefusal() => inner.TakeRefusal();
    }

    /// <summary>Liêng's bots with a brain that only counts.</summary>
    private sealed class SeeingLiengBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => LiengWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new LiengBotPlayer(playerId, global::Games.Lieng.OneBettingRound.OneBettingRoundRules.Rules, new CountingBrain(this), new LiengRules.CryptoShuffleSource(), buyIn, new LiengRules.SuperExpertBrain());

        private sealed class CountingBrain(SeeingLiengBots game) : LiengRules.ISeatBrain
        {
            public LiengRules.Move Decide(LiengRules.SeatMemory memory, LiengRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return memory.ToCall == 0 ? LiengRules.Move.Check : LiengRules.Move.Fold;
            }
        }
    }

    /// <summary>Poker's bots with a brain that only counts.</summary>
    private sealed class SeeingPokerBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => PokerWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new PokerBotPlayer(playerId, new CountingBrain(this), new PokerRules.CryptoShuffleSource(), buyIn, new PokerRules.SuperExpertBrain());

        private sealed class CountingBrain(SeeingPokerBots game) : PokerRules.ISeatBrain
        {
            public PokerRules.Move Decide(PokerRules.SeatMemory memory, PokerRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return memory.ToCall == 0 ? PokerRules.Move.Check : PokerRules.Move.Fold;
            }
        }
    }

    /// <summary>Mậu Binh's bots with an arranger that only counts.</summary>
    private sealed class SeeingMauBinhBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => MauBinhWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(50);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new MauBinhBotPlayer(playerId, MauBinhFlatScoops.Rules, new CountingArranger(this), new MauBinhRules.CryptoRandomSource(), new MauBinhRules.SuperExpertArranger(MauBinhFlatScoops.Rules, candidates: 8, givingTries: 50));

        private sealed class CountingArranger(SeeingMauBinhBots game) : MauBinhRules.IArranger
        {
            public MauBinhRules.ArrangedHand Arrange(IReadOnlyList<MauBinhRules.Card> hand, int players, MauBinhRules.IRandomSource random)
            {
                Interlocked.Increment(ref game._blind);
                return new MauBinhRules.ArrangedHand(MauBinhRules.AutoArrange.Best(hand, MauBinhFlatScoops.Rules), null);
            }
        }
    }

    /// <summary>Phỏm's bots with a brain that only counts.</summary>
    private sealed class SeeingPhomBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => PhomWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new PhomBotPlayer(playerId, PhomRules.FlatEats.FlatEatsRules.Rules, new CountingBrain(this), new PhomRules.CryptoShuffleSource(), new PhomRules.SuperExpertBrain(PhomRules.FlatEats.FlatEatsRules.Rules, deals: 2));

        private sealed class CountingBrain(SeeingPhomBots game) : PhomRules.ISeatBrain
        {
            private readonly PhomRules.BaselineBrain _plays = new();

            public PhomRules.Move Decide(PhomRules.SeatMemory memory, PhomRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return _plays.Decide(memory, random);
            }
        }
    }

    /// <summary>Sâm's bots with a brain that only counts: it is asked only for an answer or a decision made without the truth.</summary>
    private sealed class SeeingSamBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => SamLocWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new SamLocBotPlayer(playerId, SamLocFoursOnly.Rules, new CountingBrain(this), new SamLocRules.CryptoShuffleSource(), new SamLocRules.SuperExpertBrain(SamLocFoursOnly.Rules, nodes: 2_000));

        private sealed class CountingBrain(SeeingSamBots game) : SamLocRules.ISeatBrain
        {
            private readonly SamLocRules.BaselineBrain _plays = new(SamLocFoursOnly.Rules);

            public bool Declares(SamLocRules.CardSet hand, int players, SamLocRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return false;
            }

            public SamLocRules.Move Decide(SamLocRules.SeatMemory memory, SamLocRules.IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return _plays.Decide(memory, random);
            }
        }
    }

    /// <summary>Tiến Lên's bots with a brain that only counts: it is asked only for a decision made without the truth.</summary>
    private sealed class SeeingBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => TienLenWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new TienLenBotPlayer(playerId, TienLenLightBombs, new CountingBrain(this), new CryptoShuffleSource(), new SuperExpertBrain(TienLenLightBombs, nodes: 2_000));

        private sealed class CountingBrain(SeeingBots game) : ISeatBrain
        {
            private readonly BaselineBrain _plays = new(TienLenLightBombs);

            public Move Decide(SeatMemory memory, IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return _plays.Decide(memory, random);
            }
        }
    }
}
