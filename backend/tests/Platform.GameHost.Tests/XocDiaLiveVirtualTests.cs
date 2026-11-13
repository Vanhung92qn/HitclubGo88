using Games.XocDia.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's virtual table (docs/THIET-KE-XOC-DIA-LIVE.md §9.2): the plan the same on every host, its guests on one side of Chẵn and Lẻ, its
/// chips the page's, none shown after our close; what the page sees is our players' table with the guests' added. Pure.
/// </summary>
public sealed class XocDiaLiveVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(27);

    private static readonly IReadOnlyList<XocDiaLiveGuest> Guests =
        [.. Enumerable.Range(1, 200).Select(i => new XocDiaLiveGuest(10_000 + i, "khách" + i))];

    [Fact]
    public void The_same_round_and_guests_give_the_same_plan_and_another_round_another()
    {
        var once = XocDiaLiveVirtualPlan.ForRound(2_585_954, Window, Guests);
        var again = XocDiaLiveVirtualPlan.ForRound(2_585_954, Window, Guests);
        var next = XocDiaLiveVirtualPlan.ForRound(2_585_955, Window, Guests);

        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
        Assert.NotEmpty(once.Bets);
    }

    [Fact]
    public void No_guest_plays_both_chan_and_le_every_chip_is_the_pages_and_none_comes_after_our_close()
    {
        var chips = XocDiaLiveVirtualPlan.Chips.Select(chip => chip.Amount).ToHashSet();
        var seen = 0;
        for (var session = 1L; session <= 50; session++)
        {
            var round = XocDiaLiveVirtualPlan.ForRound(session, Window, Guests);
            foreach (var guest in round.Bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.False(guest.Any(bet => bet.Gate == XocDiaLiveGate.Even) && guest.Any(bet => bet.Gate == XocDiaLiveGate.Odd), $"guest {guest.Key} of round {session}");
            }

            Assert.All(round.Bets, bet => Assert.Contains(bet.Amount, chips));
            Assert.All(round.Bets, bet => Assert.InRange(bet.At, TimeSpan.Zero, Window * XocDiaLiveVirtualPlan.LastShare));
            seen += round.Bets.Count;
        }

        Assert.True(seen > 1_000, $"only {seen} chips were looked at");
    }

    [Fact]
    public void No_window_no_chip_and_what_is_shown_only_grows_to_the_whole_plan()
    {
        Assert.Empty(XocDiaLiveVirtualPlan.ForRound(7, TimeSpan.Zero, Guests).Bets);

        var round = XocDiaLiveVirtualPlan.ForRound(7, Window, Guests);
        long last = 0;
        for (var second = 0; second <= 27; second++)
        {
            var (totals, players) = round.ShownAt(TimeSpan.FromSeconds(second));
            var sum = totals.Values.Sum();
            Assert.True(sum >= last);
            Assert.InRange(players, 0, Guests.Count);
            last = sum;
        }

        Assert.Equal(round.Bets.Sum(bet => bet.Amount), last);
        Assert.Equal(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), round.ShownAt(Window).Players);
    }

    [Fact]
    public void The_page_sees_our_players_table_with_the_guests_added()
    {
        var view = new LiveTableView(1, new LiveTableRead(306, null, null, new Dictionary<short, long> { [1] = 10_000 }, 1, new Dictionary<short, int>()), []);

        var merged = XocDiaLiveVirtualTable.Merged(view, (new Dictionary<short, long> { [1] = 5_000, [3] = 2_000 }, 4));
        Assert.Equal((15_000L, 2_000L, 5), (merged.Table.Totals[1], merged.Table.Totals[3], merged.Table.Players));
        Assert.Equal(10_000, view.Table.Totals[1]); // the core's view is never changed

        Assert.Same(view, XocDiaLiveVirtualTable.Merged(view, (new Dictionary<short, long>(), 0)));
    }

    /// <summary>
    /// The table the lead chose ((A), 2026-11-13; Sunwin 306's own numbers at a busier table): 9 in 10 guests bet, Chẵn and Lẻ take most of the
    /// money (Sunwin's ~85 %), a bettor stakes about 200 thousand (Sunwin's ~26 million a round over ~150 bettors) — over many rounds.
    /// </summary>
    [Fact]
    public void Over_many_rounds_nine_in_ten_bet_most_money_on_chan_le_about_two_hundred_thousand_a_bettor()
    {
        long guests = 0, bettors = 0, money = 0, sides = 0;
        for (var session = 1L; session <= 400; session++)
        {
            var round = XocDiaLiveVirtualPlan.ForRound(session, Window, Guests);
            guests += Guests.Count;
            bettors += round.Bets.Select(bet => bet.PlayerId).Distinct().Count();
            money += round.Bets.Sum(bet => bet.Amount);
            sides += round.Bets.Where(bet => bet.Gate is XocDiaLiveGate.Even or XocDiaLiveGate.Odd).Sum(bet => bet.Amount);
        }

        Assert.InRange((double)bettors / guests, 0.88, 0.92);
        Assert.InRange((double)sides / money, 0.75, 0.88);
        Assert.InRange(money / bettors, 150_000, 260_000);
    }
}
