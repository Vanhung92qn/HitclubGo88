using Games.TienLen;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TienLen;
using Platform.Protocol.SamLoc;
using Platform.Protocol.TienLen;
using SamLocRules = Games.SamLoc;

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
        await using var world = await World.StartAsync(new TienLenGame(), game, seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new TienLenBotPlayer(Person, new NoviceBrain(), new CryptoShuffleSource());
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
        await using var world = await World.StartAsync(new SamLocGame(), game, seats: 5);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots ready");

        var client = new SamLocBotPlayer(Person, new SamLocRules.NoviceBrain(), new SamLocRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(SamLocWire.Finish), "a round played to its result");

        Assert.Equal(0, game.Blind);
        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);
    }

    /// <summary>Sâm's bots with a brain that only counts: it is asked only for an answer or a decision made without the truth.</summary>
    private sealed class SeeingSamBots : ICardBotGame
    {
        private int _blind;

        public int Blind => Volatile.Read(ref _blind);

        public int GameId => SamLocWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new SamLocBotPlayer(playerId, new CountingBrain(this), new SamLocRules.CryptoShuffleSource(), new SamLocRules.SuperExpertBrain(nodes: 2_000));

        private sealed class CountingBrain(SeeingSamBots game) : SamLocRules.ISeatBrain
        {
            private readonly SamLocRules.BaselineBrain _plays = new();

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

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
            new TienLenBotPlayer(playerId, new CountingBrain(this), new CryptoShuffleSource(), new SuperExpertBrain(nodes: 2_000));

        private sealed class CountingBrain(SeeingBots game) : ISeatBrain
        {
            private readonly BaselineBrain _plays = new();

            public Move Decide(SeatMemory memory, IShuffleSource random)
            {
                Interlocked.Increment(ref game._blind);
                return _plays.Decide(memory, random);
            }
        }
    }
}
