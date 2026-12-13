using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// The money of each way a round ends (owner, answers S1–S13), to the coin: stake 1,000, rake 2%. Outcomes are built
/// directly here (the rules' internal constructor) so each number is exactly the one asked about; RoundPropertyTests
/// settles thousands of outcomes the rules really reached.
/// </summary>
public sealed class SettlementTests
{
    private const long Stake = 1_000;
    private const int Rake = FoursOnlyRules.DefaultRakeBasisPoints;

    [Fact]
    public void Every_loser_pays_the_seat_that_went_out_its_cards_left_fifteen_when_it_never_played_and_ten_a_two_held()
    {
        var outcome = Outcome(RoundEnding.WentOut, finisher: 0, last: "Kh",
            "",
            "5s 7c 9d 2h",                     // four cards, one two: 4 + 10
            "3s 4c 6d 8h 10s Jc Qd 2s 2c Ah"); // never played, two twos: 15 + 20
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal(49_000, settled.Collected);
        Assert.Equal(980, settled.Rake);
        Assert.Equal([48_020, -14_000, -35_000], settled.Seats.Select(s => s.Net));
        Assert.Equal([ResultMark.None, ResultMark.HeldTwos, ResultMark.NeverPlayed], settled.Seats.Select(s => s.Mark));
        Assert.Equal(
            [new SettlementLine(SettlementReason.CardsLeft, 4, 4, 4_000), new SettlementLine(SettlementReason.HeldTwo, 1, 10, 10_000)],
            settled.Seats[1].Owes);
        Assert.Equal(
            [new SettlementLine(SettlementReason.NeverPlayed, 1, 15, 15_000), new SettlementLine(SettlementReason.HeldTwo, 2, 20, 20_000)],
            settled.Seats[2].Owes);
        Assert.Equal([new SettlementLine(SettlementReason.Collected, 4, 49, 49_000)], settled.Seats[0].Receives);
        Assert.Equal(980, settled.Seats[0].RakePaid);
    }

    [Fact]
    public void The_seat_that_went_out_on_a_two_pays_every_other_seat_fifteen_and_each_pays_its_own_rake()
    {
        var outcome = Outcome(RoundEnding.WentOutOnTwo, finisher: 0, last: "2h", "", "5s", "7c 9d", "Kd");
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal(45_000, settled.Collected);
        Assert.Equal(900, settled.Rake);
        Assert.Equal([-45_000, 14_700, 14_700, 14_700], settled.Seats.Select(s => s.Net));
        Assert.Equal([new SettlementLine(SettlementReason.WentOutOnTwo, 3, 45, 45_000)], settled.Seats[0].Owes);
        Assert.Equal(ResultMark.Compensates, settled.Seats[0].Mark);
        Assert.All(settled.Seats.Skip(1), seat => Assert.Equal(ResultMark.None, seat.Mark));
    }

    [Fact]
    public void The_gatekeeper_pays_fifteen_for_every_loser_and_the_other_losers_pay_nothing()
    {
        var outcome = WithGatekeeper(Outcome(RoundEnding.GatekeeperPays, finisher: 1, last: "Kh", "3s 5c", "", "7c 9d", "Kd", "4s 4c 4d"), 0);
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal(60_000, settled.Collected);
        Assert.Equal([-60_000, 58_800, 0, 0, 0], settled.Seats.Select(s => s.Net));
        Assert.Equal([new SettlementLine(SettlementReason.GatekeeperPays, 4, 60, 60_000)], settled.Seats[0].Owes);
        Assert.Equal(ResultMark.Compensates, settled.Seats[0].Mark);
    }

    [Fact]
    public void A_declarer_that_went_out_is_paid_twenty_by_every_other_seat()
    {
        var outcome = Outcome(RoundEnding.SamWon, finisher: 1, last: "9s 10c Jd Qh Kc", "3s", "", "5c 6c", declarer: 1);
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal([-20_000, 39_200, -20_000], settled.Seats.Select(s => s.Net));
        Assert.Equal(ResultMark.SamWon, settled.Seats[1].Mark);
    }

    [Fact]
    public void A_declarer_that_was_blocked_pays_the_blocker_twenty_for_every_other_seat()
    {
        var outcome = Outcome(RoundEnding.SamBlocked, finisher: 2, last: "9h", "3s 4s", "5c", "7c 8d", "Kd", declarer: 0);
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal([-60_000, 0, 58_800, 0], settled.Seats.Select(s => s.Net));
        Assert.Equal([new SettlementLine(SettlementReason.SamCaught, 3, 60, 60_000)], settled.Seats[0].Owes);
        Assert.Equal([ResultMark.SamCaught, ResultMark.None, ResultMark.SamBlocked, ResultMark.None], settled.Seats.Select(s => s.Mark));
    }

    [Fact]
    public void A_win_at_the_deal_is_paid_twenty_by_every_other_seat()
    {
        var hands = ImmutableArray.Create(
            new SeatHand(0, Cards("3d 5d 7d 9h Jd Kd 4h 6h 8h 10s")),
            new SeatHand(1, Cards("2s 2c 2d 2h 3h 5h 7c 9d Jh Kh")));
        var outcome = new RoundOutcome(RoundEnding.InstantWin, null, null, new SeatInstantWin(1, InstantWinKind.FourTwos), null, null, hands, FoursOnlyRules.Rules);
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal([-20_000, 19_600], settled.Seats.Select(s => s.Net));
        Assert.Equal(400, settled.Rake);
    }

