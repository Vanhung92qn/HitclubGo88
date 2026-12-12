using System.Collections.Immutable;
using Games.TienLen.HeavyBombs;
using static Games.TienLen.Tests.HeavyBombsMaximumLossTests;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// HeavyBombs, Tiến Lên "Đếm Lá" of the Hitclub and Go88 clients (resources/Help/luatCHoiTldl.png): its numbers, its
/// eleven instant wins, and a chain of chops paid to its last chopper ("A không hoàn", owner decision 2026-12-12). What
/// it can cost a seat at most is proved in <see cref="HeavyBombsMaximumLossTests"/>.
/// </summary>
public sealed class HeavyBombsTests
{
    private const long Stake = 1_000;

    // The owner's reading of the sheet, written out once more on purpose: this list and the constants must agree.
    private const int RedTwoPrice = 6;
    private const int BlackTwoPrice = 3;
    private const int ThreePairStraightPrice = 14;
    private const int FourOfAKindPrice = 14;
    private const int FourPairStraightPrice = 18;

    /// <summary>
    /// "Heo đỏ: Phạt 6 lá. Heo đen: Phạt 3 lá. Ba Đôi Thông: Phạt 14 lá. Tứ Quý: Phạt 14 lá. Bốn Đôi Thông: Phạt 18 lá.
    /// Cóng: Phạt 26 lá + tính thối. Tới trắng: Mỗi người còn lại sẽ bị phạt 26 lá." And the rake [SUY]: 2%.
    /// </summary>
    [Fact]
    public void The_numbers_are_the_rule_sheets()
    {
        var prices = HeavyBombsRules.Prices;
        Assert.Equal(
            (RedTwoPrice, BlackTwoPrice, ThreePairStraightPrice, FourOfAKindPrice, FourPairStraightPrice, 26, 26, 112),
            (prices.RedTwo, prices.BlackTwo, prices.ThreePairStraight, prices.FourOfAKind, prices.FourPairStraight, prices.NeverPlayed, prices.InstantWin, prices.MaximumBillInCards));
        Assert.Equal(200, HeavyBombsRules.DefaultRakeBasisPoints);
        Assert.Equal(ChainedChopPayee.LastChopper, HeavyBombsRules.Rules.ChainedChops);
        Assert.Equal(ChainedChopPayee.EachChopper, LightBombsRules.OpeningRound.ChainedChops);
        Assert.Equal(ChainedChopPayee.EachChopper, LightBombsRules.OtherRounds.ChainedChops);
    }

    /// <summary>
    /// "Ăn trắng: Sảnh rồng đồng hoa &gt; Sảnh rồng &gt; Đồng hoa &gt; 6 đôi thông &gt; 5 đôi thông &gt; 4 đôi thông có 3 bích &gt; 3
    /// đôi thông có 3 bích &gt; 6 đôi &gt; 2 tứ quý &gt; tứ quý heo &gt; tứ quý 3": one list, in force in every round.
    /// </summary>
    [Fact]
    public void The_eleven_instant_wins_are_the_sheets_in_its_order()
    {
        Assert.Equal(
            [
                InstantWinKind.SameColorDragonStraight,
                InstantWinKind.DragonStraight,
                InstantWinKind.SameColor,
                InstantWinKind.SixPairStraight,
                InstantWinKind.FivePairStraight,
                InstantWinKind.FourPairStraightWithThreeOfSpades,
                InstantWinKind.ThreePairStraightWithThreeOfSpades,
                InstantWinKind.SixPairs,
                InstantWinKind.TwoFoursOfAKind,
                InstantWinKind.FourTwos,
                InstantWinKind.FourThrees,
            ],
            HeavyBombsRules.Rules.InstantWins);
        Assert.Equal(Enum.GetValues<InstantWinKind>().OrderDescending(), HeavyBombsRules.Rules.InstantWins);
    }

