using Games.Baccarat.LongBao;
using Platform.Core.Time;
using Platform.GameHost.Games.Baccarat.LongBao;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo's virtual table and its ranking's racers, pure (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1, §7.4): a Dealer round's guests
/// always draw the same chips, every chip is one of the page's and down before 90 % of our window, a guest takes one side and never both and its
/// Long Bảo only on that side, the table shows the chips as the betting goes, nothing while off; nine in ten guests of a round bet; the day's
/// leader ends in the owner's band.
/// </summary>
public sealed class BaccaratLongBaoVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(27);
    private static readonly IReadOnlyList<BaccaratLongBaoGuest> Guests = [.. Enumerable.Range(1, 70).Select(i => new BaccaratLongBaoGuest(10_000 + i, $"khach{i}"))];
    private static readonly short Player = BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.Player);
    private static readonly short Banker = BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.Banker);
    private static readonly short PlayerDragon = BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.PlayerDragon);
    private static readonly short BankerDragon = BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.BankerDragon);

    [Fact]
    public void Nine_in_ten_guests_of_a_round_put_chips_down()
    {
        var betting = 0;
        const int Rounds = 1_000;
        for (var session = 1L; session <= Rounds; session++)
        {
            betting += BaccaratLongBaoVirtualPlan.ForRound(session, Window, Guests).Bets.Select(bet => bet.PlayerId).Distinct().Count();
        }

        Assert.InRange(betting / (double)(Rounds * Guests.Count), 0.88, 0.92);
    }

    [Fact]
    public void A_dealer_round_draws_the_same_chips_on_every_host_and_another_round_others()
    {
        var once = BaccaratLongBaoVirtualPlan.ForRound(242_738, Window, Guests);
        var again = BaccaratLongBaoVirtualPlan.ForRound(242_738, Window, Guests);
        var next = BaccaratLongBaoVirtualPlan.ForRound(242_739, Window, Guests);

        Assert.NotEmpty(once.Bets);
        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
    }

    [Fact]
    public void Every_chip_is_the_pages_down_before_ninety_per_cent_of_our_window_one_side_a_guest_its_long_bao_on_that_side()
    {
        var chips = BaccaratLongBaoVirtualPlan.Chips.Select(chip => chip.Amount).ToHashSet();
        var seen = 0;
        long sides = 0, dragons = 0, all = 0;
        var gates = new HashSet<short>();
        for (var session = 1L; session <= 300; session++)
        {
            var bets = BaccaratLongBaoVirtualPlan.ForRound(session, Window, Guests).Bets;
            foreach (var bet in bets)
            {
                Assert.Contains(bet.Amount, chips);
                Assert.Equal(0, bet.Amount % 10_000); // the page's smallest chip: a whole number of them, as our players' bets.
                Assert.InRange(bet.Gate, (short)1, (short)9);
                Assert.InRange(bet.At, TimeSpan.Zero, Window * BaccaratLongBaoVirtualPlan.LastShare);
                seen++;
                all += bet.Amount;
                sides += bet.Gate == Player || bet.Gate == Banker ? bet.Amount : 0;
                dragons += bet.Gate == PlayerDragon || bet.Gate == BankerDragon ? bet.Amount : 0;
                gates.Add(bet.Gate);
            }

            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                var player = guest.Any(bet => bet.Gate == Player || bet.Gate == PlayerDragon);
                var banker = guest.Any(bet => bet.Gate == Banker || bet.Gate == BankerDragon);
                Assert.False(player && banker, $"guest {guest.Key} took both sides");
            }
        }

        Assert.True(seen > 3_000, $"Only {seen} chips seen over 300 rounds.");
        Assert.Equal(9, gates.Count); // every gate of the page sees a guest's chip now and then
        // The money lands as the capture of table 77779 put it (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1): about half on the two sides, a
        // quarter on the Long Bảo, the rest on the tie and the pairs.
        Assert.InRange((double)sides / all, 0.45, 0.62);
        Assert.InRange((double)dragons / all, 0.2, 0.34);
        Assert.InRange((double)(all - sides - dragons) / all, 0.12, 0.3);
    }

    [Fact]
    public void The_table_shows_the_chips_as_the_betting_goes_and_all_of_them_once_it_is_over()
    {
        var round = BaccaratLongBaoVirtualPlan.ForRound(42, Window, Guests);
        var (early, earlyPlayers) = round.ShownAt(TimeSpan.FromSeconds(3));
        var (late, latePlayers) = round.ShownAt(TimeSpan.FromSeconds(20));
        var (all, allPlayers) = round.ShownAt(Window);

        Assert.True(early.Values.Sum() <= late.Values.Sum() && late.Values.Sum() <= all.Values.Sum());
        Assert.True(earlyPlayers <= latePlayers && latePlayers <= allPlayers);
        Assert.Equal(round.Bets.Sum(bet => bet.Amount), all.Values.Sum());
        Assert.Equal(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), allPlayers);
        Assert.InRange(allPlayers, 1, Guests.Count);
    }

    [Fact]
    public void Off_the_table_shows_nobody()
    {
        var off = new BaccaratLongBaoVirtualTable(new BaccaratLongBaoCrowd(new BaccaratLongBaoBotOptions { Enabled = false }, CrowdUses.None, BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh")));
        var round = new LiveBetRoundRecord(7, 328, 42, LiveBetRoundStatus.Open, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch + Window,
            DateTimeOffset.UnixEpoch + Window + TimeSpan.FromSeconds(3), null, null, null, null, null);
        var (totals, players) = off.ShownAt(round, DateTimeOffset.UnixEpoch + TimeSpan.FromSeconds(10));
        Assert.Empty(totals);
        Assert.Equal(0, players);
        Assert.Null(off.PlanOf(round));
    }

    [Fact]
    public void The_days_leader_ends_it_in_the_owners_band_in_whole_chips_and_nobody_has_won_at_dawn()
    {
        var day = new DateOnly(2026, 11, 18);
        var names = Guests.Take(20).ToList();
        var racers = BaccaratLongBaoVirtualTop.RacersOf(day, names, 20);
        Assert.Equal(20, racers.Count);
        Assert.Equal(racers, BaccaratLongBaoVirtualTop.RacersOf(day, names, 20));

        var end = BaccaratLongBaoVirtualTop.Standings(day, racers, 1, 1_439);
        Assert.InRange(end[0].Amount, BaccaratLongBaoVirtualTop.LeastLeaderTotal * 0.96, BaccaratLongBaoVirtualTop.MostLeaderTotal * 1.04);
        Assert.All(end, winner => Assert.Equal(0, winner.Amount % 10_000));
        Assert.True(end.Zip(end.Skip(1)).All(pair => pair.First.Amount >= pair.Second.Amount));
        Assert.Empty(BaccaratLongBaoVirtualTop.Standings(day, racers, 0, 0));

        var calendar = BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh");
        var off = new BaccaratLongBaoVirtualTop(new BaccaratLongBaoBotOptions(), new BaccaratLongBaoCrowd(new BaccaratLongBaoBotOptions(), CrowdUses.None, calendar), calendar);
        Assert.Empty(off.StandingsAt(day, DateTimeOffset.UnixEpoch));
    }
}
