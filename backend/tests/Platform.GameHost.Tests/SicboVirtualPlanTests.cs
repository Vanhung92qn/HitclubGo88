using Games.Sicbo;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual table's round as drawn (<see cref="SicboVirtualPlan"/>), against the live table it is drawn to
/// (<see cref="SicboLiveShape"/>: 18 rounds at the evening peak, docs/lich-su/THIET-KE-SICBO-DAM-DONG.md Appendix A): a live
/// betting window of 32 s told every 500 ms, a roster of 200 bots, many rounds — each check on what a player is shown.
/// The chip arithmetic it shapes amounts with: <see cref="SicboChips"/>.
/// </summary>
public sealed class SicboVirtualPlanTests
{
    private const int Rounds = 200;

    private static readonly TimeSpan Window = SicboLiveShape.Window;

    private static readonly IReadOnlyList<SicboBot> Roster = [.. Enumerable.Range(1, 200).Select(id => new SicboBot(10_000 + id, $"bot{id}"))];

    /// <summary>
    /// The peak's rounds, the seven seats the guests', each guest a billion apart from the next: the seats bet as the live ones
    /// did, never held back by the richest guest left standing.
    /// </summary>
    private static readonly Lazy<IReadOnlyList<SicboVirtualRound>> Peak = new(() => Draw(1.0));

    [Fact]
    public void A_round_is_drawn_from_its_id_the_same_on_every_host()
    {
        var once = SicboVirtualPlan.ForRound(4_242, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(4_242, Roster, 0.9), 0.9, SicboWire.SeatCount, 0, SicboVirtualTable.InitialMoney);
        var again = SicboVirtualPlan.ForRound(4_242, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(4_242, Roster, 0.9), 0.9, SicboWire.SeatCount, 0, SicboVirtualTable.InitialMoney);
        var next = SicboVirtualPlan.ForRound(4_243, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(4_243, Roster, 0.9), 0.9, SicboWire.SeatCount, 0, SicboVirtualTable.InitialMoney);

        Assert.Equal(Text(once), Text(again));
        Assert.NotEqual(Text(once), Text(next));
        Assert.Equal(once.Guests, again.Guests);
        Assert.NotEmpty(once.Frames.SelectMany(frame => frame.Guests));
        Assert.Equal(SicboVirtualPlan.FramesOf(Window, SicboNarrator.BettingFrame), once.Frames.Count);
        Assert.Equal(63, once.Frames.Count);
    }

    [Fact]
    public void At_the_peak_every_gate_gets_chips_at_two_thirds_of_the_live_rate_and_every_amount_is_a_sum_of_chips()
    {
        foreach (var round in Peak.Value)
        {
            // 52 of 52 gates, as in 18 of 18 live rounds; every amount a multiple of the smallest chip — the client has no all-in.
            Assert.Equal(52, round.Frames.SelectMany(frame => frame.Crowd.Keys).Distinct().Count());
            Assert.All(round.Frames.SelectMany(frame => frame.Crowd.Values.Concat(frame.Guests.Select(bet => bet.Amount))), amount =>
                Assert.True(amount >= 1_000 && amount % 1_000 == 0, $"{amount}"));
        }

        // Live: 32,886 flights over 18 rounds of 32 s — about 23 gates every 400 ms; the owner found it busy (2026-10-13: "hạ nhẹ
        // số lượng hiệu ứng chip bay vào"): two thirds of it, about 15, with the same money (below).
        var aSecond = Peak.Value.Average(round => round.Frames.Sum(frame => frame.Crowd.Count)) / Window.TotalSeconds;
        Assert.InRange(aSecond, 0.9 * 2 / 3 * 32_886 / 18 / 32, 1.05 * 2 / 3 * 32_886 / 18 / 32);
    }