    /// <summary>"2 Tứ Quý": all four cards of two ranks, the twos a rank like any other.</summary>
    [Fact]
    public void Two_fours_of_a_kind()
    {
        Assert.True(Holds("3s 3c 3d 3h 9s 9c 9d 9h 5s 7c Jd Kh Ad", InstantWinKind.TwoFoursOfAKind));
        Assert.True(Holds("2s 2c 2d 2h Ks Kc Kd Kh 5s 7c 9d Jh As", InstantWinKind.TwoFoursOfAKind));
        Assert.False(Holds("Ks Kc Kd Kh 5s 7c 9d Jh As 3s 4c 6d 8h", InstantWinKind.TwoFoursOfAKind));
        Assert.False(Holds("Ks Kc Kd 5s 5c 5d 9d Jh As 3s 4c 6d 8h", InstantWinKind.TwoFoursOfAKind));

        // Four twos and four kings are both kinds; the list names the two fours of a kind, which comes first.
        Assert.Equal(InstantWinKind.TwoFoursOfAKind, InstantWins.Find(Cards("2s 2c 2d 2h Ks Kc Kd Kh 5s 7c 9d Jh As"), HeavyBombsRules.Rules.InstantWins));
    }

    /// <summary>"4 Đôi Thông có 3 Bích": pairs of threes, fours, fives and sixes, the 3♠ among them.</summary>
    [Fact]
    public void Four_pair_straights_with_the_three_of_spades()
    {
        Assert.True(Holds("3s 3c 4s 4d 5c 5h 6s 6d 9s Jc Kd Ah 2c", InstantWinKind.FourPairStraightWithThreeOfSpades));
        Assert.False(Holds("3c 3d 4s 4d 5c 5h 6s 6d 9s Jc Kd Ah 2c", InstantWinKind.FourPairStraightWithThreeOfSpades));   // no 3♠
        Assert.False(Holds("3s 3c 4s 4d 5c 5h 6s 7d 9s Jc Kd Ah 2c", InstantWinKind.FourPairStraightWithThreeOfSpades));   // three pairs
        Assert.False(Holds("3s 4c 4s 4d 5c 5h 6s 6d 7s 7c Kd Ah 2c", InstantWinKind.FourPairStraightWithThreeOfSpades));   // 4-5-6-7, not from the 3
        Assert.True(Holds("3s 3c 4s 4d 5c 5h 6s 7d 9s Jc Kd Ah 2c", InstantWinKind.ThreePairStraightWithThreeOfSpades));

        // Both kinds: the four pairs come first.
        Assert.Equal(
            InstantWinKind.FourPairStraightWithThreeOfSpades,
            InstantWins.Find(Cards("3s 3c 4s 4d 5c 5h 6s 6d 9s Jc Kd Ah 2c"), HeavyBombsRules.Rules.InstantWins));
    }

    /// <summary>"Sảnh Rồng Đồng Hoa": a dragon straight of one colour, read by colour as "Đồng hoa" is (owner decision 2026-12-12).</summary>
    [Fact]
    public void The_same_colour_dragon_straight()
    {
        const string Red = "3d 4h 5d 6h 7d 8h 9d 10h Jd Qh Kd Ah 2d";
        const string Black = "3s 4c 5s 6c 7s 8c 9s 10c Js Qc Ks Ac 2c";
        const string Mixed = "3d 4h 5d 6h 7d 8h 9d 10h Jd Qh Kd Ah 2s";
        Assert.True(Holds(Red, InstantWinKind.SameColorDragonStraight));
        Assert.True(Holds(Black, InstantWinKind.SameColorDragonStraight));
        Assert.False(Holds(Mixed, InstantWinKind.SameColorDragonStraight));
        Assert.True(Holds(Mixed, InstantWinKind.DragonStraight));
        Assert.False(Holds("3d 3h 5d 6h 7d 8h 9d 10h Jd Qh Kd Ah 2d", InstantWinKind.SameColorDragonStraight));   // all red, no four

        Assert.Equal(InstantWinKind.SameColorDragonStraight, InstantWins.Find(Cards(Red), HeavyBombsRules.Rules.InstantWins));
        Assert.Equal(InstantWinKind.DragonStraight, InstantWins.Find(Cards(Mixed), HeavyBombsRules.Rules.InstantWins));
    }