    [Fact]
    public void Chop_money_goes_seat_to_seat_whoever_wins_and_pays_no_rake()
    {
        // Seat 1 chopped seat 0's two; seat 0 went out all the same, seat 1 holds five cards.
        var outcome = Outcome(RoundEnding.WentOut, finisher: 0, last: "Kh", "", "5s 7c 9d Jh Qs") with
        {
            Chops = [new Chop(1, 0, Combo("2s"), 10)],
        };
        var settled = Settlement.Settle(outcome, Stake, Rake);

        Assert.Equal(5_000, settled.Collected);
        Assert.Equal(100, settled.Rake);
        Assert.Equal([-5_100, 5_000], settled.Seats.Select(s => s.Net));
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000), settled.Seats[0].Owes.Single());
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 1, 10, 10_000), settled.Seats[1].Receives.Single(l => l.Reason == SettlementReason.ChopReceived));
    }

    [Fact]
    public void The_rake_is_rounded_down_on_what_each_seat_collects()
    {
        var outcome = Outcome(RoundEnding.WentOut, finisher: 0, last: "Kh", "", "5s 7c 9d Jh Qs 6h 8s");
        var settled = Settlement.Settle(outcome, stake: 7, Rake);

        // 7 cards × 7 = 49; 2% of 49 is 0.98.
        Assert.Equal(49, settled.Collected);
        Assert.Equal(0, settled.Rake);
        Assert.Equal([49, -49], settled.Seats.Select(s => s.Net));
    }

    [Fact]
    public void A_seat_owing_more_than_the_hold_cannot_be_settled()
    {
        // No round reaches it: four twos win at the deal. If a rule ever let one through, the money stops here.
        var outcome = Outcome(RoundEnding.WentOut, finisher: 0, last: "Kh", "", "3s 4c 6d 8h 10s Jc 2s 2c 2d 2h");
        var refused = Assert.Throws<InvalidOperationException>(() => Settlement.Settle(outcome, Stake, Rake));
        Assert.Contains("above the maximum loss of 45 cards", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_outcome_no_round_ends_in_is_refused_before_any_money_is_worked_out()
    {
        Assert.Throws<ArgumentException>(() => Settlement.Settle(Outcome(RoundEnding.WentOut, 0, "Kh", "3s", "5s"), Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(Outcome(RoundEnding.WentOutOnTwo, 0, "Kh", "", "5s"), Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(Outcome(RoundEnding.SamWon, 0, "Kh", "", "5s", declarer: 1), Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(
            Outcome(RoundEnding.SamWon, 0, "Kh", "", "5s", declarer: 0) with { Chops = [new Chop(1, 0, Combo("2s"), 10)] }, Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(
            Outcome(RoundEnding.WentOut, 0, "Kh", "", "5s") with { Chops = [new Chop(1, 0, Combo("2s"), 20)] }, Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(
            Outcome(RoundEnding.WentOut, 0, "Kh", "", "2s 5s") with { Chops = [new Chop(1, 0, Combo("2s"), 10)] }, Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(
            Outcome(RoundEnding.WentOut, 0, "Kh", "", "5s") with { Chops = [new Chop(1, 0, Combo("As"), 0)] }, Stake, Rake));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(
            Outcome(RoundEnding.WentOut, 0, "Kh", "", "5s") with { Chops = [new Chop(1, 0, Combo("2s"), 10) { ChopsAChop = true }] }, Stake, Rake));
        Assert.Null(FoursOnlyRules.Rules.ChopPriceInCards(Combo("As")));
        Assert.Null(FoursOnlyRules.Rules.ChopPriceInCards(Combo("3s 3c 3d 3h")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_stake_is_at_least_one(long stake) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FoursOnlyRules.Rules.MaximumLoss(stake, 2));

    [Fact]
    public void A_stake_is_small_enough_for_every_bill_to_stay_javascript_safe()
    {
        var largest = Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount / (90 * 4);
        Assert.Equal(90 * largest, FoursOnlyRules.Rules.MaximumLoss(largest, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => FoursOnlyRules.Rules.MaximumLoss(largest + 1, 5));
    }

    private static RoundOutcome Outcome(RoundEnding ending, int finisher, string last, params string[] hands) =>
        Outcome(ending, finisher, last, declarer: null, hands);

    private static RoundOutcome Outcome(RoundEnding ending, int finisher, string last, string h0, string h1, int declarer) =>
        Outcome(ending, finisher, last, declarer, [h0, h1]);

    private static RoundOutcome Outcome(RoundEnding ending, int finisher, string last, string h0, string h1, string h2, int declarer) =>
        Outcome(ending, finisher, last, declarer, [h0, h1, h2]);

    private static RoundOutcome Outcome(RoundEnding ending, int finisher, string last, string h0, string h1, string h2, string h3, int declarer) =>
        Outcome(ending, finisher, last, declarer, [h0, h1, h2, h3]);

    private static RoundOutcome Outcome(RoundEnding ending, int finisher, string last, int? declarer, string[] hands) =>
        new(ending, finisher, Combo(last), instantWin: null, declarer, gatekeeperSeat: null,
            [.. hands.Select((cards, seat) => new SeatHand(seat, cards.Length == 0 ? CardSet.Empty : Cards(cards)))], FoursOnlyRules.Rules);

    private static RoundOutcome WithGatekeeper(RoundOutcome outcome, int gatekeeper) =>
        new(outcome.Ending, outcome.FinisherSeat, outcome.FinishingPlay, outcome.InstantWin, outcome.DeclarerSeat, gatekeeper, outcome.Hands, outcome.Rules);
}