    [Fact]
    public void The_crowds_money_is_the_live_tables_by_family_and_by_round()
    {
        var byFamily = new Dictionary<GateFamily, double>();
        foreach (var round in Peak.Value)
        {
            var total = (double)round.Frames.Sum(frame => frame.Crowd.Values.Sum());
            foreach (var (gate, amount) in round.Frames.SelectMany(frame => frame.Crowd))
            {
                var family = SicboLiveShape.FamilyOf(Gates.Of(gate).Kind);
                byFamily[family] = byFamily.GetValueOrDefault(family) + (100 * amount / total / Rounds);
            }
        }

        // The live shares by family (§1.2): Tài/Xỉu 64.2 · Tổng 23.8 · Bộ ba 3.1 · Chẵn/Lẻ 2.6 · Bão 2.2 · Cặp 1.9 · Đôi 1.4 · 1 mặt 0.8.
        var live = new Dictionary<GateFamily, double>
        {
            [GateFamily.TaiXiu] = 64.2, [GateFamily.Total] = 23.8, [GateFamily.SpecificTriple] = 3.1, [GateFamily.EvenOdd] = 2.6,
            [GateFamily.AnyTriple] = 2.2, [GateFamily.TwoDiceCombination] = 1.9, [GateFamily.SpecificDouble] = 1.4, [GateFamily.SingleFace] = 0.8,
        };
        foreach (var (family, share) in live)
        {
            Assert.True(Math.Abs(byFamily[family] - share) <= Math.Max(1.0, share / 4), $"{family}: {byFamily[family]:F1} % of the money, live {share} %");
        }

        // A round's money: live 145–207 million, median 176.
        var totals = Peak.Value.Select(round => round.Frames.Sum(frame => frame.Crowd.Values.Sum())).Order().ToList();
        Assert.InRange(totals[Rounds / 2], 150_000_000, 205_000_000);
        Assert.InRange(totals[Rounds / 10], 120_000_000, totals[Rounds / 2]);
        Assert.InRange(totals[Rounds * 9 / 10], totals[Rounds / 2], 240_000_000);
    }

    [Fact]
    public void The_money_ramps_up_to_the_close_as_on_the_live_table()
    {
        // Live: 10 % of the time 8 % of the money, 50 % 40 %, 80 % 71 %, 90 % 83 %.
        foreach (var (time, money) in new[] { (0.1, 8.0), (0.5, 40.0), (0.8, 71.0), (0.9, 83.0) })
        {
            var share = Peak.Value.Average(round =>
            {
                var frames = round.Frames.Select(frame => (double)frame.Crowd.Values.Sum()).ToList();
                return 100 * frames.Take((int)Math.Round(time * frames.Count)).Sum() / frames.Sum();
            });
            Assert.True(Math.Abs(share - money) <= 5, $"{time:P0} of the time: {share:F1} % of the money, live {money} %");
        }
    }

    [Fact]
    public void A_crowd_flight_shows_as_many_chips_as_the_live_flights_of_its_family()
    {
        foreach (var family in Enum.GetValues<GateFamily>())
        {
            // What the client draws: the greedy split, six chips at the most (BTChipManager.ts:130-150).
            var drawn = Peak.Value.SelectMany(round => round.Frames.SelectMany(frame => frame.Crowd))
                .Where(flight => SicboLiveShape.FamilyOf(Gates.Of(flight.Key).Kind) == family)
                .Select(flight => Math.Min(SicboChips.MostDrawn, SicboChips.Count(flight.Value)))
                .ToList();
            var live = SicboLiveShape.Chips(family);
            for (var chips = 1; chips <= SicboChips.MostDrawn; chips++)
            {
                var share = 100.0 * drawn.Count(count => count == chips) / drawn.Count;
                Assert.True(Math.Abs(share - live[chips - 1]) <= 4, $"{family}, {chips} chips: {share:F1} %, live {live[chips - 1]} %");
            }

            // And a small chip in as many of its flights as live (their thousands not 0).
            var odd = Peak.Value.SelectMany(round => round.Frames.SelectMany(frame => frame.Crowd))
                .Where(flight => SicboLiveShape.FamilyOf(Gates.Of(flight.Key).Kind) == family)
                .Average(flight => SicboChips.Thousands(flight.Value) != 0 ? 100.0 : 0);
            Assert.True(Math.Abs(odd - SicboLiveShape.SmallChipShare(family)) <= 4, $"{family}: {odd:F1} % odd flights, live {SicboLiveShape.SmallChipShare(family)} %");
        }
    }

