using Platform.Core.Time;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live's virtual table, pure (docs/THIET-KE-BAU-CUA-LIVE.md §4.5): a Dealer round's guests always draw the same chips, every chip
/// is one of the page's and down before our close, the table shows them as the betting goes, and nothing while it is off.
/// </summary>
public sealed class BauCuaLiveVirtualTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(27);
    private static readonly IReadOnlyList<BauCuaBot> Guests = [.. Enumerable.Range(1, 70).Select(i => new BauCuaBot(10_000 + i, $"khach{i}"))];

    [Fact]
    public void A_dealer_round_draws_the_same_chips_on_every_host_and_another_round_others()
    {
        var once = BauCuaLiveVirtualPlan.ForRound(861_818, Window, Guests);
        var again = BauCuaLiveVirtualPlan.ForRound(861_818, Window, Guests);
        var next = BauCuaLiveVirtualPlan.ForRound(861_819, Window, Guests);

        Assert.NotEmpty(once.Bets);
        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
    }

    [Fact]
    public void Every_chip_is_one_of_the_pages_on_one_of_the_six_gates_and_down_before_our_close()
    {
        var chips = BauCuaLiveVirtualPlan.Chips.Select(chip => chip.Amount).ToHashSet();
        var seen = 0;
        for (var session = 1L; session <= 200; session++)
        {
            foreach (var bet in BauCuaLiveVirtualPlan.ForRound(session, Window, Guests).Bets)
            {
                Assert.Contains(bet.Amount, chips);
                Assert.InRange(bet.Gate, (short)1, (short)6);
                Assert.InRange(bet.At, TimeSpan.Zero, Window * BauCuaLiveVirtualPlan.LastShare);
                Assert.True(bet.At < Window);
                seen++;
            }
        }

        Assert.True(seen > 1_000, $"Only {seen} chips seen over 200 rounds.");
    }

    [Fact]
    public void The_table_shows_the_chips_as_the_betting_goes_and_all_of_them_once_it_is_over()
    {
        var round = BauCuaLiveVirtualPlan.ForRound(42, Window, Guests);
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
    public void Nine_in_ten_guests_at_the_table_bet_a_round()
    {
        // The owner's 7th note of 2026-11-17, for every C5 page: the page's count is of those who put chips down — 9 in 10 of the guests at the
        // table, as 305's, 306's, 322's and 327's (the family's measured 0.57 stays Lộc Thú's and Classic's).
        const int Rounds = 2_000;
        var bettors = 0L;
        for (var session = 1L; session <= Rounds; session++)
        {
            bettors += BauCuaLiveVirtualPlan.ForRound(session, Window, Guests).Bets.Select(bet => bet.PlayerId).Distinct().Count();
        }

        Assert.InRange(bettors / (double)(Rounds * Guests.Count), 0.88, 0.92);
    }

    [Fact]
    public void Off_the_table_shows_nobody_and_the_frames_add_only_what_it_shows()
    {
        var off = new BauCuaLiveVirtualTable(new BauCuaLiveCrowd(new BauCuaLiveBotOptions { Enabled = false }, CrowdUses.None, BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh")));
        var round = new LiveBetRoundRecord(7, 323, 42, LiveBetRoundStatus.Open, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch + Window,
            DateTimeOffset.UnixEpoch + Window + TimeSpan.FromSeconds(3), null, null, null, null, null);
        var (totals, players) = off.ShownAt(round, DateTimeOffset.UnixEpoch + TimeSpan.FromSeconds(10));
        Assert.Empty(totals);
        Assert.Equal(0, players);

        var scene = BauCuaLiveScene.None with { TableBets = new Dictionary<short, long> { [1] = 10_000 }, Players = 1 };
        var shown = BauCuaLiveFrames.WithGuests(scene, new Dictionary<short, long> { [1] = 50_000, [6] = 10_000 }, players: 2);
        Assert.Equal((3, 60_000L, 10_000L), (shown.Players, shown.TableBets[1], shown.TableBets[6]));
        Assert.Same(scene, BauCuaLiveFrames.WithGuests(scene, new Dictionary<short, long>(), 0));
    }
}
