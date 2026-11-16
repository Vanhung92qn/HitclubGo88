using Platform.GameHost.Games.Sicbo.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Live's virtual table, pure (docs/THIET-KE-SICBO-LIVE.md §4.4): the same chips on every host, the page's chips only, never both sides
/// of Tài–Xỉu or Chẵn–Lẻ for one guest, all down before the last tenth of the window, the money spread as on the Dealer's own table — and
/// added to what the page is shown, never to anything else.
/// </summary>
public sealed class SicboLiveVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(28);

    private static readonly IReadOnlyList<SicboLiveGuest> Guests = [.. Enumerable.Range(1, 100).Select(id => new SicboLiveGuest(10_000 + id, $"guest{id}"))];

    private static readonly HashSet<long> PageChips = [10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000];

    [Fact]
    public void A_rounds_chips_are_the_same_on_every_host()
    {
        var first = SicboLiveVirtualPlan.ForRound(843_902, Window, Guests);
        var again = SicboLiveVirtualPlan.ForRound(843_902, Window, Guests);

        Assert.NotEmpty(first.Bets);
        Assert.Equal(first.Bets, again.Bets);
        Assert.NotEqual(first.Bets, SicboLiveVirtualPlan.ForRound(843_903, Window, Guests).Bets);
    }

    [Fact]
    public void A_guest_puts_the_pages_chips_on_one_side_of_each_pair_before_the_last_tenth()
    {
        var bets = 0;
        for (var session = 1L; session <= 300; session++)
        {
            foreach (var guest in SicboLiveVirtualPlan.ForRound(session, Window, Guests).Bets.GroupBy(bet => bet.PlayerId))
            {
                var gates = guest.Select(bet => bet.Gate).ToHashSet();
                Assert.False(gates.Contains(3) && gates.Contains(4), "Tài and Xỉu");
                Assert.False(gates.Contains(1) && gates.Contains(2), "Chẵn and Lẻ");
                foreach (var bet in guest)
                {
                    Assert.InRange(bet.Gate, (short)1, (short)52);
                    Assert.True(PageChips.Contains(bet.Amount), bet.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Assert.True(bet.At >= TimeSpan.Zero && bet.At <= Window * SicboLiveVirtualPlan.LastShare, bet.At.ToString());
                    bets++;
                }
            }
        }

        Assert.True(bets > 10_000, bets.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_money_spreads_as_on_the_dealers_own_table()
    {
        var byGroup = new Dictionary<string, long>();
        for (var session = 1L; session <= 2_000; session++)
        {
            foreach (var bet in SicboLiveVirtualPlan.ForRound(session, Window, Guests).Bets)
            {
                var group = bet.Gate switch
                {
                    3 or 4 => "TaiXiu",
                    1 or 2 => "ChanLe",
                    >= 39 => "Total",
                    >= 12 and <= 17 => "Triple",
                    _ => "Other",
                };
                byGroup[group] = byGroup.GetValueOrDefault(group) + bet.Amount;
            }
        }

        var all = (double)byGroup.Values.Sum();
        Assert.InRange(byGroup["TaiXiu"] / all, 0.33, 0.43);
        Assert.InRange(byGroup["Total"] / all, 0.21, 0.29);
        Assert.InRange(byGroup["ChanLe"] / all, 0.11, 0.17);
        Assert.True(byGroup["TaiXiu"] > byGroup["Total"] && byGroup["Total"] > byGroup["ChanLe"] && byGroup["ChanLe"] > byGroup["Triple"]);
    }

    [Fact]
    public void The_chips_show_as_they_go_down_and_all_of_them_once_betting_is_over()
    {
        var round = SicboLiveVirtualPlan.ForRound(843_902, Window, Guests);

        Assert.Equal(0, round.ShownAt(TimeSpan.FromTicks(-1)).Players);
        var half = round.ShownAt(Window / 2);
        var whole = round.ShownAt(Window);
        Assert.True(half.Totals.Values.Sum() < whole.Totals.Values.Sum());
        Assert.Equal(round.Bets.Sum(bet => bet.Amount), whole.Totals.Values.Sum());
        Assert.Equal(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), whole.Players);
    }

    [Fact]
    public void The_guests_are_added_to_the_tables_money_and_players_shown_only()
    {
        var scene = new SicboLiveScene(5, "betting", 10, "Gol", null, new Dictionary<short, long> { [3] = 10_000 }, 1, null);

        var shown = SicboLiveFrames.WithGuests(scene, new Dictionary<short, long> { [3] = 50_000, [11] = 20_000 }, players: 2);

        Assert.Equal("""{"big":60000,"triple":20000}""", SicboLiveFrames.RoundUpdate(shown)["tableBets"]!.ToJsonString());
        Assert.Equal(3, shown.Players);
        Assert.Same(scene, SicboLiveFrames.WithGuests(scene, new Dictionary<short, long>(), players: 0));
        Assert.Equal(new Dictionary<short, long> { [3] = 10_000 }, scene.TableBets);
    }
}