    [Fact]
    public void Nine_gate_totals_in_ten_end_odd_as_on_the_live_table()
    {
        // Live: 92 % of the gates' totals at the lock have thousands that are not 0 — never "256.232.000"-round money.
        var totals = Peak.Value.SelectMany(round => Gates.All.Select(gate => round.Frames.Sum(frame => frame.Crowd.GetValueOrDefault(gate.Id)))).ToList();

        Assert.Equal(Rounds * 52, totals.Count);
        Assert.InRange(totals.Average(total => SicboChips.Thousands(total) != 0 ? 1.0 : 0), 0.85, 0.97);
    }

    [Fact]
    public void A_quieter_hour_draws_fewer_guests_and_a_smaller_crowd_on_every_gate_still()
    {
        var night = Draw(0.28);

        Assert.InRange(Peak.Value.Average(round => round.Guests.Count), 90, 110);
        Assert.InRange(night.Average(round => round.Guests.Count), 34, 46);
        Assert.All(night, round => Assert.Equal(52, round.Frames.SelectMany(frame => frame.Crowd.Keys).Distinct().Count()));
        var money = night.Average(round => round.Frames.Sum(frame => frame.Crowd.Values.Sum())) / Peak.Value.Average(round => round.Frames.Sum(frame => frame.Crowd.Values.Sum()));
        var flights = night.Average(round => round.Frames.Sum(frame => frame.Crowd.Count)) / Peak.Value.Average(round => round.Frames.Sum(frame => frame.Crowd.Count));
        Assert.InRange(money, 0.22, 0.34);
        Assert.InRange(flights, 0.22, 0.34);

        // A roster smaller than the table: every bot is there.
        Assert.Equal(12, SicboVirtualPlan.Guests(77, [.. Roster.Take(12)], 1.0).Count);
        Assert.Empty(SicboVirtualPlan.Guests(77, [], 1.0));
    }

    [Fact]
    public void Guests_come_and_go_by_sessions_and_the_richest_sit_so_a_seat_or_two_change_a_round()
    {
        // The evening peak (~100 guests of the 200) and the small hours (~40).
        foreach (var (fullness, keptLeast, keptMost, changedLeast, changedMost) in new[] { (1.0, 0.87, 0.93, 0.9, 1.5), (0.28, 0.80, 0.88, 1.3, 2.0) })
        {
            var kept = 0;
            var guests = 0;
            var changed = 0;
            var now = Plan(1_000, fullness);
            for (long round = 1_001; round <= 1_200; round++)
            {
                var next = Plan(round, fullness);

                // The richest sit first (ties: the lower id): nobody left standing holds more than a seated guest.
                Assert.Equal(next.Guests.OrderByDescending(guest => SicboVirtualTable.InitialMoney(guest.PlayerId)).ThenBy(guest => guest.PlayerId), next.Guests);
                kept += next.Guests.Count(guest => now.Guests.Contains(guest));
                guests += next.Guests.Count;
                changed += next.Guests.Take(SicboWire.SeatCount).Count(guest => !now.Guests.Take(SicboWire.SeatCount).Contains(guest));
                now = next;
            }

            // A guest stays five rounds at a time, and half of them (the peak) or four in five (the small hours) leave then: the
            // table changes one guest in ten or six a round, and one seat of the seven at the peak, one or two in the small
            // hours — at 20 rounds and in the order the guests came, 0.3 a round: 96 % of the seats as they were.
            Assert.InRange((double)kept / guests, keptLeast, keptMost);
            Assert.InRange(changed / 200.0, changedLeast, changedMost);
        }

        SicboVirtualRound Plan(long round, double fullness) =>
            SicboVirtualPlan.ForRound(round, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(round, Roster, fullness), fullness, SicboWire.SeatCount, 0, SicboVirtualTable.InitialMoney);
    }

