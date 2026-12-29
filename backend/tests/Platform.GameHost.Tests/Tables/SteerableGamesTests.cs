using System.Collections.Immutable;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Games.Catte;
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
using CaoRuaRules = Games.CaoRua;
using CatteRules = Games.Catte;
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
    public static TheoryData<string> Games => ["TienLen", "TienLenAfter", "SamLoc", "MauBinh", "Lieng", "Phom", "Poker", "PokerAfter", "XiTo", "Catte", "CatteAfter", "CaoRua"];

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
    public void Catte_names_its_three_instant_wins_and_ranks_them_above_any_hand_that_plays()
    {
        var game = new CatteGame();
        Assert.Equal(["four_of_a_kind", "same_suit", "all_below_six"], game.NamedHands);
        var deal = global::Platform.GameHost.Tests.Catte.CatteCards.DealOf(
            0, [(0, "7s 7c 7d 7h 2s 3c"), (1, "8h 9h Jh Qh Kh 3h"), (2, "2d 3d 4d 5d 4s 5c"), (3, "As Ac Ks Kd Qs Jc"), (4, "6s 8c 9d 10s Jd 2h")]);
        Assert.True(game.Holds(deal, 0, CatteGame.FourOfAKindHand));
        Assert.True(game.Holds(deal, 1, CatteGame.SameSuitHand));
        Assert.True(game.Holds(deal, 2, CatteGame.AllBelowSixHand));
        Assert.False(game.Holds(deal, 0, CatteGame.SameSuitHand));
        Assert.False(game.Holds(deal, 3, CatteGame.FourOfAKindHand));
        Assert.False(game.Holds(deal, 3, "anything"));

        // The stronger instant win above the weaker, any instant win above the strongest hand that plays, high cards above low ones.
        Assert.True(game.Strength(deal, 0) > game.Strength(deal, 1));
        Assert.True(game.Strength(deal, 1) > game.Strength(deal, 2));
        Assert.True(game.Strength(deal, 2) > game.Strength(deal, 3));
        Assert.True(game.Strength(deal, 3) > game.Strength(deal, 4));

        // Over many deals: a seat holds a named hand exactly when the rules see that instant win in it.
        var request = new DealRequest([new(0, 1), new(1, 2), new(2, 3), new(3, 4), new(4, 5), new(5, 6)], 1_000, Memory: null);
        for (var seed = 1; seed <= 300; seed++)
        {
            var drawn = (CatteRules.Deal)game.Draw(request, new SeededRandom(seed));
            foreach (var dealt in request.Seats)
            {
                var kind = CatteRules.InstantWins.KindOf(drawn.HandOf(dealt.Seat));
                Assert.Equal(kind == CatteRules.InstantWinKind.FourOfAKind, game.Holds(drawn, dealt.Seat, CatteGame.FourOfAKindHand));
                Assert.Equal(kind == CatteRules.InstantWinKind.SameSuit, game.Holds(drawn, dealt.Seat, CatteGame.SameSuitHand));
                Assert.Equal(kind == CatteRules.InstantWinKind.AllBelowSix, game.Holds(drawn, dealt.Seat, CatteGame.AllBelowSixHand));
                Assert.Equal(kind is not null, game.Strength(drawn, dealt.Seat) >= 1_000_000);
            }
        }
    }

    [Fact]
    public void Cao_Rua_names_ba_tay_and_jqk_hearts_and_its_strongest_seat_alone_is_the_seat_that_wins()
    {
        var game = new CaoRuaGame();
        Assert.Equal(["three_faces", "jqk_hearts"], game.NamedHands);

        // Two Ba Tây, J♥ Q♥ K♥ one of them: the tie draws 2♠ and 9♣ — seat 1 wins; seat 0 was tied to the end of the draws; seat 2 at 9.
        var deal = global::Platform.GameHost.Tests.CaoRua.CaoRuaCards.DealOf([(0, "Jh Qh Kh"), (1, "Js Qc Kd"), (2, "4s 5s Ks")], stockFirst: "2s 9c");
        Assert.True(game.Holds(deal, 0, CaoRuaGame.ThreeFacesHand));
        Assert.True(game.Holds(deal, 0, CaoRuaGame.JqkHeartsHand));
        Assert.True(game.Holds(deal, 1, CaoRuaGame.ThreeFacesHand));
        Assert.False(game.Holds(deal, 1, CaoRuaGame.JqkHeartsHand));
        Assert.False(game.Holds(deal, 2, CaoRuaGame.ThreeFacesHand));
        Assert.False(game.Holds(deal, 0, "anything"));
        Assert.True(game.Strength(deal, 1) > game.Strength(deal, 0));
        Assert.True(game.Strength(deal, 0) > game.Strength(deal, 2));

        // Over many deals: the strongest seat alone is the seat the rules say wins, extra draws and all; seats that share the pot (the
        // stock ran out on a tie) are the strongest together; a seat holds a named hand exactly when the rules see it in its cards.
        var (alone, shared, drawn) = (0, 0, 0);
        var random = new Random(20261217);
        for (var seed = 1; seed <= 20_000; seed++)
        {
            var count = random.Next(2, 10);
            var request = new DealRequest(
                [.. Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(count).Order().Select(seat => new DealtSeat(seat, 1001 + seat))], 1_000, Memory: null);
            var dealt = (CaoRuaRules.Deal)game.Draw(request, new SeededRandom(seed));
            var outcome = CaoRuaRules.RoundOutcome.Of(dealt);
            var strengths = request.Seats.Select(seat => (seat.Seat, Strength: game.Strength(dealt, seat.Seat))).ToList();
            var top = strengths.Max(seat => seat.Strength);
            Assert.Equal(outcome.Winners, strengths.Where(seat => seat.Strength == top).Select(seat => seat.Seat));
            Assert.All(strengths, seat => Assert.InRange(seat.Strength, 0, (1L << 53) - 1));
            (alone, shared, drawn) = (alone + (outcome.Winners.Length == 1 ? 1 : 0), shared + (outcome.Winners.Length > 1 ? 1 : 0), drawn + (outcome.ExtraRounds.IsEmpty ? 0 : 1));
            foreach (var seat in request.Seats)
            {
                Assert.Equal(CaoRuaRules.HandScore.Of(dealt.HandOf(seat.Seat)).IsThreeFaces, game.Holds(dealt, seat.Seat, CaoRuaGame.ThreeFacesHand));
                Assert.Equal(outcome.JqkHeartsSeat == seat.Seat, game.Holds(dealt, seat.Seat, CaoRuaGame.JqkHeartsHand));
            }
        }

        Assert.True(alone > 15_000 && drawn > 1_000, $"{alone} won alone, {shared} shared, {drawn} drew");
    }

    [Fact]
    public void The_admin_page_offers_exactly_the_named_hands_each_game_knows()
    {
        // Every version of every game, as the host makes them (CardTableModules): the portals play the generation-B ones.
        const global::Platform.Protocol.Tables.TableWireKind wire = global::Platform.Protocol.Tables.TableWireKind.GenerationB;
        ITableGame[] games =
        [
            .. TienLenRules.TienLenVariants.All.Select(variant => new TienLenGame(variant.GameId, wire)),
            .. global::Games.SamLoc.SamLocVariants.All.Select(variant => new SamLocGame(variant.GameId, wire)),
            .. MauBinhRules.MauBinhVariants.All.Select(variant => new MauBinhGame(variant.GameId, wire)),
            .. LiengRules.LiengVariants.All.Select(variant => new LiengGame(variant.GameId, wire)),
            .. PhomRules.PhomVariants.All.Select(variant => new PhomGame(variant.GameId, wire)),
            .. global::Games.XiTo.XiToVariants.All.Select(variant => new XiToGame(variant.GameId, wire)),
            new PokerGame(wire),
            new CatteGame(),
            new CaoRuaGame(),
        ];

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
        "Catte" => (new CatteGame(), new DealRequest([new(0, 1), new(2, 2), new(5, 3)], 1_000, Memory: null)),
        "CatteAfter" => (new CatteGame(), new DealRequest([new(1, 1), new(3, 2)], 1_000, new global::Platform.GameHost.Games.Catte.LastWinner(2))),
        "CaoRua" => (new CaoRuaGame(), new DealRequest([new(0, 1), new(4, 2), new(8, 3)], 1_000, Memory: null)),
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