    /// <summary>
    /// "A không hoàn": seat 0 plays the 2♥, seat 1 chops it with three pair-straights, seat 2 chops those with a four of a
    /// kind, seat 3 chops that with four pair-straights and then goes out. Each seat owes the price of its own cards —
    /// seat 0 its two (6), seat 1 its three pair-straights (14), seat 2 its four of a kind (14) — and all of it goes to
    /// seat 3, the chain's last chopper. Played under the real rules: no hand of the deal wins at the deal. The same moves
    /// under a chopper-paid chain move the same debts to other seats, and nothing else.
    /// </summary>
    [Fact]
    public void A_chain_of_chops_is_paid_to_its_last_chopper_each_seat_paying_for_its_own_cards()
    {
        var deal = DealOf(
            firstSeat: 0,
            "2h 3s 4s 5h 6d 7h 8s 9d 10d Jd Qd As Ac",
            "5s 5d 6s 6c 7c 7d 3c 3h 4c 8c 9h 2s 2c",
            "Ks Kc Kd Kh 4h 8d 8h 10h Jh Qh Ad Ah 2d",
            "9s 9c 10s 10c Js Jc Qs Qc 3d 4d 5c 6h 7s");
        (int Seat, string Move)[] moves =
        [
            (0, "2h"), (1, "5s 5d 6s 6c 7c 7d"), (2, "Ks Kc Kd Kh"), (3, "9s 9c 10s 10c Js Jc Qs Qc"),
            (0, Pass), (1, Pass), (2, Pass), (3, "3d 4d 5c 6h 7s"),
        ];

        var (outcome, moved) = Play(deal, HeavyBombsRules.Rules, moves);
        Assert.Equal(3, outcome.WinnerSeat);
        Assert.Equal(
            [
                new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2h"), PriceInCards: 6),
                new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("5s 5d 6s 6c 7c 7d"), PriceInCards: 14) { ChopsAChop = true },
                new Chop(ChopperSeat: 3, ChoppedSeat: 2, Combo("Ks Kc Kd Kh"), PriceInCards: 14) { ChopsAChop = true },
            ],
            outcome.Chops);

        // On the table, chop by chop: the seat chopped hands on everything the chain has taken so far.
        Assert.Equal([6, 20, 34], moved);

