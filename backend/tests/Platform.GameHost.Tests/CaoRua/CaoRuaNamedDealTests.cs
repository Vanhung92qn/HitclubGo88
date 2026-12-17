using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using SeededRandom = Platform.GameHost.Tests.Catte.SeededRandom;

namespace Platform.GameHost.Tests.CaoRua;

/// <summary>
/// The admin's set hand of J♥ Q♥ K♥ (contract §16 R8; the lead's choice C, 2026-12-17): a given seat is dealt it once in 22,100 deals,
/// and the frame's 20,000 drawn deals would miss it four times in ten, so the game BUILDS it (<see cref="ISteerableDeal.DrawHolding"/>).
/// Through the dealer the tables use, the levers naming the hand: every deal a whole deck, the seat holding exactly J♥ Q♥ K♥, every
/// other card drawn from the table's source; Ba Tây, which drawn deals find, is still looked for among them.
/// </summary>
public sealed class CaoRuaNamedDealTests
{
    [Fact]
    public void A_set_hand_of_jqk_hearts_deals_its_seat_jqk_hearts_at_every_one_of_a_thousand_deals()
    {
        var game = new PlayedCaoRua();
        var layout = new Random(20261217);
        var spread = new HashSet<int>();
        var hits = 0;
        for (var round = 1; round <= 1_000; round++)
        {
            // Two to nine seats of the nine, the set hand's player at any of them; the table's source a seeded one, then (the last
            // 200) the cryptographic one the tables are given.
            var seats = Enumerable.Range(0, 9).OrderBy(_ => layout.Next()).Take(layout.Next(2, 10)).Order().Select(seat => new DealtSeat(seat, 1001 + seat)).ToImmutableArray();
            var target = seats[layout.Next(seats.Length)];
            IRandomSource source = round <= 800 ? new SeededRandom(round) : new CryptoRandomSource();
            var request = new DealRequest(seats, 1_000, Memory: null);
            var levers = new NamedLevers(new DealSteer(0, [.. seats.Select(_ => 0)], new SetHand(round, target.PlayerId, SetHandKind.Named, CaoRuaGame.JqkHeartsHand)));

            var dealt = new TableDealer(levers, NullLogger.Instance).Deal(game, 1, round, request, source);

            var deal = Assert.IsType<Deal>(game.Played);
            Assert.Equal(Enumerable.Range(0, Card.DeckSize), deal.Hands.SelectMany(hand => hand.Cards).Concat(deal.Stock).Select(card => card.Code).Order());
            Assert.Equal(seats.Select(seat => seat.Seat), deal.Hands.Select(hand => hand.Seat));
            var hit = RoundOutcome.JqkHeartsCodes.SequenceEqual(deal.HandOf(target.Seat).Select(card => card.Code).Order());
            Assert.True(
                levers.Steered.Single() is { Lever: DealLever.SetHand, Goal: "named:jqk_hearts", Reached: var reached, SetHand.Id: var id } && reached == hit && id == round,
                $"round {round}: {levers.Steered.SingleOrDefault()}");

            // What the round tells: each seat its own three cards, to it alone, and to whoever was not dealt a deal with no card.
            var told = Assert.IsType<RoundStep.Moved>(dealt.Begin()).Tell;
            Assert.All(told, narration => Assert.True(narration is Narration.Private or Narration.Undealt, $"{narration}"));
            Assert.Empty(Assert.IsType<Narration.Undealt>(Assert.Single(told, narration => narration is Narration.Undealt)).Frame.ToWire()[1]!["cs"]!.AsArray());
            var hands = told.OfType<Narration.Private>().ToDictionary(
                narration => narration.Frame.Seat, narration => narration.Frame.ToWire()[1]!["cs"]!.AsArray().Select(code => (int)code!.GetValue<long>()).ToArray());
            Assert.Equal(seats.Select(seat => seat.Seat), hands.Keys.Order());
            Assert.All(hands, hand => Assert.Equal(deal.HandOf(hand.Key).Select(card => card.Code), hand.Value));
            spread.UnionWith(hands.Where(hand => hand.Key != target.Seat).SelectMany(hand => hand.Value));
            hits += hit ? 1 : 0;
        }

        // Every deal hit (drawn deals alone, about six in ten would); and the other seats were dealt, over the thousand, every card
        // but the three.
        Assert.True(hits == 1_000, $"{hits} of 1,000 deals dealt J♥ Q♥ K♥ to their seat");
        Assert.Equal(Enumerable.Range(0, Card.DeckSize).Except(RoundOutcome.JqkHeartsCodes), spread.Order());
    }

    [Fact]
    public void A_set_hand_of_ba_tay_is_looked_for_among_the_deals_the_table_draws()
    {
        // Ba Tây: one deal in a hundred gives it a seat — the game builds none, and the frame draws deals until one holds it.
        var game = new PlayedCaoRua();
        var seats = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(4, 1005), new DealtSeat(8, 1009));
        Assert.Null(((ISteerableDeal)game).DrawHolding(new DealRequest(seats, 1_000, Memory: null), new SeededRandom(1), 4, CaoRuaGame.ThreeFacesHand));
        var levers = new NamedLevers(new DealSteer(0, [0, 0, 0], new SetHand(7, 1005, SetHandKind.Named, CaoRuaGame.ThreeFacesHand)));

        new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 7, new DealRequest(seats, 1_000, Memory: null), new SeededRandom(17));

        Assert.True(HandScore.Of(Assert.IsType<Deal>(game.Played).HandOf(4)).IsThreeFaces);
        Assert.True(game.Draws > 1, $"{game.Draws} deals drawn");
        Assert.True(levers.Steered.Single() is { Goal: "named:three_faces", Reached: true });
    }

    /// <summary>The levers a test fixes: the same answer for every deal, and every steered deal kept.</summary>
    private sealed class NamedLevers(DealSteer steer) : IDealLevers
    {
        public List<DealSteered> Steered { get; } = [];

        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) => steer;

        void IDealLevers.Steered(DealSteered steered) => Steered.Add(steered);

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    /// <summary>Cào Rùa as the host has it, the deal it made a round kept — the stock too, which no frame tells.</summary>
    private sealed class PlayedCaoRua : ITableGame, ISteerableDeal
    {
        private readonly CaoRuaGame _game = new();

        public object? Played { get; private set; }

        public int Draws { get; private set; }

        public int GameId => _game.GameId;

        public TableRules Rules => _game.Rules;

        public IReadOnlySet<long> RoomCommands => _game.RoomCommands;

        public ImmutableArray<string> NamedHands => _game.NamedHands;

        public long HoldFor(long stake, int dealt) => _game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => _game.ParametersOf(request);

        public JsonArray Snapshot(TableSnapshot table) => _game.Snapshot(table);

        public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

        public object Draw(DealRequest request, IRandomSource random)
        {
            Draws++;
            return _game.Draw(request, random);
        }

        public long Strength(object drawn, int seat) => _game.Strength(drawn, seat);

        public bool Holds(object drawn, int seat, string named) => _game.Holds(drawn, seat, named);

        public ITableRound Round(DealRequest request, object drawn)
        {
            Played = drawn;
            return _game.Round(request, drawn);
        }

        public object? DrawHolding(DealRequest request, IRandomSource random, int seat, string named) => _game.DrawHolding(request, random, seat, named);
    }
}