    [Fact]
    public void The_seated_guests_bet_as_the_live_seats_within_their_money_and_the_gates_limits()
    {
        var entries = new List<int>();
        var gatesAnEntry = new List<int>();
        var amounts = new List<long>();
        var families = new Dictionary<GateFamily, int>();
        foreach (var round in Peak.Value)
        {
            var seated = round.Guests.Take(SicboWire.SeatCount).Select(guest => guest.PlayerId).ToHashSet();
            var bets = round.Frames.SelectMany((frame, k) => frame.Guests.Select(bet => (Frame: k, Bet: bet))).ToList();
            Assert.All(bets, bet => Assert.Contains(bet.Bet.PlayerId, seated));
            foreach (var guest in bets.GroupBy(bet => bet.Bet.PlayerId))
            {
                entries.Add(guest.Select(bet => bet.Frame).Distinct().Count());
                gatesAnEntry.AddRange(guest.GroupBy(bet => bet.Frame).Select(entry => entry.Count()));
                Assert.All(guest.GroupBy(bet => bet.Bet.GateId), gate => Assert.True(gate.Sum(bet => bet.Bet.Amount) <= GateLimits.Measured.Of(gate.Key)));
            }

            foreach (var (_, bet) in bets)
            {
                amounts.Add(bet.Amount);
                var family = SicboLiveShape.FamilyOf(Gates.Of(bet.GateId).Kind);
                families[family] = families.GetValueOrDefault(family) + 1;
            }
        }

        // Live: most seats bet each round (4–7 of 7), about five entries each (p25 3, p75 10), one gate in 76 % of them.
        Assert.InRange(entries.Count / (double)Rounds, 5.5, 7);
        entries.Sort();
        Assert.Equal(5, entries[entries.Count / 2]);
        Assert.InRange(gatesAnEntry.Count(count => count == 1) / (double)gatesAnEntry.Count, 0.70, 0.82);
        // Tổng 36 · Bộ ba 25 · Tài/Xỉu 18 % of their gates, Chẵn/Lẻ never; about 50K a gate, p90 300K, a round chip in 99 of 100.
        var gates = (double)families.Values.Sum();
        Assert.InRange(families[GateFamily.Total] / gates, 0.30, 0.42);
        Assert.InRange(families[GateFamily.SpecificTriple] / gates, 0.20, 0.30);
        Assert.InRange(families[GateFamily.TaiXiu] / gates, 0.13, 0.23);
        Assert.False(families.ContainsKey(GateFamily.EvenOdd));
        amounts.Sort();
        Assert.InRange(amounts[amounts.Count / 2], 30_000, 60_000);
        Assert.InRange(amounts[amounts.Count * 9 / 10], 100_000, 500_000);
        Assert.InRange(amounts.Average(amount => SicboChips.Thousands(amount) != 0 ? 1.0 : 0), 0, 0.03);
    }

    [Fact]
    public void Only_a_seated_guest_bets_never_below_the_richest_guest_left_standing_nor_the_least_a_guest_holds()
    {
        // The seats the players leave to the guests: the richest that many bet, each never past the money of the richest guest
        // left standing, who bets nothing — through the betting no one in the players list outshines a seat.
        var bettors = new Dictionary<int, int>();
        foreach (var seats in new[] { SicboWire.SeatCount, 5, 1, 0 })
        {
            for (long round = 1; round <= 50; round++)
            {
                var plan = SicboVirtualPlan.ForRound(round, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(round, Roster, 1.0), 1.0, seats, 0, SicboVirtualTable.InitialMoney);
                var sitting = plan.Guests.Take(seats).Select(guest => guest.PlayerId).ToHashSet();
                var floor = Math.Max(SicboVirtualTable.LeastMoney, SicboVirtualTable.InitialMoney(plan.Guests[seats].PlayerId));
                foreach (var guest in plan.Frames.SelectMany(frame => frame.Guests).GroupBy(bet => bet.PlayerId))
                {
                    Assert.Contains(guest.Key, sitting);
                    Assert.True(
                        SicboVirtualTable.InitialMoney(guest.Key) - guest.Sum(bet => bet.Amount) >= floor,
                        $"guest {guest.Key} with {SicboVirtualTable.InitialMoney(guest.Key)} bet {guest.Sum(bet => bet.Amount)}, the richest standing holds {floor}");
                    bettors[seats] = bettors.GetValueOrDefault(seats) + 1;
                }
            }
        }

        // Most seated guests bet, held back now and then: the poorest seat is often near the richest guest standing.
        Assert.InRange(bettors[SicboWire.SeatCount] / 50.0, 5, 7);
        Assert.InRange(bettors[5] / 50.0, 3.5, 5);
        Assert.False(bettors.ContainsKey(0));

        // Five guests, seven seats — nobody left standing: a hundred thousand above the least a guest holds, each bets that much
        // at the most; at it, nothing.
        IReadOnlyList<SicboBot> five = [.. Roster.Take(5)];
        for (long round = 1; round <= 100; round++)
        {
            var plan = SicboVirtualPlan.ForRound(round, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(round, five, 1.0), 1.0, SicboWire.SeatCount, 0, _ => SicboVirtualTable.LeastMoney + 100_000);
            Assert.All(
                plan.Frames.SelectMany(frame => frame.Guests).GroupBy(bet => bet.PlayerId),
                guest => Assert.True(guest.Sum(bet => bet.Amount) <= 100_000, $"guest {guest.Key} bet {guest.Sum(bet => bet.Amount)}"));
        }

        Assert.Empty(SicboVirtualPlan.ForRound(5, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(5, five, 1.0), 1.0, SicboWire.SeatCount, 0, _ => SicboVirtualTable.LeastMoney).Frames.SelectMany(frame => frame.Guests));
    }

