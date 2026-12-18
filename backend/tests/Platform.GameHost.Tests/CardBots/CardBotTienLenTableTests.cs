using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// Tiến Lên's bots at the generation-B clients' REAL tables (docs/THIET-KE-BOT-GAME-BAI.md §5.1): 2001, heavy bombs, whose round
/// ends at the first seat out, and 3001, Miền Nam, played until every place is taken — each on its own rules, handed by
/// <see cref="TienLenBotGame"/>, on the generation-B wire; the person — the owner — starts.
/// </summary>
public sealed partial class CardBotTableTests
{
    /// <param name="gameId">The version: 2001 or 3001, each on its rules.</param>
    /// <param name="seats">A table of two, one bot beside the person; or of four, three.</param>
    /// <param name="skill">2 the baseline · 3 the expert — at 2001 the super-expert too, on the truth its table shows it.</param>
    [Theory]
    [InlineData(TienLenVariants.HeavyBombsGameId, 2, 3)]
    [InlineData(TienLenVariants.HeavyBombsGameId, 4, 2)]
    [InlineData(TienLenVariants.StakeMultiplesGameId, 2, 3)]
    [InlineData(TienLenVariants.StakeMultiplesGameId, 4, 2)]
    public async Task At_a_generation_b_tien_len_table_the_bots_play_a_round_its_rules_take_and_leave_once_played(int gameId, int seats, short skill)
    {
        await using var world = await World.StartAsync(new TienLenGame(gameId, TableWireKind.GenerationB), new TienLenBotGame(gameId), seats, wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var beside = (short)(seats - 1);
        var director = world.Director(botsPerTable: beside, skill);
        await world.RunAsync(
            director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == beside && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == beside, "the bots seated and ready");

        var rules = TienLenVariants.Of(gameId).OtherRounds;
        var client = new TienLenBotPlayer(Person, rules, new NoviceBrain(rules), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish), "the round's result");

        // A win at the deal ends the round with ONE 252 — no 250, no move.
        if (!InstantWin(person.Watch))
        {
            Assert.Contains(TienLenWire.Deal, Commands(person.Watch));
            Assert.Contains(MovesIn(person.Watch, TienLenWire.Move), move => Bots.Contains(move.Player) && move.Played);
        }

        Assert.True(world.Log.Errors.Count == 0, string.Join(" | ", world.Log.Errors));
        BotsPlayedTheirOwnTurns(world);
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// Miền Nam's bots play on past a place (3001, <see cref="RoundEnding.AllPlaced"/>): the person passes whenever it may and a bot
    /// plays first at every deal, so the person never plays a card — the first bot out knocks it out ("cóng", <c>lT</c> 1, below
    /// every place) —, and the bots still playing lead the trick that place frees (<c>nR</c>) and play out the places left. The
    /// expert weighs its moves on the places its seat saw taken; no machine plays a bot's turn, and no coin is made or lost.
    /// </summary>
    [Fact]
    public async Task At_a_mien_nam_table_the_bots_play_on_past_a_place_and_the_seat_that_never_played_is_knocked_out()
    {
        const int gameId = TienLenVariants.StakeMultiplesGameId;
        await using var world = await World.StartAsync(new TienLenGame(gameId, TableWireKind.GenerationB), new TienLenBotGame(gameId), seats: 4, new LastSeatPlaysFirst(), wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;

        // A few rounds each: a round won at the deal takes no place, and one where a bot too never played before the first out ends
        // there — nobody is left to play on with —; another follows (one round in five or so).
        var director = world.Director(botsPerTable: 3, skill: 3, rounds: 6);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        var rules = TienLenVariants.Of(gameId).OtherRounds;
        var client = new TienLenBotPlayer(Person, rules, new PassesWheneverItMay(new NoviceBrain(rules)), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => PlayedOn(person.Watch) is not null, "a round played on past its first place");

        // Every round played out knocked the person out: thirteen cards, mark 1, below every place.
        var playedOut = Payloads(person.Watch).Where(payload => payload["cmd"]?.GetValue<long>() == TienLenWire.Finish && payload["fP"] is not null).ToList();
        Assert.All(playedOut, result =>
        {
            var mine = Assert.Single(Rows(result), row => PlayerOf(row["uid"]!) == Person);
            Assert.Equal((1L, 13), ((long)mine["lT"]!, mine["cs"]!.AsArray().Count));
            Assert.True((long)mine["wI"]! > (long)result["fP"]!["wI"]!);
        });

        // First place went out while the round went on — its row, with no card left, is not the play that ended the round.
        var onward = PlayedOn(person.Watch)!;
        var first = Assert.Single(Rows(onward), row => (long)row["wI"]! == 1);
        Assert.Contains(PlayerOf(first["uid"]!), Bots);
        Assert.Empty(first["cs"]!.AsArray());
        Assert.Contains(PlayerOf(onward["fP"]!["uid"]!), Bots);
        Assert.Contains(Payloads(person.Watch), payload => payload["cmd"]?.GetValue<long>() == TienLenWire.Move && payload["nR"]?.GetValue<bool>() == true);

        Assert.True(world.Log.Errors.Count == 0, string.Join(" | ", world.Log.Errors));
        var settled = world.Store.Rounds.Where(round => world.Store.StatusOf(round) == CardRoundStatus.Settled).ToList();
        Assert.NotEmpty(settled);
        Assert.All(settled, round =>
        {
            var botSeats = ((HoldRequest)world.Store.Calls.First(call => call.What == "hold" && call.RoundId == round).Request!).Seats
                .Where(seat => Bots.Contains(seat.PlayerId)).Select(seat => seat.Seat).ToHashSet();
            Assert.Equal(3, botSeats.Count);
            Assert.All(SettledSeats(world, round).Where(seat => botSeats.Contains(seat.Seat)), seat => Assert.Equal(0, seat.MachineTurns));
        });
        Assert.Equal(coins, world.Store.Total);
    }

    // The first 252 of a round played on past its first place: fP, the play that ended it, took the second place or a later one.
    private static JsonObject? PlayedOn(RecordingWatch watch) =>
        Payloads(watch).FirstOrDefault(payload => payload["cmd"]?.GetValue<long>() == TienLenWire.Finish && payload["fP"] is JsonObject last && (long)last["wI"]! >= 2);

    private static List<JsonObject> Rows(JsonObject result) => [.. result["ps"]!.AsArray().OfType<JsonObject>()];

    /// <summary>A seat that passes whenever the rules let it, and leads as its brain would when it must.</summary>
    private sealed class PassesWheneverItMay(ISeatBrain leads) : ISeatBrain
    {
        public Move Decide(SeatMemory memory, IShuffleSource random) => memory.OnTable is null ? leads.Decide(memory, random) : Move.Pass;
    }

    /// <summary>
    /// The table's draws, but the seat that plays first is the table's last at every deal: <c>Deal.Shuffle</c> draws it after the
    /// 51 draws of its cards, the last of which is below 2. The person sits down first, at the first seat: a bot plays first.
    /// </summary>
    private sealed class LastSeatPlaysFirst : IRandomSource
    {
        private readonly CryptoRandomSource _cards = new();
        private int _bound;

        public int NextBelow(int exclusiveUpperBound)
        {
            var drawn = _bound == 2 && exclusiveUpperBound <= 4 ? exclusiveUpperBound - 1 : _cards.NextBelow(exclusiveUpperBound);
            _bound = exclusiveUpperBound;
            return drawn;
        }
    }
}
