using System.Collections.Immutable;
using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>The owner's money rules (2026-10-26) on outcomes made by hand: each line, its amount, the rake, the balance.</summary>
public sealed class SettlementTests
{
    private const long Stake = 10_000;

    [Fact]
    public void A_round_played_out_pays_one_two_and_three_to_the_first()
    {
        var outcome = Played(winner: 0, (0, ResultPlace.First), (1, ResultPlace.Second), (2, ResultPlace.Third), (3, ResultPlace.Last));
        var settlement = Settlement.Settle(outcome, Stake, Settlement.DefaultRakeBasisPoints);

        Assert.Equal(60_000, settlement.Collected);
        Assert.Equal(1_200, settlement.Rake);
        Assert.Equal([58_800L, -10_000, -20_000, -30_000], settlement.Seats.Select(s => s.Net));
        Assert.Equal(new SettlementLine(SettlementReason.Collected, 3, 6, 60_000), Assert.Single(settlement.Seats[0].Receives));
        Assert.Equal(new SettlementLine(SettlementReason.Last, 1, 3, 30_000), Assert.Single(settlement.Seats[3].Owes));
    }

    [Fact]
    public void A_seat_that_never_laid_pays_four_wherever_it_comes()
    {
        var outcome = Played(winner: 2, (0, ResultPlace.NoMeld), (1, ResultPlace.Second), (2, ResultPlace.First), (3, ResultPlace.NoMeld));
        var settlement = Settlement.Settle(outcome, Stake, 0);
        Assert.Equal([-40_000L, -10_000, 90_000, -40_000], settlement.Seats.Select(s => s.Net));
    }

    [Fact]
    public void A_win_is_paid_five_by_every_seat_or_all_of_it_by_the_seat_that_covers()
    {
        var plain = Won(winner: 1, covering: null);
        Assert.Equal([-50_000L, 150_000, -50_000, -50_000], Settlement.Settle(plain, Stake, 0).Seats.Select(s => s.Net));

        var covered = Won(winner: 1, covering: 3);
        var settlement = Settlement.Settle(covered, Stake, Settlement.DefaultRakeBasisPoints);
        Assert.Equal([0L, 147_000, 0, -150_000], settlement.Seats.Select(s => s.Net));
        Assert.Equal(new SettlementLine(SettlementReason.CoversTable, 3, 15, 150_000), Assert.Single(settlement.Seats[3].Owes));
        Assert.Equal(new SettlementLine(SettlementReason.Collected, 1, 15, 150_000), Assert.Single(settlement.Seats[1].Receives));
    }

    [Fact]
    public void Eat_money_goes_seat_to_seat_whoever_wins_and_pays_no_rake()
    {
        ImmutableArray<Eat> eats = [new(1, 0, C("7s"), false, 1), new(1, 0, C("9c"), true, 4), new(0, 1, C("Kd"), false, 1)];
        var outcome = PlayedWithEats(winner: 0, eats, (0, ResultPlace.First), (1, ResultPlace.Second));
        var settlement = Settlement.Settle(outcome, Stake, Settlement.DefaultRakeBasisPoints);

        // Seat 0 wins 1 stake but owes 5 for its eaten cards and is owed 1: a winner below zero.
        Assert.Equal(10_000, settlement.Collected);
        Assert.Equal(200, settlement.Rake);
        Assert.Equal(new SettlementLine(SettlementReason.EatPaid, 2, 5, 50_000), settlement.Seats[0].Owes.Single());
        Assert.Equal(new SettlementLine(SettlementReason.EatReceived, 1, 1, 10_000), settlement.Seats[0].Receives[1]);
        Assert.Equal([10_000L - 200 + 10_000 - 50_000, 50_000 - 10_000 - 10_000], settlement.Seats.Select(s => s.Net));
        Assert.Equal(0, settlement.Seats.Sum(s => s.Net) + settlement.Rake);
    }

    [Fact]
    public void The_rake_is_rounded_down()
    {
        Assert.Equal(2, Settlement.RakeOf(149, 200));
        Assert.Equal(0, Settlement.RakeOf(49, 200));
        Assert.Equal(180_143_985_094_819, Settlement.RakeOf(9_007_199_254_740_991, 200));
    }

    [Fact]
    public void An_outcome_that_no_round_ends_in_is_not_paid()
    {
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(Won(winner: 1, covering: 1), Stake, 0));

        // A win by a lay or a send, under rules that have none (Sunwin's).
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(Won(1, null, RoundEnding.LaidWin), Stake, 0));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(Won(1, 2, RoundEnding.SentWin), Stake, 0));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(PlayedWithEats(0, [new(1, 0, C("7s"), true, 1)], (0, ResultPlace.First), (1, ResultPlace.Second)), Stake, 0));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(PlayedWithEats(0, [new(0, 0, C("7s"), false, 1)], (0, ResultPlace.First), (1, ResultPlace.Second)), Stake, 0));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(Played(0, (0, ResultPlace.First), (1, ResultPlace.None)), Stake, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.Settle(Won(1, null), Stake, 10_001));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.Settle(Won(1, null), 0, 0));
    }

    private static RoundOutcome Played(int winner, params (int Seat, ResultPlace Place)[] places) => PlayedWithEats(winner, [], places);

    private static RoundOutcome PlayedWithEats(int winner, ImmutableArray<Eat> eats, params (int Seat, ResultPlace Place)[] places) =>
        new(RoundEnding.Played, winner, winner, coveringSeat: null, [], C("Kh"), [.. places.Select(p => new SeatResult(p.Seat, CardSet.Empty, 0, p.Place, true))], eats, [], FlatEatsRules.Rules);

    private static RoundOutcome Won(int winner, int? covering, RoundEnding ending = RoundEnding.Win) =>
        new(
            ending, winner, winner, covering, [], lastDiscard: null,
            [.. Enumerable.Range(0, 4).Select(seat => new SeatResult(seat, CardSet.Empty, 0, seat == winner ? ResultPlace.Win : ResultPlace.None, false))], [], [], FlatEatsRules.Rules);
}