        var settlement = CardCountSettlement.Settle(outcome, Stake, HeavyBombsRules.DefaultRakeBasisPoints, HeavyBombsRules.Prices.MaximumLoss(Stake, 4));
        Assert.Equal([Line(SettlementReason.CardsLeft, 12, 12), Line(SettlementReason.ChopPaid, 1, 6)], SeatOf(settlement, 0).Owes);
        Assert.Equal([Line(SettlementReason.CardsLeft, 7, 7), Line(SettlementReason.HeldBlackTwo, 2, 6), Line(SettlementReason.ChopPaid, 1, 14)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.CardsLeft, 9, 9), Line(SettlementReason.HeldRedTwo, 1, 6), Line(SettlementReason.ChopPaid, 1, 14)], SeatOf(settlement, 2).Owes);
        Assert.Empty(SeatOf(settlement, 1).Receives);
        Assert.Empty(SeatOf(settlement, 2).Receives);
        Assert.Equal([Line(SettlementReason.Collected, 3, 40), Line(SettlementReason.ChopReceived, 3, 34)], SeatOf(settlement, 3).Receives);
        Assert.Equal([-18_000, -27_000, -29_000, 73_200], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(800, settlement.Rake);

        // Every chop paid to its own chopper instead: what each seat OWES is the same, line for line; only who is paid moves.
        var eachChopper = new TienLenRules(HeavyBombsRules.Rules.InstantWins, HeavyBombsRules.Prices, ChainedChopPayee.EachChopper);
        var (sameMoves, movedOneByOne) = Play(deal, eachChopper, moves);
        var chopperPaid = CardCountSettlement.Settle(sameMoves, Stake, HeavyBombsRules.DefaultRakeBasisPoints);
        Assert.Equal([6, 14, 14], movedOneByOne);
        Assert.Equal(
            settlement.Seats.SelectMany(seat => seat.Owes.Select(line => (seat.Seat, line))),
            chopperPaid.Seats.SelectMany(seat => seat.Owes.Select(line => (seat.Seat, line))));
        Assert.Equal([-18_000, -21_000, -15_000, 53_200], chopperPaid.Seats.Select(seat => seat.Net));
    }

    /// <summary>
    /// Twelve fours of a kind chopped in a row: seat 0 plays the 2♦, then the fours of a kind from the threes to the aces
    /// each chop the one before, seat after seat, and seat 0's four aces end the round. Each seat owes its own three fours of
    /// a kind chopped (42) — seat 0 its two and two fours of a kind (34), to itself — and seat 0, the last chopper, is paid
    /// all twelve things (160). Nobody owes more than 49 cards, far below 112. (Had a chopped seat to pay for everything
    /// the chain had taken - the option the owner turned down - seat 3 would owe 167.) Every hand here is an instant win of
    /// the eleven (three fours of a kind are six pairs): the round is played with the prices alone.
    /// </summary>
    [Fact]
    public void Twelve_fours_of_a_kind_chopped_in_a_row_cost_each_seat_its_own_cards_alone()
    {
        var deal = DealOf(
            firstSeat: 0,
            "2d 6s 6c 6d 6h 10s 10c 10d 10h As Ac Ad Ah",
            "2h 3s 3c 3d 3h 7s 7c 7d 7h Js Jc Jd Jh",
            "2s 4s 4c 4d 4h 8s 8c 8d 8h Qs Qc Qd Qh",
            "2c 5s 5c 5d 5h 9s 9c 9d 9h Ks Kc Kd Kh");
        Assert.Equal(InstantWinKind.SixPairs, Round.Start(deal, HeavyBombsRules.Rules).State.Outcome!.InstantWin);

        string[] ranks = ["3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A"];
        (int Seat, string Move)[] moves =
        [
            (0, "2d"),
            .. ranks.Select((rank, i) => ((i + 1) % 4, $"{rank}s {rank}c {rank}d {rank}h")),
        ];
        var (outcome, moved) = Play(deal, PricesAlone, moves);

        Assert.Equal(0, outcome.WinnerSeat);
        Assert.Equal(12, outcome.Chops.Length);
        Assert.False(outcome.Chops[0].ChopsAChop);
        Assert.All(outcome.Chops.Skip(1), chop => Assert.True(chop.ChopsAChop));
        Assert.Equal(Enumerable.Range(0, 12).Select(i => 6 + (14 * i)), moved);

        var settlement = CardCountSettlement.Settle(outcome, Stake, HeavyBombsRules.DefaultRakeBasisPoints, HeavyBombsRules.Prices.MaximumLoss(Stake, 4));
        Assert.Equal([Line(SettlementReason.ChopPaid, 3, 34)], SeatOf(settlement, 0).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 3, 15), Line(SettlementReason.ChopReceived, 12, 160)], SeatOf(settlement, 0).Receives);
        Assert.Equal([Line(SettlementReason.CardsLeft, 1, 1), Line(SettlementReason.HeldRedTwo, 1, 6), Line(SettlementReason.ChopPaid, 3, 42)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.CardsLeft, 1, 1), Line(SettlementReason.HeldBlackTwo, 1, 3), Line(SettlementReason.ChopPaid, 3, 42)], SeatOf(settlement, 2).Owes);
        Assert.Equal([Line(SettlementReason.CardsLeft, 1, 1), Line(SettlementReason.HeldBlackTwo, 1, 3), Line(SettlementReason.ChopPaid, 3, 42)], SeatOf(settlement, 3).Owes);
        Assert.Equal([140_700, -49_000, -46_000, -46_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(300, settlement.Rake);
        Assert.All(settlement.Seats, seat => Assert.True(seat.OwedInCards <= MostAChoppedSeatCanOwe));
    }

    /// <summary>
    /// Who is paid for a chain rests on <see cref="Chop.ChopsAChop"/>, so an outcome that says a chop chopped a chop must
    /// be right about it: the chop just before was made by the seat now chopped, and what it now loses chops what was
    /// chopped before. Anything else is an error of the caller, never a debt.
    /// </summary>
    [Fact]
    public void A_chop_said_to_chop_a_chop_must_have_chopped_the_bomb_just_before()
    {
        var valid = Outcome(new Chop(1, 2, Combo("2h"), 6), new Chop(0, 1, Combo("7s 7c 7d 7h"), 14) { ChopsAChop = true });
        var settlement = CardCountSettlement.Settle(valid, Stake, 0);
        Assert.Equal([Line(SettlementReason.Collected, 2, 2), Line(SettlementReason.ChopReceived, 2, 20)], SeatOf(settlement, 0).Receives);
        Assert.Empty(SeatOf(settlement, 1).Receives);

        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(Outcome(new Chop(1, 2, Combo("2h"), 6) { ChopsAChop = true }), Stake, 0));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(
            Outcome(new Chop(1, 2, Combo("2h"), 6), new Chop(0, 2, Combo("7s 7c 7d 7h"), 14) { ChopsAChop = true }), Stake, 0));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(
            Outcome(new Chop(1, 2, Combo("2c 2h"), 9), new Chop(0, 1, Combo("3s 3c 4s 4c 5s 5c"), 14) { ChopsAChop = true }), Stake, 0));

        // The transfer of a chop on the table asks the same of the list.
        Assert.Throws<ArgumentException>(() => CardCountSettlement.TransferInCards(HeavyBombsRules.Rules, [new Chop(1, 2, Combo("2h"), 6) { ChopsAChop = true }], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.TransferInCards(HeavyBombsRules.Rules, valid.Chops, 2));
        Assert.Equal(20, CardCountSettlement.TransferInCards(HeavyBombsRules.Rules, valid.Chops, 1));
        Assert.Equal(14, CardCountSettlement.TransferInCards(LightBombsRules.OtherRounds, valid.Chops, 1));

        static RoundOutcome Outcome(params Chop[] chops) =>
            new(0, instantWin: null, Combo("9h"), [new SeatHand(0, CardSet.Empty), new SeatHand(1, Cards("4s")), new SeatHand(2, Cards("5s"))], HeavyBombsRules.Rules)
            {
                Chops = [.. chops],
            };
    }

    /// <summary>
    /// The guard at the hold, at the heavy maximum: a seat whose lines owe 112 cards is built, one that owes 113 is not — the
    /// chop debts counted with the end-of-round bill. No round reaches it while the proof of
    /// <see cref="HeavyBombsMaximumLossTests"/> holds.
    /// </summary>
    [Fact]
    public void A_seat_that_owes_more_than_112_cards_cannot_be_built()
    {
        SettlementLine[] bill =
        [
            Line(SettlementReason.NeverPlayed, 1, 26), Line(SettlementReason.ThreeOfSpadesFinish, 1, 26),
            Line(SettlementReason.HeldRedTwo, 2, 12), Line(SettlementReason.HeldBlackTwo, 2, 6), Line(SettlementReason.HeldFourOfAKind, 3, 42),
        ];

        Assert.Equal(112, new SeatSettlement(1, [.. bill], [], 0, HeavyBombsRules.MaximumBillInCards).OwedInCards);
        Assert.Throws<InvalidOperationException>(() => new SeatSettlement(1, [.. bill, Line(SettlementReason.ChopPaid, 1, 1)], [], 0, HeavyBombsRules.MaximumBillInCards));
    }

    /// <summary>
    /// The hold and the round are of one variant: a server that held another variant's maximum — LightBombs' 100 cards for
    /// a round of HeavyBombs — is refused at the settlement of EVERY round, before any money moves, not only of the rare
    /// round that would owe past it.
    /// </summary>
    [Fact]
    public void A_settlement_refuses_a_hold_worked_out_from_another_variants_numbers()
    {
        var outcome = new RoundOutcome(0, instantWin: null, Combo("9h"), [new SeatHand(0, CardSet.Empty), new SeatHand(1, Cards("4s 5d"))], HeavyBombsRules.Rules) { Chops = [] };

        var held = CardCountSettlement.Settle(outcome, Stake, 200, HeavyBombsRules.Prices.MaximumLoss(Stake, 2));
        Assert.Equal(CardCountSettlement.Settle(outcome, Stake, 200).Seats.Select(seat => seat.Net), held.Seats.Select(seat => seat.Net));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(outcome, Stake, 200, LightBombsRules.Prices.MaximumLoss(Stake, 2)));
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(outcome, Stake, 200, HeavyBombsRules.Prices.MaximumLoss(Stake, 2) + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TienLenRules([], HeavyBombsRules.Prices, (ChainedChopPayee)0));
    }

    /// <summary>
    /// Chains by the hundred: deals loaded with twos and bombs, played by seats that chop whenever they can
    /// (<see cref="ChopPropertyTests"/>), at the heavy prices with the chain paid to its last chopper. Whether a chop
    /// chopped a chop, what it costs, and who is paid for each chain are worked out HERE, from the moves; then the money:
    /// conserved to the coin, each seat paying for its own cards chopped and paid the chains it ended, the transfers shown
    /// on the table adding up to the same nets, and nobody owing more than the server held.
    /// </summary>
    [Theory]
    [InlineData(2, 600)]
    [InlineData(3, 500)]
    [InlineData(4, 500)]
    public void A_chain_of_chops_is_paid_to_its_last_chopper_and_nobody_owes_more_than_the_hold(int players, int rounds)
    {
        var random = new Random(20261212 + players);
        var chainsOfTwo = 0;
        var chainsOfThreeOrMore = 0;
        var chainsBackToTheirFirstSeat = 0;
        var chainsThatEndedTheRound = 0;
        var mostOwedByAChoppedSeat = 0;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
            var state = Round.Start(ChopPropertyTests.LoadedDeal(seats, random), PricesAlone).State;
            var chains = new List<List<Chop>>();
            var shown = seats.ToDictionary(seat => seat, _ => 0L);
            var tableIsAChop = false;
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves <= Deal.HandSize * players * players, $"{context}: the round does not end");
                var seat = state.TurnSeat!.Value;
                var move = ChopPropertyTests.Choose(state, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move} refused with {result.Refusal}");
                if (result.Chop is { } chop)
                {
                    Assert.True(chop.ChopsAChop == tableIsAChop, $"{context}: {chop}");
                    Assert.True(chop.PriceInCards == SheetPrice(chop.Chopped.Cards), $"{context}: {chop.Chopped.Cards} chopped at {chop.PriceInCards}");
                    if (!chop.ChopsAChop)
                    {
                        chains.Add([]);
                    }

                    chains[^1].Add(chop);
                    var moved = CardCountSettlement.TransferInCards(PricesAlone, result.State.Chops, result.State.Chops.Length - 1);
                    Assert.True(moved == chains[^1].Sum(link => link.PriceInCards), $"{context}: {chop} moves {moved}");
                    shown[chop.ChoppedSeat] -= moved;
                    shown[chop.ChopperSeat] += moved;
                    chainsThatEndedTheRound += result.State.IsFinished && chop.ChopsAChop ? 1 : 0;
                    tableIsAChop = true;
                }
                else
                {
                    tableIsAChop = move.IsPass && tableIsAChop && result.State.OnTable is not null;
                }

                state = result.State;
            }

            var outcome = state.Outcome!;
            var stake = random.Next(1, 1_000_000);
            var rakeBasisPoints = random.Next(4) == 0 ? random.Next(CardCountSettlement.WholeInBasisPoints + 1) : HeavyBombsRules.DefaultRakeBasisPoints;
            var maximumLoss = HeavyBombsRules.Prices.MaximumLoss(stake, players);
            var settlement = CardCountSettlement.Settle(outcome, stake, rakeBasisPoints, maximumLoss);
            var withoutChops = CardCountSettlement.Settle(outcome with { Chops = [] }, stake, rakeBasisPoints);
            Assert.True(settlement.Seats.Sum(s => s.Net) + settlement.Rake == 0, context);
            Assert.True(settlement.Rake == withoutChops.Rake, context);

            foreach (var seat in settlement.Seats)
            {
                var plain = withoutChops.Seats.Single(s => s.Seat == seat.Seat);
                var own = chains.SelectMany(chain => chain).Where(link => link.ChoppedSeat == seat.Seat).Sum(link => SheetPrice(link.Chopped.Cards));
                var paid = chains.Where(chain => chain[^1].ChopperSeat == seat.Seat).Sum(chain => chain.Sum(link => SheetPrice(link.Chopped.Cards)));
                Assert.True(seat.Net == plain.Net + ((long)(paid - own) * stake), $"{context}: seat {seat.Seat} nets {seat.Net}");
                Assert.True(seat.Net - plain.Net == shown[seat.Seat] * stake, $"{context}: seat {seat.Seat}: the table showed {shown[seat.Seat]} cards");
                Assert.True(seat.OwedInCards == plain.OwedInCards + own, context);
                Assert.True((long)seat.OwedInCards * stake <= maximumLoss && seat.OwedInCards <= HeavyBombsRules.MaximumBillInCards, $"{context}: seat {seat.Seat} owes {seat.OwedInCards}");
                if (own > 0)
                {
                    Assert.True(seat.OwedInCards <= MostAChoppedSeatCanOwe, $"{context}: seat {seat.Seat}, chopped, owes {seat.OwedInCards} cards");
                    mostOwedByAChoppedSeat = Math.Max(mostOwedByAChoppedSeat, seat.OwedInCards);
                }
            }

            chainsOfTwo += chains.Count(chain => chain.Count == 2);
            chainsOfThreeOrMore += chains.Count(chain => chain.Count >= 3);
            chainsBackToTheirFirstSeat += chains.Count(chain => chain.Count >= 2 && chain[^1].ChopperSeat == chain[0].ChoppedSeat);
        }

        var met = $"{chainsOfTwo} chains of two, {chainsOfThreeOrMore} longer, {chainsBackToTheirFirstSeat} back to their first seat, "
            + $"{chainsThatEndedTheRound} ended the round; a chopped seat owed up to {mostOwedByAChoppedSeat} cards";
        // A chain that ends the round is rare at four seats - the twelve fours of a kind above end on one - and is asked of
        // two and three.
        Assert.True(chainsOfTwo > 0 && chainsOfThreeOrMore > 0 && chainsBackToTheirFirstSeat > 0, met);
        Assert.True(players == 4 || chainsThatEndedTheRound > 0, met);
    }

    private static bool Holds(string hand, InstantWinKind kind) => InstantWins.Holds(Cards(hand), kind);

    private static SettlementLine Line(SettlementReason reason, int count, int cards) => new(reason, count, cards, cards * Stake);

    private static SeatSettlement SeatOf(RoundSettlement settlement, int seat) => settlement.Seats.Single(s => s.Seat == seat);

    // Plays the moves, each of which must be accepted, and keeps what each chop moved on the table.
    private static (RoundOutcome Outcome, List<int> Moved) Play(Deal deal, TienLenRules rules, (int Seat, string Move)[] moves)
    {
        var start = Round.Start(deal, rules);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));
        var state = start.State;
        var moved = new List<int>();
        foreach (var (seat, move) in moves)
        {
            var result = state.Move(seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
            if (result.Chop is not null)
            {
                moved.Add(CardCountSettlement.TransferInCards(rules, result.State.Chops, result.State.Chops.Length - 1));
            }

            state = result.State;
        }

        return (state.Outcome ?? throw new Xunit.Sdk.XunitException("The moves end the round."), moved);
    }

    // "Heo đỏ 6, heo đen 3, Ba Đôi Thông 14, Tứ Quý 14, Bốn Đôi Thông 18", each two by its colour and the bomb the cards
    // make: "bằng giá thối" (owner decision 2026-12-12).
    private static int SheetPrice(CardSet chopped)
    {
        var twos = chopped.Where(card => card.Rank == Card.TwoRank).Sum(card => card.IsRed ? RedTwoPrice : BlackTwoPrice);
        return twos + ChopPropertyTests.Read(chopped) switch
        {
            ChopPropertyTests.Reading.SingleTwo or ChopPropertyTests.Reading.PairOfTwos => 0,
            ChopPropertyTests.Reading.ThreePairStraight => ThreePairStraightPrice,
            ChopPropertyTests.Reading.FourOfAKind => FourOfAKindPrice,
            ChopPropertyTests.Reading.FourPairStraight => FourPairStraightPrice,
            _ => throw new Xunit.Sdk.XunitException($"{chopped} cannot be chopped."),
        };
    }
}
