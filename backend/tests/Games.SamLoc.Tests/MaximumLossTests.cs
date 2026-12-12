using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

/// <summary>
/// The hold — what the server takes from each seat at the deal — must cover everything a seat can owe. Three proofs:
/// the worst of every way to owe, settled for two to five seats, stays within <see cref="SamLocPrices.MaximumBillInCards"/>
/// and reaches it; the bounds of two and five seats are reached by rounds the rules really play; and RoundPropertyTests
/// settles ten thousand random rounds without one seat above it. The guard itself (SeatSettlement) stops anything above.
/// </summary>
public sealed class MaximumLossTests
{
    [Theory]
    [InlineData(2, 45)]
    [InlineData(3, 60)]
    [InlineData(4, 75)]
    [InlineData(5, 90)]
    public void The_hold_in_cards_for_each_number_of_seats(int players, int cards)
    {
        Assert.Equal(cards, FoursOnlyRules.Rules.Prices.MaximumBillInCards(players));
        Assert.Equal(cards * 2_000L, FoursOnlyRules.Rules.MaximumLoss(2_000, players));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void The_worst_of_every_way_to_owe_is_within_the_hold_and_the_largest_is_the_hold(int players)
    {
        var owed = new Dictionary<string, int>
        {
            // A loser that never played, holding three twos (four would have won at the deal).
            ["never played"] = Owed(WentOut(players, loser: "3s 4c 6d 8h 10s Jc Qd 2s 2c 2d"), seat: 1),
            // A loser that played, three twos held and nine cards; or its twos chopped instead of held.
            ["played, twos held"] = Owed(WentOut(players, loser: "3s 4c 6d 8h 10s Jc 2s 2c 2d"), seat: 1),
            ["played, twos chopped"] = Owed(WentOut(players, loser: "3s 4c 6d 8h 10s Jc Qd", chopped: ["2s", "2c", "2d"]), seat: 1),
            // The gatekeeper whose three twos were chopped before.
            ["gatekeeper"] = Owed(Gatekeeper(players, chopped: ["2s", "2c", "2d"]), seat: 0),
            // The seat that went out on a two, its two other twos chopped before.
            ["went out on a two"] = Owed(WentOutOnTwo(players, chopped: ["2s", "2c"]), seat: 0),
            // A declarer that was blocked.
            ["declarer caught"] = Owed(SamBlocked(players), seat: 0),
            // A winner whose three twos were chopped on the way.
            ["winner chopped"] = Owed(WentOut(players, loser: "3s", winnerChopped: ["2s", "2c", "2d"]), seat: 0),
        };

        var bound = FoursOnlyRules.Rules.Prices.MaximumBillInCards(players);
        Assert.All(owed, pair => Assert.True(pair.Value <= bound, $"{players} seats, {pair.Key}: {pair.Value} cards above the hold of {bound}"));
        Assert.Equal(bound, owed.Values.Max());
        Assert.Equal(45, owed["never played"]);
        Assert.Equal((15 * (players - 1)) + 30, owed["gatekeeper"]);
        Assert.Equal((15 * (players - 1)) + 20, owed["went out on a two"]);
        Assert.Equal(20 * (players - 1), owed["declarer caught"]);
    }

    [Fact]
    public void Two_seats_a_round_the_rules_play_costs_the_seat_that_never_played_the_whole_hold()
    {
        var state = Playing(DealOf(0, "3s 4c 5d 6h 7s 9s 10c Jd Qh Kc", "2s 2c 2d 3h 5c 7c 9d Jh Kh Ah"));
        state = state.After((0, "3s 4c 5d 6h 7s"), (1, Pass), (0, "9s 10c Jd Qh Kc"));

        var settled = Settlement.Settle(state.Outcome!, 1_000, FoursOnlyRules.DefaultRakeBasisPoints);
        Assert.Equal(45, settled.Seats[1].OwedInCards);
        Assert.Equal(-FoursOnlyRules.Rules.MaximumLoss(1_000, 2), settled.Seats[1].Net);
    }

    [Fact]
    public void Five_seats_a_round_the_rules_play_costs_the_gatekeeper_the_whole_hold()
    {
        // G (seat 0) leads its three twos one after the other and each is chopped by another seat's four of a kind; it
        // wins the lead back with its ace and its king. Then X (seat 1) sheds nine cards, leads its ninth card alone, and
        // G passes on it holding a queen: X goes out on its last card.
        var deal = DealOf(
            0,
            "2s 2c 2d As Ks Qs 7h 8h 6d 6h",
            "6s 7d 8d 9d 10d Jd Qd Kh 9h 10h",
            "3s 3c 3d 3h 7c Ac Ad Kc Qc Jc",
            "4s 4c 4d 4h 8c Ah Kd Qh Jh 10c",
            "5s 5c 5d 5h 6c Js 10s 9s 9c 8s");
        var state = Playing(deal).After(
            (0, "2s"), (1, Pass), (2, "3s 3c 3d 3h"), (3, Pass), (4, Pass), (0, Pass),
            (2, "7c"), (3, Pass), (4, Pass), (0, "As"), (1, Pass), (2, Pass),
            (0, "2c"), (1, Pass), (2, Pass), (3, "4s 4c 4d 4h"), (4, Pass), (0, Pass),
            (3, "8c"), (4, Pass), (0, "Ks"), (1, Pass), (2, Pass), (3, Pass),
            (0, "2d"), (1, Pass), (2, Pass), (3, Pass), (4, "5s 5c 5d 5h"), (0, Pass),
            (4, "6c"), (0, Pass), (1, "Kh"), (2, Pass), (3, Pass), (4, Pass),
            (1, "6s 7d 8d 9d 10d Jd Qd"), (2, Pass), (3, Pass), (4, Pass), (0, Pass),
            (1, "9h"), (2, Pass), (3, Pass), (4, Pass), (0, Pass),
            (1, "10h"));

        var outcome = state.Outcome!;
        Assert.Equal(RoundEnding.GatekeeperPays, outcome.Ending);
        Assert.Equal(3, outcome.Chops.Length);
        var settled = Settlement.Settle(outcome, 1_000, FoursOnlyRules.DefaultRakeBasisPoints);
        Assert.Equal(90, settled.Seats[0].OwedInCards);
        Assert.Equal(-FoursOnlyRules.Rules.MaximumLoss(1_000, 5), settled.Seats[0].Net);
    }

    private static int Owed(RoundOutcome outcome, int seat) =>
        Settlement.Settle(outcome, 1, FoursOnlyRules.DefaultRakeBasisPoints).Seats.Single(s => s.Seat == seat).OwedInCards;

    // Seat 0 went out on the king of hearts; seat 1 is the loser asked about; any other seat holds one card.
    private static RoundOutcome WentOut(int players, string loser, string[]? chopped = null, string[]? winnerChopped = null)
    {
        ImmutableArray<Chop> chops =
        [
            .. (chopped ?? []).Select(two => new Chop(0, 1, Combo(two), 10)),
            .. (winnerChopped ?? []).Select(two => new Chop(1, 0, Combo(two), 10)),
        ];
        return new RoundOutcome(RoundEnding.WentOut, 0, Combo("Kh"), null, null, null, Hands(players, "", loser), FoursOnlyRules.Rules) { Chops = chops };
    }

    // Seat 1 went out right after seat 0, the gatekeeper, let it; seat 0's twos were chopped by seat 2 (or seat 1).
    private static RoundOutcome Gatekeeper(int players, string[] chopped)
    {
        var chopper = players > 2 ? 2 : 1;
        ImmutableArray<Chop> chops = [.. chopped.Select(two => new Chop(chopper, 0, Combo(two), 10))];
        return new RoundOutcome(RoundEnding.GatekeeperPays, 1, Combo("Kh"), null, null, 0, Hands(players, "3s", ""), FoursOnlyRules.Rules) { Chops = chops };
    }

    // Seat 0 went out on the two of hearts, its other twos chopped by seat 1.
    private static RoundOutcome WentOutOnTwo(int players, string[] chopped)
    {
        ImmutableArray<Chop> chops = [.. chopped.Select(two => new Chop(1, 0, Combo(two), 10))];
        return new RoundOutcome(RoundEnding.WentOutOnTwo, 0, Combo("2h"), null, null, null, Hands(players, "", "3s"), FoursOnlyRules.Rules) { Chops = chops };
    }

    // Seat 0 declared and seat 1 blocked it.
    private static RoundOutcome SamBlocked(int players) =>
        new(RoundEnding.SamBlocked, 1, Combo("Kh"), null, 0, null, Hands(players, "3s 4s", "5s"), FoursOnlyRules.Rules);

    // Seats 0 and 1 as given; every other seat one card of its own.
    private static ImmutableArray<SeatHand> Hands(int players, string seat0, string seat1)
    {
        string[] others = ["9h", "9s", "9c"];
        return
        [
            new SeatHand(0, seat0.Length == 0 ? CardSet.Empty : Cards(seat0)),
            new SeatHand(1, seat1.Length == 0 ? CardSet.Empty : Cards(seat1)),
            .. Enumerable.Range(2, players - 2).Select(seat => new SeatHand(seat, Cards(others[seat - 2]))),
        ];
    }
}
