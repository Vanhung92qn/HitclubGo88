using Games.Baccarat;
using Platform.Core.Time;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Live's virtual table and its ranking's racers, pure (docs/THIET-KE-BACCARAT-LIVE.md §7): a Dealer round's guests always draw the
/// same chips, every chip is one of the page's and down before our close, a guest takes one side and never both, the table shows the chips
/// as the betting goes, nothing while off; nine in ten guests of a round bet; the day's leader ends in the owner's band.
/// </summary>
public sealed class BaccaratLiveVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(27);
    private static readonly IReadOnlyList<BaccaratLiveGuest> Guests = [.. Enumerable.Range(1, 70).Select(i => new BaccaratLiveGuest(10_000 + i, $"khach{i}"))];

    [Fact]
    public void Nine_in_ten_guests_of_a_round_put_chips_down()
    {
        // The C5 pages' standard (the owner's note of 2026-11-17): the page's count is of those who put chips down, as Xóc Đĩa Live's, Sicbo
        // Live's and Techplay's.
        var betting = 0;
        const int Rounds = 1_000;
        for (var session = 1L; session <= Rounds; session++)
        {
            betting += BaccaratLiveVirtualPlan.ForRound(session, Window, Guests).Bets.Select(bet => bet.PlayerId).Distinct().Count();
        }

        Assert.InRange(betting / (double)(Rounds * Guests.Count), 0.88, 0.92);
    }

    [Fact]
    public void A_dealer_round_draws_the_same_chips_on_every_host_and_another_round_others()
    {
        var once = BaccaratLiveVirtualPlan.ForRound(720_010, Window, Guests);
        var again = BaccaratLiveVirtualPlan.ForRound(720_010, Window, Guests);
        var next = BaccaratLiveVirtualPlan.ForRound(720_011, Window, Guests);

        Assert.NotEmpty(once.Bets);
        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
    }

    [Fact]
    public void Every_chip_is_one_of_the_pages_down_before_our_close_and_a_guest_takes_one_side_most_of_the_money_on_the_sides()
    {
        var chips = BaccaratLiveVirtualPlan.Chips.Select(chip => chip.Amount).ToHashSet();
        var seen = 0;
        long sides = 0, all = 0;
        for (var session = 1L; session <= 300; session++)
        {
            var bets = BaccaratLiveVirtualPlan.ForRound(session, Window, Guests).Bets;
            foreach (var bet in bets)
            {
                Assert.Contains(bet.Amount, chips);
                Assert.Equal(0, bet.Amount % 10_000); // the page's smallest chip: a whole number of them, as our players' bets.
                Assert.InRange(bet.Gate, (short)1, (short)5);
                Assert.InRange(bet.At, TimeSpan.Zero, Window * BaccaratLiveVirtualPlan.LastShare);
                seen++;
                all += bet.Amount;
                sides += bet.Gate is (short)Gate.Player or (short)Gate.Banker ? bet.Amount : 0;
            }

            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.False(guest.Any(bet => bet.Gate == (short)Gate.Player) && guest.Any(bet => bet.Gate == (short)Gate.Banker), $"guest {guest.Key} took both sides");
            }
        }

        Assert.True(seen > 3_000, $"Only {seen} chips seen over 300 rounds.");
        Assert.InRange((double)sides / all, 0.8, 0.99);
    }

    [Fact]
    public void The_table_shows_the_chips_as_the_betting_goes_and_all_of_them_once_it_is_over()
    {
        var round = BaccaratLiveVirtualPlan.ForRound(42, Window, Guests);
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
    public void Off_the_table_shows_nobody_and_the_frames_add_only_what_it_shows()
    {
        var off = new BaccaratLiveVirtualTable(new BaccaratLiveCrowd(new BaccaratLiveBotOptions { Enabled = false }, CrowdUses.None, BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh")));
        var round = new LiveBetRoundRecord(7, 324, 42, LiveBetRoundStatus.Open, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch + Window,
            DateTimeOffset.UnixEpoch + Window + TimeSpan.FromSeconds(3), null, null, null, null, null);
        var (totals, players) = off.ShownAt(round, DateTimeOffset.UnixEpoch + TimeSpan.FromSeconds(10));
        Assert.Empty(totals);
        Assert.Equal(0, players);

        var scene = BaccaratLiveScene.None with { TableBets = new Dictionary<short, long> { [2] = 10_000 }, Players = 1 };
        var shown = BaccaratLiveFrames.WithGuests(scene, new Dictionary<short, long> { [2] = 50_000, [3] = 10_000 }, players: 2);
        Assert.Equal((3, 60_000L, 10_000L), (shown.Players, shown.TableBets[2], shown.TableBets[3]));
        Assert.Same(scene, BaccaratLiveFrames.WithGuests(scene, new Dictionary<short, long>(), 0));
    }

    [Fact]
    public void The_days_leader_ends_it_in_the_owners_band_in_whole_chips_and_nobody_has_won_at_dawn()
    {
        var day = new DateOnly(2026, 11, 17);
        var names = Guests.Take(20).ToList();
        var racers = BaccaratLiveVirtualTop.RacersOf(day, names, 20);
        Assert.Equal(20, racers.Count);
        Assert.Equal(racers, BaccaratLiveVirtualTop.RacersOf(day, names, 20));

        var end = BaccaratLiveVirtualTop.Standings(day, racers, 1, 1_439);
        Assert.InRange(end[0].Amount, BaccaratLiveVirtualTop.LeastLeaderTotal * 0.96, BaccaratLiveVirtualTop.MostLeaderTotal * 1.04);
        Assert.All(end, winner => Assert.Equal(0, winner.Amount % 10_000));
        Assert.True(end.Zip(end.Skip(1)).All(pair => pair.First.Amount >= pair.Second.Amount));
        Assert.Empty(BaccaratLiveVirtualTop.Standings(day, racers, 0, 0));

        var off = new BaccaratLiveVirtualTop(new BaccaratLiveBotOptions(), new BaccaratLiveCrowd(new BaccaratLiveBotOptions(), CrowdUses.None, BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh")), BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh"));
        Assert.Empty(off.StandingsAt(day, DateTimeOffset.UnixEpoch));
    }
}
