using System.Collections.Immutable;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Lieng;
using Platform.Infrastructure.Backoffice;
using LiengRules = Games.Lieng;
using MauBinhRules = Games.MauBinh;
using PhomRules = Games.Phom;
using PokerRules = Games.Poker;
using TienLenRules = Games.TienLen;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The five card games as the admin's levers steer them (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §3, §5): each game's deal is
/// its draw made a round — the same source, the same round — and each game's strength orders hands as it claims to.
/// </summary>
public sealed class SteerableGamesTests
{
    public static TheoryData<string> Games => ["TienLen", "TienLenAfter", "SamLoc", "MauBinh", "Lieng", "Phom", "Poker", "PokerAfter", "XiTo"];

    [Theory]
    [MemberData(nameof(Games))]
    public void A_games_deal_is_its_draw_made_a_round(string name)
    {
        var (game, request) = Of(name);
        var steerable = Assert.IsAssignableFrom<ISteerableDeal>(game);
        for (var seed = 1; seed <= 25; seed++)
        {
            var dealt = Assert.IsType<RoundStep.Moved>(game.Deal(request, new SeededRandom(seed)).Begin());
            var drawn = Assert.IsType<RoundStep.Moved>(steerable.Round(request, steerable.Draw(request, new SeededRandom(seed))).Begin());

            Assert.Equal(Told(dealt), Told(drawn));
            Assert.Equal(dealt.Clock, drawn.Clock);
            Assert.Equal(dealt.Finished is null, drawn.Finished is null);
        }
    }