    [Fact]
    public void The_guests_bets_are_numbered_in_the_order_they_are_told()
    {
        var plan = Peak.Value[0];
        var ids = plan.Frames.SelectMany(frame => frame.Guests).Select(bet => bet.BetId).ToList();

        Assert.NotEmpty(ids);
        Assert.Equal(Enumerable.Range(1, ids.Count).Select(id => (long)id), ids);
    }

    [Theory]
    [InlineData(847_000, 11)]
    [InlineData(2_347_000, 12)]
    [InlineData(100_000, 1)]
    [InlineData(120_000_000, 4)]
    [InlineData(0, 0)]
    public void An_amount_shows_its_greedy_split(long amount, int chips) => Assert.Equal(chips, SicboChips.Count(amount));

    [Theory]
    [InlineData(847_000, 1, 1_000, 500_000)]
    [InlineData(847_000, 2, 1_000, 600_000)]
    [InlineData(847_000, 6, 1_000, 847_000)]
    [InlineData(847_500, 6, 10_000, 840_000)]
    [InlineData(5_000, 3, 1_000, 7_000)]
    [InlineData(9_000, 6, 1_000, 19_000)]
    [InlineData(5_000, 1, 10_000, 10_000)]
    [InlineData(0, 2, 1_000, 2_000)]
    public void An_amount_is_shaped_to_its_chips_the_largest_kept_the_smallest_added(long wanted, int chips, long smallest, long shaped)
    {
        Assert.Equal(shaped, SicboChips.Shape(wanted, chips, smallest));
    }

    [Fact]
    public void A_shaped_amount_has_its_chips_and_a_small_chip_swapped_in_keeps_their_count()
    {
        var random = new Random(11);
        for (var i = 0; i < 20_000; i++)
        {
            var wanted = (long)(1_000 * Math.Exp(random.NextDouble() * 12));
            var chips = 1 + random.Next(SicboChips.MostDrawn);
            var smallest = random.Next(2) == 0 ? 1_000 : 10_000;
            var shaped = SicboChips.Shape(wanted, chips, smallest);

            Assert.True(shaped >= smallest && shaped % smallest == 0, $"{wanted} → {shaped}");
            Assert.True(chips == SicboChips.MostDrawn ? SicboChips.Count(shaped) >= chips : SicboChips.Count(shaped) == chips, $"{wanted}, {chips} chips → {shaped}");
            var odd = SicboChips.WithSmallChip(shaped, random.Next(2) == 0 ? 1_000 : 5_000);
            Assert.Equal(SicboChips.Count(shaped), SicboChips.Count(odd));
            Assert.NotEqual(0, SicboChips.Thousands(odd));
        }

        Assert.Equal(505_000, SicboChips.WithSmallChip(600_000, 5_000));
        Assert.Equal(121_000, SicboChips.WithSmallChip(121_000, 1_000));
    }

    /// <summary>A guest's money a billion apart from the next's: the richest sit, never held back by the richest standing.</summary>
    private static long Money(long guestId) => (guestId - 10_000) * 1_000_000_000L;

    private static List<SicboVirtualRound> Draw(double fullness) =>
        [.. Enumerable.Range(0, Rounds).Select(i => SicboVirtualPlan.ForRound(9_000 + i, Window, SicboNarrator.BettingFrame, SicboVirtualPlan.Guests(9_000 + i, Roster, fullness), fullness, SicboWire.SeatCount, 0, Money))];

    private static string Text(SicboVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame =>
            string.Join(',', frame.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
            + ";" + string.Join(',', frame.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"))));
}
