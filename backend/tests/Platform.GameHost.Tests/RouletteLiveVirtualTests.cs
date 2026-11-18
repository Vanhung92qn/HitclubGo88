using Games.Roulette;
using Games.Roulette.Live;
using Platform.GameHost.Games.Roulette;
using Platform.GameHost.Games.Roulette.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's virtual table, pure (docs/THIET-KE-ROULETTE-C5.md §7): the same round on every host, no chip after our close, never both
/// sides of an even-money pair, chips spread as people spread them (mostly even money, then dozens and columns, a few numbers and other
/// inside bets), 9 guests in 10 betting, the page's chips only — and what the page is shown is our money plus the guests'.
/// </summary>
public sealed class RouletteLiveVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(27);

    private static readonly IReadOnlyList<RouletteLiveGuest> Guests =
        [.. Enumerable.Range(1, 200).Select(i => new RouletteLiveGuest(1_000_000 + i, $"khach{i}"))];

    [Fact]
    public void The_same_dealer_round_draws_the_same_round_on_every_host_and_another_round_another()
    {
        var one = RouletteLiveVirtualPlan.ForRound(285_215, Window, Guests);
        var again = RouletteLiveVirtualPlan.ForRound(285_215, Window, Guests);
        var next = RouletteLiveVirtualPlan.ForRound(285_216, Window, Guests);

        Assert.Equal(one.Bets, again.Bets);
        Assert.NotEqual(one.Bets, next.Bets);
        Assert.Empty(RouletteLiveVirtualPlan.ForRound(285_215, TimeSpan.Zero, Guests).Bets);
        Assert.Empty(RouletteLiveVirtualPlan.ForRound(285_215, Window, []).Bets);
    }

    [Fact]
    public void Every_chip_is_a_page_chip_on_a_page_gate_down_before_our_close_and_no_guest_holds_both_sides_of_an_even_pair()
    {
        var chips = RouletteLiveVirtualPlan.Chips.Select(chip => chip.Amount).ToHashSet();
        var pairs = new[] { ("red", "black"), ("odd", "even"), ("low", "high") }.Select(pair => (Gate(pair.Item1), Gate(pair.Item2))).ToList();
        var seen = 0;
        for (var session = 1L; session <= 50; session++)
        {
            var round = RouletteLiveVirtualPlan.ForRound(session, Window, Guests);
            foreach (var bet in round.Bets)
            {
                Assert.True(RouletteLiveGates.IsValid(bet.Gate), $"{bet.Gate}");
                Assert.Contains(bet.Amount, chips);
                Assert.InRange(bet.At, TimeSpan.Zero, Window * RouletteLiveVirtualPlan.LastShare);
                seen++;
            }

            foreach (var guest in round.Bets.GroupBy(bet => bet.PlayerId))
            {
                var gates = guest.Select(bet => bet.Gate).ToHashSet();
                Assert.All(pairs, pair => Assert.False(gates.Contains(pair.Item1) && gates.Contains(pair.Item2), $"guest {guest.Key} on both sides"));
            }
        }

        Assert.True(seen > 10_000, $"{seen} chips seen");
    }

    [Fact]
    public void The_chips_spread_as_people_spread_them_and_nine_guests_in_ten_bet()
    {
        var bets = Enumerable.Range(1, 40).SelectMany(session => RouletteLiveVirtualPlan.ForRound(session, Window, Guests).Bets).ToList();
        double Share(Func<GateGroup, bool> family) => (double)bets.Count(bet => family(RouletteLiveGates.InfoOf(bet.Gate).Group)) / bets.Count;

        Assert.InRange(Share(group => group is GateGroup.RedBlack or GateGroup.OddEven or GateGroup.LowHigh), 0.42, 0.48);
        Assert.InRange(Share(group => group is GateGroup.Dozen or GateGroup.Column), 0.22, 0.28);
        Assert.InRange(Share(group => group == GateGroup.Straight), 0.15, 0.21);
        Assert.InRange(Share(group => group is GateGroup.Split or GateGroup.Street or GateGroup.Corner or GateGroup.Line), 0.09, 0.15);

        var betting = Enumerable.Range(1, 40).Average(session => RouletteLiveVirtualPlan.ForRound(session, Window, Guests).Bets.Select(bet => bet.PlayerId).Distinct().Count());
        Assert.InRange(betting / Guests.Count, 0.86, 0.94);
        Assert.InRange(
            Enumerable.Range(1, 40).Average(session => RouletteLiveVirtualPlan.ForRound(session, Window, Guests, betChance: 0.5).Bets.Select(bet => bet.PlayerId).Distinct().Count()) / Guests.Count,
            0.45, 0.55);
    }

    [Fact]
    public void A_round_shows_the_guests_money_and_number_as_they_put_it_down()
    {
        var round = RouletteLiveVirtualPlan.ForRound(7, Window, Guests);

        var (none, nobody) = round.ShownAt(TimeSpan.FromTicks(-1));
        Assert.Equal((0, 0), (none.Count, nobody));

        var (all, everyone) = round.ShownAt(Window);
        Assert.Equal(round.Bets.Sum(bet => bet.Amount), all.Values.Sum());
        Assert.Equal(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), everyone);

        var half = round.ShownAt(Window / 2);
        Assert.InRange(half.Totals.Values.Sum(), 1, all.Values.Sum() - 1);
    }

    [Fact]
    public void The_page_is_shown_our_money_plus_the_guests()
    {
        var scene = RouletteLiveScene.None with { TableBets = new Dictionary<short, long> { [Gate("red")] = 10_000 }, Players = 1 };

        var shown = RouletteLiveFrames.WithGuests(scene, new Dictionary<short, long> { [Gate("red")] = 50_000, [Gate("straight:7")] = 20_000 }, players: 12);

        Assert.Equal((60_000L, 20_000L, 13), (shown.TableBets[Gate("red")], shown.TableBets[Gate("straight:7")], shown.Players));
        Assert.Same(scene, RouletteLiveFrames.WithGuests(scene, new Dictionary<short, long>(), 0));
    }

    [Fact]
    public void The_families_are_the_ones_the_family_names()
    {
        Assert.Equal(
            [RouletteGateFamily.EvenMoney, RouletteGateFamily.TwoToOne, RouletteGateFamily.Straight, RouletteGateFamily.Inside],
            RouletteLiveVirtualPlan.FamilyWeights.Select(entry => entry.Family));
        Assert.Equal(100, RouletteLiveVirtualPlan.FamilyWeights.Sum(entry => entry.Weight));
    }

    private static short Gate(string name) =>
        RouletteLiveGates.TryGateOf(name, out var gate) ? gate : throw new InvalidOperationException($"No gate {name}.");
}