    [Fact]
    public void Lieng_strengths_compare_exactly_as_the_hands_do_at_a_showdown()
    {
        var game = new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1), new(1, 2), new(3, 3), new(4, 4), new(6, 5), new(8, 6)], 1_000, Memory: null) { Chips = [5_000, 5_000, 5_000, 5_000, 5_000, 5_000] };
        var compared = 0;
        for (var seed = 1; seed <= 400; seed++)
        {
            var drawn = game.Draw(request, new SeededRandom(seed));
            var deal = LiengRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new LiengShuffle(new SeededRandom(seed)));
            foreach (var a in request.Seats)
            {
                foreach (var b in request.Seats.Where(b => b.Seat != a.Seat))
                {
                    Assert.Equal(
                        Math.Sign(LiengRules.Hand.Compare(deal.HandOf(a.Seat), deal.HandOf(b.Seat))),
                        Math.Sign(game.Strength(drawn, a.Seat).CompareTo(game.Strength(drawn, b.Seat))));
                    compared++;
                }

                Assert.Equal(deal.HandOf(a.Seat).Kind == LiengRules.HandKind.Triple, game.Holds(drawn, a.Seat, LiengGame.TripleHand));
                Assert.Equal(deal.HandOf(a.Seat).Kind == LiengRules.HandKind.Straight, game.Holds(drawn, a.Seat, LiengGame.StraightHand));
            }
        }

        Assert.Equal(400 * 6 * 5, compared);
    }

    [Fact]
    public void Poker_strengths_compare_exactly_as_the_final_hands_do_at_a_showdown()
    {
        var game = new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1), new(1, 2), new(3, 3), new(4, 4), new(6, 5), new(8, 6)], 1_000, Memory: null) { Chips = [50_000, 50_000, 50_000, 50_000, 50_000, 50_000] };
        var compared = 0;
        for (var seed = 1; seed <= 400; seed++)
        {
            var drawn = game.Draw(request, new SeededRandom(seed));
            var deal = PokerRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new PokerShuffle(new SeededRandom(seed)));
            PokerRules.HandValue Final(int seat) => PokerRules.HandEvaluator.Evaluate([.. deal.HoleOf(seat).Cards, .. deal.Board]);
            foreach (var a in request.Seats)
            {
                foreach (var b in request.Seats.Where(b => b.Seat != a.Seat))
                {
                    Assert.Equal(Math.Sign(Final(a.Seat).CompareTo(Final(b.Seat))), Math.Sign(game.Strength(drawn, a.Seat).CompareTo(game.Strength(drawn, b.Seat))));
                    compared++;
                }

                Assert.Equal(Final(a.Seat).Category == PokerRules.HandCategory.FourOfAKind, game.Holds(drawn, a.Seat, PokerGame.FourOfAKindHand));
                Assert.Equal(
                    Final(a.Seat).Category is PokerRules.HandCategory.StraightFlush or PokerRules.HandCategory.RoyalFlush,
                    game.Holds(drawn, a.Seat, PokerGame.StraightFlushHand));
            }
        }

        Assert.Equal(400 * 6 * 5, compared);
    }

    [Fact]
    public void Tien_Len_ranks_an_instant_win_above_any_hand_and_twos_above_low_cards()
    {
        // Four twos win at the deal of a round that is not the table's first; at the opening round they are only a strong hand.
        var fourTwos = TienLenSet("2S 2C 2D 2H 3S 5C 7D 9H JS KC 4D 6H 8S");
        Assert.True(TienLenStrength.Of(fourTwos, TienLenRules.LightBombs.LightBombsRules.OtherRounds.InstantWins) >= TienLenStrength.InstantWin);
        Assert.True(TienLenStrength.Of(fourTwos, TienLenRules.LightBombs.LightBombsRules.OpeningRound.InstantWins) < TienLenStrength.InstantWin);

        var twoTwos = TienLenSet("2S 2C 3D 4H 6S 8C 9D JH QS KC AD 5H 7S");
        var noTwo = TienLenSet("3S 3C 3D 4H 6S 8C 9D JH QS KC AD 5H 7S");
        Assert.True(TienLenStrength.Of(twoTwos, TienLenRules.LightBombs.LightBombsRules.OtherRounds.InstantWins) > TienLenStrength.Of(noTwo, TienLenRules.LightBombs.LightBombsRules.OtherRounds.InstantWins));
    }

    [Fact]
    public void Mau_Binh_finds_the_naturals_a_hand_can_declare_and_ranks_them_above_rows()
    {
        Assert.Equal(MauBinhRules.NaturalKind.Dragon, MauBinhStrength.NaturalOf(MauBinhHand("AS 2C 3D 4H 5S 6C 7D 8H 9S TC JD QH KS")));
        Assert.Equal(MauBinhRules.NaturalKind.SixPairs, MauBinhStrength.NaturalOf(MauBinhHand("AS AC 3D 3H 5S 5C 7D 7H 9S 9C JD JH KS")));

        // Five spades, five hearts, three clubs — dealt mixed: only a layout by suit shows the three flushes.
        var flushes = MauBinhHand("2S 2H AC 4S 5H QC 6S 7H KC 8S 9H TS JH");
        Assert.Null(MauBinhRules.Naturals.Of(MauBinhRules.Arrangement.Of(flushes)));
        Assert.Equal(MauBinhRules.NaturalKind.ThreeFlushes, MauBinhStrength.NaturalOf(flushes));

        var rows = MauBinhHand("AS KC QD 2H 4S 6C 8D TH 3S 5C 7D 9H 9S");
        Assert.Null(MauBinhStrength.NaturalOf(rows));
        Assert.True(MauBinhStrength.Of(flushes) > MauBinhStrength.Natural);
        Assert.True(MauBinhStrength.Of(rows) < MauBinhStrength.Natural);

        // Four of a kind and a full house lay out stronger rows than thirteen cards that pair nothing.
        Assert.True(MauBinhStrength.Of(MauBinhHand("AS AC AD AH KS KC KD 2H 4S 6C 8D TH 3S")) > MauBinhStrength.Of(rows));
    }

    [Fact]
    public void Phom_ranks_a_hand_laid_in_melds_above_one_that_melds_nothing()
    {
        var game = new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var melded =PhomRules.CardSet.Of([.. "AS AC AD 5S 5C 5D 9S 9C 9D".Split(' ').Select(PhomCard)]);
        var scattered = PhomRules.CardSet.Of([.. "KS QC JD TH 8S 6C 4D 2H 7S".Split(' ').Select(PhomCard)]);
        var stock = PhomRules.CardSet.FullDeck.Except(melded).Except(scattered).Take(PhomRules.Deal.StockSize(2) + 1).ToList();

        // The first seat holds a tenth card: the stock's first.
        var deal = new PhomRules.Deal([new(0, melded.Union(PhomRules.CardSet.Of(stock[0]))), new(1, scattered)], firstSeat: 0, stock.Skip(1));

        Assert.True(game.Strength(deal, 0) > game.Strength(deal, 1));
        Assert.Empty(game.NamedHands);
        Assert.False(game.Holds(deal, 0, "anything"));
    }

    [Fact]
    public void The_admin_page_offers_exactly_the_named_hands_each_game_knows()
    {
        ITableGame[] games = [new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new SamLocGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin)];

        Assert.Equal(games.Select(game => (short)game.GameId).Order(), CardDealAdmin.NamedHands.Keys.Order());
        foreach (var game in games)
        {
            Assert.Equal(((ISteerableDeal)game).NamedHands, CardDealAdmin.NamedHands[(short)game.GameId]);
        }
    }

    private static (ITableGame Game, DealRequest Request) Of(string name) => name switch
    {
        "TienLen" => (new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(1, 2), new(2, 3), new(3, 4)], 1_000, Memory: null)),
        "TienLenAfter" => (new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(2, 3)], 1_000, TienLenGame.DealtHere)),
        "SamLoc" => (new SamLocGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(1, 2), new(3, 3)], 1_000, Memory: null)),
        "MauBinh" => (new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(1, 2), new(2, 3), new(3, 4)], 1_000, Memory: null)),
        "Lieng" => (new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(2, 2), new(4, 3)], 1_000, Memory: null) { Chips = [10_000, 10_000, 10_000] }),
        "Phom" => (new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(1, 2), new(2, 3), new(3, 4)], 1_000, Memory: null)),
        "Poker" => (new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(2, 2), new(4, 3)], 1_000, Memory: null) { Chips = [40_000, 2_000, 200_000] }),
        "PokerAfter" => (new PokerGame(global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(1, 1), new(5, 2)], 1_000, new PokerMemory(5)) { Chips = [40_000, 40_000] }),
        "XiTo" => (new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new DealRequest([new(0, 1), new(2, 2), new(4, 3)], 1_000, Memory: null) { Chips = [10_000, 2_000, 50_000] }),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "No such game."),
    };

    // Everything a step tells, in order, each frame as its recipients read it.
    private static ImmutableArray<string> Told(RoundStep.Moved step) =>
    [
        .. step.Tell.Select(told => told switch
        {
            Narration.Public(var frame) => $"all {frame.ToWire().ToJsonString()}",
            Narration.Private(var frame) => $"seat {frame.Seat} {frame.ToWire().ToJsonString()}",
            Narration.AllExcept(var seat, var frame) => $"all but {seat} {frame.ToWire().ToJsonString()}",
            Narration.Undealt(var frame) => $"undealt {frame.ToWire().ToJsonString()}",
            _ => throw new InvalidOperationException("A narration of no known kind."),
        }),
    ];

    // "AS", "TC", "KH": the face (A, 2-9, T, J, Q, K) and the suit (S C D H), as code (face - 1) × 4 + suit.
    private static int Code(string card)
    {
        var face = "A23456789TJQK".IndexOf(card[0], StringComparison.Ordinal) + 1;
        var suit = "SCDH".IndexOf(card[1], StringComparison.Ordinal);
        Assert.True(face > 0 && suit >= 0, card);
        return ((face - 1) * 4) + suit;
    }

    private static TienLenRules.CardSet TienLenSet(string cards) => TienLenRules.CardSet.Of([.. cards.Split(' ').Select(card => new TienLenRules.Card(Code(card)))]);

    private static ImmutableArray<MauBinhRules.Card> MauBinhHand(string cards) => [.. cards.Split(' ').Select(card => new MauBinhRules.Card(Code(card)))];

    private static PhomRules.Card PhomCard(string card) => new(Code(card));

    private sealed class PokerShuffle(IRandomSource random) : PokerRules.IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }

    private sealed class LiengShuffle(IRandomSource random) : LiengRules.IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}
