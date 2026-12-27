using Games.RongHo.Ktek;
using Platform.GameHost.Games.RongHo.Ktek;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// The 3919 table's virtual crowd, pure (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §8): the same round draws the same frames on every
/// host; a seated guest follows one side and never bets past its money or a gate's ceiling; the crowd flies on every one of the
/// nineteen gates and flies more when the table is fuller. Nothing here touches a clock, a database or the ledger — the virtual table
/// is display only, as the owner set it (2026-10-13).
/// </summary>
public sealed class RongHoKtekVirtualTableTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1);

    /// <summary>Twelve seat names and a hundred and twenty standing, as the bot settings give 2507 (V1076).</summary>
    private static readonly IReadOnlyList<RongHoCrowdName> Guests =
        [.. Enumerable.Range(1, 12).Select(i => Name(70_000 + i)), .. Enumerable.Range(1, 120).Select(i => Name(80_000 + i))];

    private static RongHoCrowdName Name(long id) => new(id, $"guest{id}", new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero));

    private static long MoneyOf(long id) =>
        id < 80_000 ? RongHoKtekVirtualTable.SeatMoney(id) : RongHoKtekVirtualTable.StandingMoney(id);

    private static RongHoKtekVirtualRound Round(long roundId, double fullness = 1, int seats = 5, long standingPlayersMoney = 0) =>
        RongHoKtekVirtualPlan.ForRound(
            roundId, Window, Frame, Guests, fullness, seats, RongHoKtekVariant.Seats, standingPlayersMoney, RongHoKtekVariant.Limits, MoneyOf);

    [Fact]
    public void The_same_round_draws_the_same_frames_on_every_host_and_another_round_draws_others()
    {
        var once = Round(3_919_001);
        var again = Round(3_919_001);

        Assert.Equal(once.Frames.Count, RongHoKtekVirtualPlan.FramesOf(Window, Frame));
        Assert.Equal(
            once.Frames.Select(f => (f.Crowd.OrderBy(c => c.Key).ToList(), f.Guests)),
            again.Frames.Select(f => (f.Crowd.OrderBy(c => c.Key).ToList(), f.Guests)));
        Assert.NotEqual(
            once.Frames.SelectMany(f => f.Guests).Select(b => (b.PlayerId, b.GateId, b.Amount)),
            Round(3_919_002).Frames.SelectMany(f => f.Guests).Select(b => (b.PlayerId, b.GateId, b.Amount)));
    }

    [Fact]
    public void A_seat_follows_one_side_and_never_bets_past_its_money_or_a_gates_ceiling()
    {
        // Every round of a day's worth, so the rule is not read off one lucky draw.
        for (var roundId = 3_919_100L; roundId < 3_919_160L; roundId++)
        {
            var round = Round(roundId);
            var seated = round.Guests.Take(RongHoKtekVariant.Seats).Select(guest => guest.Id).ToHashSet();
            var floor = Math.Max(RongHoKtekVirtualTable.LeastMoney, MoneyOf(round.Guests[RongHoKtekVariant.Seats].Id));

            foreach (var guest in round.Frames.SelectMany(frame => frame.Guests).GroupBy(bet => bet.PlayerId))
            {
                Assert.Contains(guest.Key, seated);
                Assert.True(guest.Sum(bet => bet.Amount) <= MoneyOf(guest.Key) - floor, $"guest {guest.Key} bet past its money");

                var sides = guest.Select(bet => bet.GateId).Where(gate => gate is (int)RongHoKtekGate.Dragon or (int)RongHoKtekGate.Tiger).Distinct();
                Assert.True(sides.Count() <= 1, $"guest {guest.Key} backed both Rồng and Hổ");

                foreach (var gate in guest.GroupBy(bet => bet.GateId))
                {
                    Assert.True(RongHoKtekGates.IsValid(gate.Key), $"gate {gate.Key} is not one of the nineteen");
                    Assert.True(gate.Sum(bet => bet.Amount) <= RongHoKtekVariant.Limits.Of(gate.Key), $"gate {gate.Key} went past its ceiling");
                    Assert.All(gate, bet => Assert.True(bet.Amount >= RongHoKtekVariant.MinimumStake, $"{bet.Amount} is under the smallest chip"));
                }
            }
        }
    }

    [Fact]
    public void The_crowd_flies_on_every_gate_and_a_fuller_table_flies_more()
    {
        var full = Enumerable.Range(0, 40).Select(i => Round(3_919_200 + i)).ToList();
        var quiet = Enumerable.Range(0, 40).Select(i => Round(3_919_200 + i, fullness: 0.2)).ToList();

        var flown = full.SelectMany(round => round.Frames).SelectMany(frame => frame.Crowd.Keys).ToHashSet();
        Assert.Equal(RongHoKtekGates.All.Select(gate => (int)gate).ToHashSet(), flown);

        long Total(IEnumerable<RongHoKtekVirtualRound> rounds) =>
            rounds.SelectMany(round => round.Frames).SelectMany(frame => frame.Crowd.Values).Sum();
        Assert.True(Total(full) > Total(quiet) * 2, "an evening table should carry far more than a quiet one");
        Assert.All(full.SelectMany(round => round.Frames).SelectMany(frame => frame.Crowd.Values), money => Assert.True(money > 0));
    }

    [Fact]
    public void The_guests_sit_the_richest_first_and_their_bets_are_numbered_in_the_order_they_are_told()
    {
        var round = Round(3_919_300);

        var money = round.Guests.Select(guest => MoneyOf(guest.Id)).ToList();
        Assert.Equal(money.OrderByDescending(m => m), money);
        Assert.Equal(Guests.Count, round.Guests.Count);

        var told = round.Frames.SelectMany(frame => frame.Guests).Select(bet => bet.BetId).ToList();
        Assert.Equal(Enumerable.Range(1, told.Count).Select(i => (long)i), told);
    }

    [Fact]
    public void A_table_whose_players_hold_the_seats_shows_no_guest_bet_and_a_rich_player_keeps_the_seats_honest()
    {
        Assert.Empty(Round(3_919_400, seats: 0).Frames.SelectMany(frame => frame.Guests));

        // A standing player richer than every guest: a seat may bet nothing, never past what keeps it above that player.
        var round = Round(3_919_401, standingPlayersMoney: 10_000_000_000);
        Assert.Empty(round.Frames.SelectMany(frame => frame.Guests));
    }
}
